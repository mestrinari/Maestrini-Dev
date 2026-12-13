using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MaestriniDev.Services.PetAi;

internal sealed record FishVulkanDiagnostics(
    int? ProcessId,
    bool IsReady,
    bool IsSynthesizing,
    FishVulkanProfile Hardware,
    string? CodecBackend,
    string? LastVoice,
    bool LastReferenceCached,
    bool LastWorkerReused,
    double? LastTotalSeconds,
    int? LastFrames,
    double? LastInferenceMs,
    double? LastDecodeMs,
    double? LastPrefillMs,
    double? LastAudioSeconds,
    string? LastStage);

internal sealed partial class FishVulkanSession(string? profileDirectory = null) : IDisposable
{
    internal const string DefaultRoot = @"D:\Laboratorio\03-Inteligencia-Artificial\Modelos\FishSpeech\gpu-s2";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HttpClient _client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false
    }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly FishVulkanReferenceCache _cache = new(profileDirectory ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "PetAi", "FishVulkanProfiles"));
    private readonly FishResidentProcess _worker = new("Fish S2 Vulkan");
    private FishVulkanProfile _hardware = FishVulkanHardware.Default;
    private bool _streamingMode;
    private int _port;
    private volatile bool _isReady;
    private string? _lastVoice;
    private bool _lastReferenceCached;
    private bool _lastWorkerReused;
    private double? _lastTotalSeconds;
    private int? _lastFrames;
    private double? _lastInferenceMs;
    private double? _lastDecodeMs;
    private double? _lastPrefillMs;
    private double? _lastAudioSeconds;
    private int _runFrames;
    private double _runAudioSeconds;
    private double _runGenerateMs;
    private double _runDecodeMs;
    private double _runPrefillMs;

    [GeneratedRegex(@"\[Metrics\]\s+Synthesis:\s+frames=(?<frames>\d+),\s+audio_s=(?<audio>[\d.]+).*?generate=(?<gen>[\d.]+)\s+ms,\s+decode=(?<dec>[\d.]+)\s+ms",
        RegexOptions.CultureInvariant)]
    private static partial Regex SynthesisMetricsRegex();

    [GeneratedRegex(@"\[Metrics\]\s+Generate:\s+prefill=(?<prefill>[\d.]+)\s+ms", RegexOptions.CultureInvariant)]
    private static partial Regex GenerateMetricsRegex();

    internal string RecentLogs => _worker.RecentLogs;
    internal int? ProcessId => _worker.ProcessId;
    internal bool IsSynthesizing => _activeRun is not null;
    internal void ClearLogs() => _worker.ClearLogs();

    internal FishVulkanDiagnostics SnapshotDiagnostics() => new(
        _worker.ProcessId,
        _isReady && _worker.Current is not null,
        _activeRun is not null,
        _hardware,
        _worker.Codec,
        _lastVoice,
        _lastReferenceCached,
        _lastWorkerReused,
        _lastTotalSeconds,
        _lastFrames,
        _lastInferenceMs,
        _lastDecodeMs,
        _lastPrefillMs,
        _lastAudioSeconds,
        _activeRun?.Stage);

    internal static string ResolveRoot()
    {
        var env = Environment.GetEnvironmentVariable("MAESTRINI_FISH_VULKAN_DIR");
        if (string.IsNullOrWhiteSpace(env))
            return DefaultRoot;
        var trimmed = env.Trim();
        if (!Path.IsPathFullyQualified(trimmed))
            throw new InvalidOperationException("MAESTRINI_FISH_VULKAN_DIR deve apontar para um caminho absoluto.");
        return trimmed;
    }

    internal static (string ExePath, string ModelPath, string TokenizerPath) ResolveAssets(string root)
    {
        var exePath = Path.Combine(root, "vulkan-build", "s2.exe");
        if (!File.Exists(exePath))
            throw new FileNotFoundException($"O executável do Fish S2 Vulkan (s2.exe) não foi encontrado em {exePath}.", exePath);
        var modelPath = Path.Combine(root, "s2-pro-q4_k_m.gguf");
        if (!File.Exists(modelPath))
            throw new FileNotFoundException($"O modelo GGUF do Fish S2 Vulkan não foi encontrado em {modelPath}.", modelPath);
        var tokenizerPath = Path.Combine(root, "tokenizer.json");
        if (!File.Exists(tokenizerPath))
            throw new FileNotFoundException($"O tokenizer.json do Fish S2 Vulkan não foi encontrado em {tokenizerPath}.", tokenizerPath);
        return (exePath, modelPath, tokenizerPath);
    }

    internal static string? BuildGenerateParamsJson(string text, bool forceSegment = false)
    {
        var trimmed = text.Trim();
        if (!forceSegment && trimmed.Length < 450)
            return null;

        return JsonSerializer.Serialize(new
        {
            segment_sentences = true,
            max_new_tokens = 512
        });
    }

    internal Task<Stream> SynthesizeAsync(string text, string voice, CancellationToken token, FishVulkanProfile hardware = FishVulkanHardware.Default)
        => RunInferenceAsync(text, voice, token, hardware);

    internal async Task ProbeProgressiveAsync(string text, string voice, FishVulkanProfile hardware,
        Func<Stream, int, CancellationToken, Task> consume, CancellationToken token)
    {
        using var result = await RunInferenceAsync(text, voice, token, hardware, consume).ConfigureAwait(false);
    }

    internal async Task WarmupAsync(string voice, FishVulkanProfile hardware, CancellationToken token)
    {
        if (_worker.Current is not null && _hardware == hardware && !_streamingMode)
            return;
        if (InferenceRun.HasActiveLocalInference || string.IsNullOrWhiteSpace(voice))
            return;
        if (!_gate.Wait(0))
            return;

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _worker.Shutdown);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        stop.CancelAfter(TimeSpan.FromSeconds(45));
        Process? process = null;
        try
        {
            if (_worker.Current is not null && _hardware == hardware && !_streamingMode)
                return;
            var assets = ResolveAssets(ResolveRoot());
            var config = new PetWslConfiguration();
            if (!WslFishVoice.ListVoices(config).Contains(voice, StringComparer.Ordinal))
                return;
            var reference = Path.Combine(config.FishWindowsReferencesDirectory(), voice);
            var audioPath = Path.Combine(reference, "reference.wav");
            if (new FileInfo(audioPath).Length > 32 * 1024 * 1024)
                return;
            var audio = await File.ReadAllBytesAsync(audioPath, stop.Token).ConfigureAwait(false);
            var transcript = await File.ReadAllTextAsync(Path.Combine(reference, "reference.lab"), Encoding.UTF8, stop.Token).ConfigureAwait(false);
            var profile = FishVulkanReferenceCache.Key(audio, transcript, new FileInfo(assets.ModelPath));
            using var prepared = await _cache.PrepareAsync(profile, stop.Token).ConfigureAwait(false);
            if (!prepared.Cached)
                return;

            var options = FishVulkanHardware.Resolve(hardware);
            process = StartWorker(assets, audioPath, transcript, profile, prepared.DirectoryPath, options, cached: true, streaming: false);
            _hardware = hardware;
            _streamingMode = false;
            await WaitReadyAsync(process, stop.Token).ConfigureAwait(false);
            _isReady = true;
            InferenceRun.Event($"Fish S2 Vulkan · pré-aquecido · PID {process.Id}");
        }
        catch (Exception)
        {
            if (process is not null)
                _worker.Stop();
        }
        finally
        {
            _gate.Release();
        }
    }

    private Task<Stream> RunInferenceAsync(string text, string voice, CancellationToken token,
        FishVulkanProfile hardware, Func<Stream, int, CancellationToken, Task>? probe = null)
    {
        PetSpeechText.Validate(text);
        if (text.Trim().EnumerateRunes().Count() is 0 or > 6000)
            throw new ArgumentException("O Fish S2 aceita de 1 a 6000 caracteres por fala.");

        var assets = ResolveAssets(ResolveRoot());
        var config = new PetWslConfiguration();
        if (!WslFishVoice.ListVoices(config).Contains(voice, StringComparer.Ordinal))
            throw new InvalidOperationException("Selecione uma voz Fish com referência e transcrição disponíveis.");
        return new InferenceRun("fishSpeech", "speechSynthesis", voice)
            .ExecuteAsync(run => RunAsync(text, voice, assets, config, run, hardware, token, probe), token);
    }

    private async Task<Stream> RunAsync(string text, string voice, (string ExePath, string ModelPath, string TokenizerPath) assets,
        PetWslConfiguration config, InferenceRun run, FishVulkanProfile hardware, CancellationToken token,
        Func<Stream, int, CancellationToken, Task>? probe)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _worker.Shutdown);
        var queuedAt = Stopwatch.GetTimestamp();
        await _gate.WaitAsync(lifetime.Token).ConfigureAwait(false);
        run.Details["sessionQueueMs"] = Stopwatch.GetElapsedTime(queuedAt).TotalMilliseconds;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(50));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, deadline.Token);
        var watch = Stopwatch.StartNew();
        var forceSegment = false;
        try
        {
        while (true)
        {
            Process? process = null;
            try
            {
                stop.Token.ThrowIfCancellationRequested();
                _runFrames = 0;
                _runAudioSeconds = 0;
                _runGenerateMs = 0;
                _runDecodeMs = 0;
                _runPrefillMs = 0;

                var reference = Path.Combine(config.FishWindowsReferencesDirectory(), voice);
                var audioPath = Path.Combine(reference, "reference.wav");
                if (new FileInfo(audioPath).Length > 32 * 1024 * 1024)
                    throw new InvalidDataException("A referência do Fish S2 deve ter até 32 MiB.");
                var audio = await File.ReadAllBytesAsync(audioPath, stop.Token).ConfigureAwait(false);
                var transcript = await File.ReadAllTextAsync(Path.Combine(reference, "reference.lab"), Encoding.UTF8, stop.Token).ConfigureAwait(false);
                var model = new FileInfo(assets.ModelPath);
                var profile = FishVulkanReferenceCache.Key(audio, transcript, model);
                var cacheStarted = Stopwatch.GetTimestamp();
                using var prepared = await _cache.PrepareAsync(profile, stop.Token).ConfigureAwait(false);
                run.Details["referenceCacheMs"] = Stopwatch.GetElapsedTime(cacheStarted).TotalMilliseconds;
                var streaming = probe is not null;
                var options = FishVulkanHardware.Resolve(hardware);
                if (options.GpuLayers > 0)
                    await OllamaClient.UnloadGpuModelsAsync(stop.Token).ConfigureAwait(false);

                var resident = _worker.Current;
                var reused = resident is not null && _hardware == hardware && _streamingMode == streaming;
                var layers = options.GpuLayers;
                var threads = options.Threads;
                var gpuCodec = options.GpuCodec;
                var cached = prepared.Cached;
                if (probe is not null && !cached)
                    throw new InvalidOperationException("Gere uma fala completa para preparar a referência antes do teste progressivo.");
                run.Details["modelVersion"] = "S2 Pro Q4";
                run.Details["device"] = $"Vulkan {FishVulkanHardware.ResolveDeviceIndex()}, {layers} camadas";
                run.Details["cpuThreads"] = threads;
                run.Details["gpuCodecRequested"] = gpuCodec;
                run.Details["workerReused"] = reused;
                run.Details["referenceCached"] = cached;
                _lastVoice = voice;
                _lastReferenceCached = cached;
                _lastWorkerReused = reused;
                InferenceRun.Event($"Fish S2 Vulkan · {voice} · {(reused ? "modelo residente" : "iniciando modelo")} · " +
                    (cached ? "referência verificada" : "preparando referência"));
                run.Stage = "worker";
                InferenceRun.Event($"Fish S2 Vulkan · {layers}/36 camadas na GPU · codec solicitado {(gpuCodec ? "Vulkan" : "CPU")} · {threads} threads configuradas");
                _activeRun = run;
                process = reused ? resident! : StartWorker(assets, audioPath, transcript, profile, prepared.DirectoryPath, options, cached, streaming);
                _hardware = hardware;
                _streamingMode = streaming;
                run.Details["workerProcessId"] = process.Id;
                using var abort = stop.Token.Register(() => _worker.Interrupt(process));
                if (!reused)
                {
                    await WaitReadyAsync(process, stop.Token).ConfigureAwait(false);
                    _isReady = true;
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
                var paramsJson = probe is not null
                    ? """{"stream":true,"chunked":true,"output_format":"pcm_s16le","stream_start_buffer_ms":0,"segment_sentences":true,"max_new_tokens":96}"""
                    : BuildGenerateParamsJson(text, forceSegment);
                if (paramsJson is not null)
                    form.Add(new StringContent(paramsJson, Encoding.UTF8), "params");
                run.Stage = cached ? "inference" : "referenceEncoding";
                using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_port}/generate") { Content = form };
                using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token).ConfigureAwait(false);
                run.HttpStatus = (int)response.StatusCode;
                run.Details["codecBackend"] = _worker.Codec;
                if (!response.IsSuccessStatusCode)
                {
                    var errorDetail = await ReadLimitedErrorAsync(response.Content, stop.Token).ConfigureAwait(false);
                    var diagnostic = _worker.LastDiagnostic;
                    var detailText = string.Join(" · ", new[] { errorDetail, diagnostic }.Where(s => !string.IsNullOrWhiteSpace(s)));
                    var message = string.IsNullOrWhiteSpace(detailText)
                        ? $"O Fish S2 Vulkan retornou HTTP {(int)response.StatusCode} ({response.ReasonPhrase})."
                        : $"O Fish S2 Vulkan retornou HTTP {(int)response.StatusCode}: {detailText}";
                    if ((int)response.StatusCode is >= 400 and < 500)
                        throw new FishVulkanRequestException(message);
                    throw new HttpRequestException(message, null, response.StatusCode);
                }
                if (probe is not null)
                {
                    if (!response.Headers.TryGetValues("X-Audio-Sample-Rate", out var values) ||
                        !int.TryParse(values.FirstOrDefault(), out var sampleRate) || sampleRate is < 8000 or > 192000)
                        throw new InvalidDataException("O Vulkan não informou a taxa de amostragem do PCM.");
                    using var pcm = await response.Content.ReadAsStreamAsync(stop.Token).ConfigureAwait(false);
                    await probe(pcm, sampleRate, stop.Token).ConfigureAwait(false);
                    return Stream.Null;
                }
                var data = await ReadWaveAsync(response.Content, stop.Token).ConfigureAwait(false);
                try
                {
                    using var input = new WaveFileReader(new NAudio.Utils.IgnoreDisposeStream(data));
                    var format = input.WaveFormat;
                    if (format.Encoding == WaveFormatEncoding.Pcm && format.BitsPerSample == 16 &&
                        format.SampleRate > 0 && format.Channels > 0 && format.BlockAlign == format.Channels * sizeof(short))
                    {
                        if (input.Length <= 0)
                            throw new InvalidDataException("O Fish S2 Vulkan retornou um WAV sem amostras PCM.");
                        stop.Token.ThrowIfCancellationRequested();
                        prepared.Publish();
                        data.Position = 0;
                        var zeroCopy = data;
                        data = null!;
                        return zeroCopy;
                    }

                    var estimatedSize = 128 + input.Length / format.BlockAlign * format.Channels * sizeof(short);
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
                finally
                {
                    data?.Dispose();
                }
            }
            catch (FishVulkanRequestException)
            {
                throw;
            }
            catch (HttpRequestException error) when (!forceSegment && probe is null &&
                error.Message.Contains("ErrorOutOfDeviceMemory", StringComparison.OrdinalIgnoreCase))
            {
                _isReady = false;
                if (process is not null) _worker.Stop();
                forceSegment = true;
                InferenceRun.Event("Fish S2 Vulkan · VRAM insuficiente no lote único; tentando segmentado por frases");
                continue;
            }
            catch (Exception error)
            {
                _isReady = false;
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
                _lastTotalSeconds = watch.Elapsed.TotalSeconds;
                _lastFrames = _runFrames > 0 ? _runFrames : null;
                _lastAudioSeconds = _runAudioSeconds > 0 ? _runAudioSeconds : null;
                _lastInferenceMs = _runGenerateMs > 0 ? _runGenerateMs : null;
                _lastDecodeMs = _runDecodeMs > 0 ? _runDecodeMs : null;
                _lastPrefillMs = _runPrefillMs > 0 ? _runPrefillMs : null;
                run.Metrics.ProviderTotalMs = watch.Elapsed.TotalMilliseconds;
            }
        }
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed class FishVulkanRequestException(string message) : ArgumentException(message);

    private static async Task<string?> ReadLimitedErrorAsync(HttpContent content, CancellationToken token)
    {
        try
        {
            const int maxBytes = 64 * 1024;
            using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            int read;
            while (buffer.Length < maxBytes && (read = await stream.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, maxBytes - buffer.Length)), token).ConfigureAwait(false)) > 0)
                buffer.Write(chunk, 0, read);
            var text = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length).Trim();
            return text.Length > 400 ? text[..400] + "…" : text;
        }
        catch (Exception error) when (error is IOException or HttpRequestException)
        {
            return null;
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
    private Process StartWorker((string ExePath, string ModelPath, string TokenizerPath) assets,
        string audioPath, string transcript, string profile, string directory,
        FishVulkanHardware hardware, bool cached, bool streaming)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        using (listener)
        {
            listener.Start();
            _port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        var start = new ProcessStartInfo(assets.ExePath)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        hardware.Apply(start, streaming);
        var arguments = new List<string>
        {
            "--model", assets.ModelPath,
            "--tokenizer", assets.TokenizerPath,
            "--server", "--host", "127.0.0.1", "--port", _port.ToString(CultureInfo.InvariantCulture),
            "--voice", profile, "--voice-dir", directory
        };
        if (!cached)
        {
            arguments.Add("--save-voice");
            arguments.Add("--prompt-audio");
            arguments.Add(audioPath);
            arguments.Add("--prompt-text");
            arguments.Add(transcript);
        }
        foreach (var arg in arguments)
            start.ArgumentList.Add(arg);
        return _worker.Start(start, message =>
        {
            var active = _activeRun;
            if (active is null)
                return;
            active.ObserveProgress(message);
            if (message.Contains("--- Pipeline Synthesize ---", StringComparison.Ordinal))
                active.Stage = "inference";
            if (GenerateMetricsRegex().Match(message) is { Success: true } genMatch &&
                double.TryParse(genMatch.Groups["prefill"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var prefillMs))
            {
                _runPrefillMs += prefillMs;
                active.Details["prefillMs"] = _runPrefillMs;
            }
            if (SynthesisMetricsRegex().Match(message) is { Success: true } synthMatch)
            {
                if (int.TryParse(synthMatch.Groups["frames"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var frames))
                {
                    _runFrames += frames;
                    active.Details["frames"] = _runFrames;
                }
                if (double.TryParse(synthMatch.Groups["audio"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var audioSeconds))
                {
                    _runAudioSeconds += audioSeconds;
                    active.Metrics.AudioSeconds = _runAudioSeconds;
                }
                if (double.TryParse(synthMatch.Groups["gen"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var generateMs))
                {
                    _runGenerateMs += generateMs;
                    active.Metrics.InferenceMs = _runGenerateMs;
                }
                if (double.TryParse(synthMatch.Groups["dec"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var decodeMs))
                {
                    _runDecodeMs += decodeMs;
                    active.Details["decodeMs"] = _runDecodeMs;
                }
            }
        }, highPriority: true);
    }

    private async Task WaitReadyAsync(Process process, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (process.HasExited) throw new IOException($"O Fish S2 Vulkan encerrou ao iniciar. {_worker.LastDiagnostic}");
            using var client = new TcpClient();
            try { await client.ConnectAsync(IPAddress.Loopback, _port, token).ConfigureAwait(false); return; }
            catch (SocketException) { await Task.Delay(25, token).ConfigureAwait(false); }
        }
    }

    public void Dispose()
    {
        _worker.Dispose();
        _client.Dispose();
    }
}
