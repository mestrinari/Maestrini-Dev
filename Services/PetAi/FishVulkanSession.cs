using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MaestriniDev.Services.PetAi;

internal sealed class FishVulkanSession(string? profileDirectory = null) : IDisposable
{
    private const string Root = @"D:\Laboratorio\03-Inteligencia-Artificial\Modelos\FishSpeech\gpu-s2";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HttpClient _client = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly FishVulkanReferenceCache _cache = new(profileDirectory ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "PetAi", "FishVulkanProfiles"));
    private readonly FishResidentProcess _worker = new("Fish S2 Vulkan");
    private FishVulkanProfile _hardware;
    private int _port;

    internal string RecentLogs => _worker.RecentLogs;
    internal int? ProcessId => _worker.ProcessId;
    internal void ClearLogs() => _worker.ClearLogs();

    internal Task<Stream> SynthesizeAsync(string text, string voice, CancellationToken token, FishVulkanProfile hardware = FishVulkanHardware.Default)
        => RunInferenceAsync(text, voice, token, hardware);

    internal async Task ProbeProgressiveAsync(string text, string voice, FishVulkanProfile hardware,
        Func<Stream, int, CancellationToken, Task> consume, CancellationToken token)
    {
        using var result = await RunInferenceAsync(text, voice, token, hardware, consume).ConfigureAwait(false);
    }

    private Task<Stream> RunInferenceAsync(string text, string voice, CancellationToken token,
        FishVulkanProfile hardware, Func<Stream, int, CancellationToken, Task>? probe = null)
    {
        var config = new PetWslConfiguration();
        if (!WslFishVoice.ListVoices(config).Contains(voice, StringComparer.Ordinal))
            throw new InvalidOperationException("Selecione uma voz Fish com referência e transcrição disponíveis.");
        return new InferenceRun("fishSpeech", "speechSynthesis", voice)
            .ExecuteAsync(run => RunAsync(text, voice, config, run, hardware, token, probe), token);
    }

    private async Task<Stream> RunAsync(string text, string voice, PetWslConfiguration config, InferenceRun run,
        FishVulkanProfile hardware, CancellationToken token, Func<Stream, int, CancellationToken, Task>? probe)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _worker.Shutdown);
        var queuedAt = Stopwatch.GetTimestamp();
        await _gate.WaitAsync(lifetime.Token).ConfigureAwait(false);
        run.Details["sessionQueueMs"] = Stopwatch.GetElapsedTime(queuedAt).TotalMilliseconds;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(50));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, deadline.Token);
        var watch = Stopwatch.StartNew();
        Process? process = null;
        try
        {
            stop.Token.ThrowIfCancellationRequested();
            var reference = Path.Combine(config.FishWindowsReferencesDirectory(), voice);
            var audioPath = Path.Combine(reference, "reference.wav");
            if (new FileInfo(audioPath).Length > 32 * 1024 * 1024)
                throw new InvalidDataException("A referência do Fish S2 deve ter até 32 MiB.");
            var audio = await File.ReadAllBytesAsync(audioPath, stop.Token).ConfigureAwait(false);
            var transcript = await File.ReadAllTextAsync(Path.Combine(reference, "reference.lab"), Encoding.UTF8, stop.Token).ConfigureAwait(false);
            var model = new FileInfo(Path.Combine(Root, "s2-pro-q4_k_m.gguf"));
            var profile = FishVulkanReferenceCache.Key(audio, transcript, model);
            var cacheStarted = Stopwatch.GetTimestamp();
            using var prepared = await _cache.PrepareAsync(profile, stop.Token).ConfigureAwait(false);
            run.Details["referenceCacheMs"] = Stopwatch.GetElapsedTime(cacheStarted).TotalMilliseconds;
            var resident = _worker.Current;
            var reused = resident is not null && _hardware == hardware;
            var options = FishVulkanHardware.Resolve(hardware);
            var layers = options.GpuLayers;
            var threads = options.Threads;
            var gpuCodec = options.GpuCodec;
            var cached = prepared.Cached;
            if (probe is not null && !cached)
                throw new InvalidOperationException("Gere uma fala completa para preparar a referência antes do teste progressivo.");
            run.Details["modelVersion"] = "S2 Pro Q4";
            run.Details["device"] = $"Vulkan 0, {layers} camadas";
            run.Details["cpuThreads"] = threads;
            run.Details["gpuCodecRequested"] = gpuCodec;
            run.Details["workerReused"] = reused;
            run.Details["referenceCached"] = cached;
            InferenceRun.Event($"Fish S2 Vulkan · {voice} · {(reused ? "modelo residente" : "iniciando modelo")} · " +
                (cached ? "referência verificada" : "preparando referência"));
            run.Stage = "worker";
            InferenceRun.Event($"Fish S2 Vulkan · {layers}/36 camadas na GPU · codec solicitado {(gpuCodec ? "Vulkan" : "CPU")} · {threads} threads configuradas");
            _activeRun = run;
            process = reused ? resident! : StartWorker(audioPath, transcript, profile, prepared.DirectoryPath, options);
            _hardware = hardware;
            run.Details["workerProcessId"] = process.Id;
            using var abort = stop.Token.Register(() => _worker.Interrupt(process));
            if (!reused)
            {
                await WaitReadyAsync(process, stop.Token).ConfigureAwait(false);
                InferenceRun.Event($"Fish S2 Vulkan · servidor pronto · PID {process.Id}");
            }
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(text, Encoding.UTF8), "text");
            form.Add(new StringContent(profile, Encoding.UTF8), "voice");
            form.Add(new StringContent(prepared.DirectoryPath, Encoding.UTF8), "voice_dir");
            if (!cached)
            {
                form.Add(new StringContent(transcript, Encoding.UTF8), "reference_text");
                form.Add(new ByteArrayContent(audio), "reference", "reference.wav");
            }
            if (probe is not null)
                form.Add(new StringContent(
                    """{"stream":true,"chunked":true,"output_format":"pcm_s16le","stream_start_buffer_ms":0,"segment_sentences":true,"max_new_tokens":96}""",
                    Encoding.UTF8), "params");
            run.Stage = cached ? "inference" : "referenceEncoding";
            using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_port}/generate") { Content = form };
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token).ConfigureAwait(false);
            run.HttpStatus = (int)response.StatusCode;
            run.Details["codecBackend"] = _worker.Codec;
            response.EnsureSuccessStatusCode();
            if (probe is not null)
            {
                if (!response.Headers.TryGetValues("X-Audio-Sample-Rate", out var values) ||
                    !int.TryParse(values.FirstOrDefault(), out var sampleRate) || sampleRate is < 8000 or > 192000)
                    throw new InvalidDataException("O Vulkan não informou a taxa de amostragem do PCM.");
                using var pcm = await response.Content.ReadAsStreamAsync(stop.Token).ConfigureAwait(false);
                await probe(pcm, sampleRate, stop.Token).ConfigureAwait(false);
                return Stream.Null;
            }
            using var data = await ReadWaveAsync(response.Content, stop.Token).ConfigureAwait(false);
            using var input = new WaveFileReader(data);
            var estimatedSize = 128 + input.Length / input.WaveFormat.BlockAlign * input.WaveFormat.Channels * sizeof(short);
            if (estimatedSize > PetSpeechArtifact.MaximumWaveBytes)
                throw new InvalidDataException("O WAV convertido do Vulkan excede 64 MiB.");
            var output = PetSpeechArtifact.CreateBuffer(estimatedSize);
            try
            {
                WaveFileWriter.WriteWavFileToStream(new NAudio.Utils.IgnoreDisposeStream(output), new SampleToWaveProvider16(input.ToSampleProvider()));
                stop.Token.ThrowIfCancellationRequested();
                prepared.Publish();
                output.Position = 0;
                return output;
            }
            catch { output.Dispose(); throw; }
        }
        catch (Exception error)
        {
            if (process is not null) _worker.Stop();
            lifetime.Token.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested) throw new TimeoutException("O Fish S2 Vulkan excedeu o tempo limite.", error);
            if (error is HttpRequestException && !string.IsNullOrWhiteSpace(_worker.LastDiagnostic))
                throw new IOException($"O Fish S2 Vulkan falhou. {_worker.LastDiagnostic}", error);
            throw;
        }
        finally
        {
            _activeRun = null;
            run.Metrics.ProviderTotalMs = watch.Elapsed.TotalMilliseconds;
            _gate.Release();
        }
    }

    private static async Task<Stream> ReadWaveAsync(HttpContent content, CancellationToken token)
    {
        const int maxBytes = PetSpeechArtifact.MaximumWaveBytes;
        if (content.Headers.ContentLength is > maxBytes or <= 44)
            throw new InvalidDataException("O Fish S2 Vulkan não gerou um WAV válido.");
        using var input = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var output = PetSpeechArtifact.CreateBuffer(content.Headers.ContentLength);
        try
        {
            var buffer = new byte[65536];
            int count;
            while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
            {
                if (output.Length + count > maxBytes)
                    throw new InvalidDataException("O WAV do Fish S2 Vulkan excede 64 MiB.");
                output.Write(buffer, 0, count);
            }
            if (output.Length <= 44) throw new InvalidDataException("O Fish S2 Vulkan retornou um WAV vazio.");
            output.Position = 0;
            return output;
        }
        catch { output.Dispose(); throw; }
    }

    private InferenceRun? _activeRun;
    private Process StartWorker(string audioPath, string transcript, string profile, string directory,
        FishVulkanHardware hardware)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        using (listener)
        {
            listener.Start();
            _port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        var start = new ProcessStartInfo(Path.Combine(Root, "vulkan-build", "s2.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        hardware.Apply(start);
        foreach (var arg in new[] { "--model", Path.Combine(Root, "s2-pro-q4_k_m.gguf"), "--tokenizer", Path.Combine(Root, "tokenizer.json"),
            "--server", "--host", "127.0.0.1", "--port", _port.ToString(),
            "--save-voice", "--voice", profile, "--voice-dir", directory, "--prompt-audio", audioPath, "--prompt-text", transcript })
            start.ArgumentList.Add(arg);
        return _worker.Start(start, message =>
        {
            _activeRun?.ObserveProgress(message);
            if (message.Contains("--- Pipeline Synthesize ---", StringComparison.Ordinal) && _activeRun is { } active)
                active.Stage = "inference";
        });
    }

    private async Task WaitReadyAsync(Process process, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (process.HasExited) throw new IOException($"O Fish S2 Vulkan encerrou ao iniciar. {_worker.LastDiagnostic}");
            using var client = new TcpClient();
            try { await client.ConnectAsync(IPAddress.Loopback, _port, token).ConfigureAwait(false); return; }
            catch (SocketException) { await Task.Delay(250, token).ConfigureAwait(false); }
        }
    }

    public void Dispose()
    {
        _worker.Dispose();
        _client.Dispose();
    }
}
