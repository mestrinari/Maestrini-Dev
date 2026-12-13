using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MaestriniDev.Services.PetAi;

internal static class WslFishVoice
{
    private static readonly Regex ProfileName = new(@"\A[A-Za-z0-9][A-Za-z0-9 _-]{0,79}\z", RegexOptions.CultureInvariant);
    private static readonly Lazy<string> Worker = new(() =>
    {
        using var script = typeof(WslFishVoice).Assembly.GetManifestResourceStream("Panda.FishSpeech.synthesize.py")
            ?? throw new InvalidOperationException("O script local do Fish Speech não está disponível.");
        using var reader = new StreamReader(script, Encoding.UTF8);
        return reader.ReadToEnd();
    });

    internal static string WorkerCode => Worker.Value;

    private static bool IsProfileName(string name) => ProfileName.IsMatch(name) && name == name.TrimEnd();

    internal static async Task<Stream> SynthesizeVulkanAsync(string text, string voice, CancellationToken token)
    {
        var configuration = new PetWslConfiguration();
        if (!ListVoices(configuration).Contains(voice, StringComparer.Ordinal))
            throw new InvalidOperationException("Selecione uma voz Fish com referência e transcrição disponíveis.");
        const string root = @"D:\Laboratorio\03-Inteligencia-Artificial\Modelos\FishSpeech\gpu-s2";
        var reference = Path.Combine(configuration.FishWindowsReferencesDirectory(), voice);
        var start = new ProcessStartInfo(Path.Combine(root, "vulkan-build", "s2.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8
        };
        var temporary = Path.Combine(Path.GetTempPath(), $"panda-vulkan-{Guid.NewGuid():N}.wav");
        foreach (var argument in new[]
        {
            "--model", Path.Combine(root, "s2-pro-q4_k_m.gguf"), "--tokenizer", Path.Combine(root, "tokenizer.json"),
            "--vulkan", "0", "--gpu-layers", "36", "--codec-follow-backend", "--threads", Environment.ProcessorCount.ToString(),
            "--prompt-audio", Path.Combine(reference, "reference.wav"),
            "--prompt-text", File.ReadAllText(Path.Combine(reference, "reference.lab"), Encoding.UTF8),
            "--text", text, "--output", temporary
        })
            start.ArgumentList.Add(argument);

        try
        {
            return await new InferenceRun("fishSpeech", "speechSynthesis", voice).ExecuteAsync<Stream>(async run =>
            {
                run.Details["modelVersion"] = "S2 Pro Q4";
                run.Details["device"] = "Vulkan 0, 36 camadas, codec Vulkan solicitado";
                await PetProcessRunner.RunAsync(start, Stream.Null, Stream.Null, 4 * 1024 * 1024,
                    "Fish S2 Vulkan", TimeSpan.FromMinutes(50), token, includeErrorDetail: true,
                    retainErrorTailOnly: true, monitorStandardOutput: true);
                var file = new FileInfo(temporary);
                if (!file.Exists || file.Length is <= 44 or > 64 * 1024 * 1024)
                    throw new InvalidDataException("O Fish S2 Vulkan não gerou um WAV válido.");
                using var input = new WaveFileReader(temporary);
                var converted = new MemoryStream();
                try
                {
                    WaveFileWriter.WriteWavFileToStream(new NAudio.Utils.IgnoreDisposeStream(converted),
                        new SampleToWaveProvider16(input.ToSampleProvider()));
                    token.ThrowIfCancellationRequested();
                    converted.Position = 0;
                    return converted;
                }
                catch
                {
                    converted.Dispose();
                    throw;
                }
            }, token).ConfigureAwait(false);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    internal static string[] ListVoices(PetWslConfiguration? configuration = null)
    {
        var root = (configuration ?? new()).FishWindowsReferencesDirectory();
        if (!Directory.Exists(root))
            return [];

        return Directory.EnumerateDirectories(root)
            .Where(profile =>
            {
                var name = Path.GetFileName(profile);
                return IsProfileName(name) &&
                    File.Exists(Path.Combine(profile, "reference.wav")) &&
                    File.Exists(Path.Combine(profile, "reference.lab"));
            })
            .Select(Path.GetFileName)
            .OfType<string>()
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal static void SaveReference(string voice, string wavPath, string transcript, PetWslConfiguration? configuration = null)
    {
        if (!IsProfileName(voice))
            throw new ArgumentException("Use um nome de 1 a 80 caracteres com letras sem acento, números, espaços, hífens ou sublinhados.");
        transcript = transcript.Trim();
        if (transcript.Length is 0 or > 500)
            throw new ArgumentException("A transcrição da referência deve ter de 1 a 500 caracteres.");

        var root = (configuration ?? new()).FishWindowsReferencesDirectory();
        var destination = Path.Combine(root, voice);
        if (Directory.Exists(destination))
            throw new IOException("Já existe uma referência com esse nome.");
        using var input = File.OpenRead(wavPath);
        using (var wav = new WaveFileReader(new NAudio.Utils.IgnoreDisposeStream(input)))
        {
            if (wav.WaveFormat.Encoding != WaveFormatEncoding.Pcm || wav.TotalTime.TotalSeconds is < 1 or > 30 ||
                input.Length > 32 * 1024 * 1024)
                throw new InvalidDataException("Selecione um WAV PCM de 1 a 30 segundos, com até 32 MiB.");
        }

        var pending = Directory.CreateDirectory(Path.Combine(root, "." + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            input.Position = 0;
            using (var output = File.Create(Path.Combine(pending, "reference.wav")))
                input.CopyTo(output);
            File.WriteAllText(Path.Combine(pending, "reference.lab"), transcript, Encoding.UTF8);
            Directory.Move(pending, destination);
        }
        finally
        {
            if (Directory.Exists(pending))
                Directory.Delete(pending, recursive: true);
        }
    }

    internal static async Task<(Stream Audio, string Prompt)> SynthesizeWithPromptAsync(string text, string voice, CancellationToken token)
    {
        var audio = await CaptureAsync(text, voice, token, reportPrompt: true).ConfigureAwait(false);
        try
        {
            var footer = new byte[sizeof(int)];
            audio.Position = audio.Length - footer.Length;
            await audio.ReadExactlyAsync(footer, token).ConfigureAwait(false);
            var size = BinaryPrimitives.ReadInt32LittleEndian(footer);
            if (size is <= 0 or > MaximumPromptBytes || size > audio.Length - footer.Length - 44)
                throw new InvalidDataException("Fish 1.5 retornou um prompt inválido.");
            var bytes = new byte[size];
            var waveLength = audio.Length - footer.Length - size;
            if (waveLength > MaximumWaveBytes)
                throw new InvalidDataException("O WAV do Fish 1.5 excede 64 MiB.");
            audio.Position = waveLength;
            await audio.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            audio.SetLength(waveLength);
            audio.Position = 0;
            return (audio, new UTF8Encoding(false, true).GetString(bytes));
        }
        catch { audio.Dispose(); throw; }
    }

    private const int MaximumPromptBytes = 6000 * 4;
    private const int MaximumWaveBytes = 64 * 1024 * 1024;

    internal static async Task<Stream> SynthesizeAsync(string text, string voice, CancellationToken token,
        bool s2 = false, bool gpuCodec = false) =>
        await CaptureAsync(text, voice, token, s2, gpuCodec).ConfigureAwait(false);

    private static async Task<FileStream> CaptureAsync(string text, string voice, CancellationToken token,
        bool s2 = false, bool gpuCodec = false, bool reportPrompt = false)
    {
        token.ThrowIfCancellationRequested();
        var configuration = new PetWslConfiguration();
        if (!ListVoices(configuration).Contains(voice, StringComparer.Ordinal))
            throw new InvalidOperationException("Selecione uma voz Fish com referência e transcrição disponíveis.");

        var start = s2 ? configuration.FishS2(WorkerCode, voice, gpuCodec) : configuration.Fish(WorkerCode, voice);
        if (reportPrompt) start.ArgumentList.Add("--report-prompt");
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(text), writable: false);
        return await new InferenceRun("fishSpeech", "speechSynthesis", voice)
            .ExecuteAsync(run =>
            {
                run.Details["modelVersion"] = s2 ? "S2 Pro" : "1.5";
                run.Details["device"] = "cpu";
                if (s2)
                    run.Details["gpuCodecRequested"] = gpuCodec;
                return WslWaveCapture.RunAsync(start, input, MaximumWaveBytes + (reportPrompt ? MaximumPromptBytes + sizeof(int) : 0), "Fish Speech no WSL",
                    TimeSpan.FromMinutes(50), token, includeErrorDetail: true);
            }, token).ConfigureAwait(false);
    }
}

public enum FishVulkanProfile { FullGpu, Hybrid, LimitedCpu, MaximumVulkan }

internal sealed class FishVulkanSession(string? profileDirectory = null) : IDisposable
{
    private const string Root = @"D:\Laboratorio\03-Inteligencia-Artificial\Modelos\FishSpeech\gpu-s2";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HttpClient _client = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly string _profiles = profileDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "PetAi", "FishVulkanProfiles");
    private Process? _process;
    private FishVulkanProfile _hardware;
    private int _port;
    private InferenceRun? _activeRun;
    private readonly object _logLock = new();
    private readonly Queue<string> _logs = new();
    private volatile string? _lastDiagnostic;
    private bool _disposed;

    internal string RecentLogs { get { lock (_logLock) return string.Join(Environment.NewLine, _logs); } }
    internal int? ProcessId
    {
        get
        {
            try { return _process is { HasExited: false } process ? process.Id : null; }
            catch (InvalidOperationException) { return null; }
        }
    }
    internal void ClearLogs() { lock (_logLock) _logs.Clear(); }

    internal Task<Stream> SynthesizeAsync(string text, string voice, CancellationToken token, FishVulkanProfile hardware = FishVulkanProfile.MaximumVulkan)
    {
        var config = new PetWslConfiguration();
        if (!WslFishVoice.ListVoices(config).Contains(voice, StringComparer.Ordinal))
            throw new InvalidOperationException("Selecione uma voz Fish com referência e transcrição disponíveis.");
        return new InferenceRun("fishSpeech", "speechSynthesis", voice)
            .ExecuteAsync(run => RunAsync(text, voice, config, run, hardware, token), token);
    }

    private async Task<Stream> RunAsync(string text, string voice, PetWslConfiguration config, InferenceRun run, FishVulkanProfile hardware, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(50));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
        var watch = Stopwatch.StartNew();
        string? staging = null;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var reference = Path.Combine(config.FishWindowsReferencesDirectory(), voice);
            var audioPath = Path.Combine(reference, "reference.wav");
            var audio = await File.ReadAllBytesAsync(audioPath, stop.Token).ConfigureAwait(false);
            var transcript = await File.ReadAllTextAsync(Path.Combine(reference, "reference.lab"), Encoding.UTF8, stop.Token).ConfigureAwait(false);
            var model = new FileInfo(Path.Combine(Root, "s2-pro-q4_k_m.gguf"));
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(audio);
            hash.AppendData(Encoding.UTF8.GetBytes(transcript));
            hash.AppendData(Encoding.UTF8.GetBytes($"{model.Length}:{model.LastWriteTimeUtc.Ticks}"));
            var profile = "panda_" + Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            Directory.CreateDirectory(_profiles);
            var profilePath = Path.Combine(_profiles, profile + ".s2voice");
            var checksumPath = profilePath + ".sha256";
            var cached = File.Exists(profilePath) && File.Exists(checksumPath) &&
                ProfileDigest(profilePath) is { } digest && File.ReadAllText(checksumPath) == digest;
            if (!cached)
                staging = Directory.CreateDirectory(Path.Combine(_profiles, Guid.NewGuid().ToString("N"))).FullName;
            var reused = _process is { HasExited: false } && _hardware == hardware;
            var layers = hardware == FishVulkanProfile.Hybrid ? 24 : 36;
            var threads = hardware == FishVulkanProfile.LimitedCpu ? Math.Min(12, Environment.ProcessorCount) : Environment.ProcessorCount;
            var gpuCodec = hardware == FishVulkanProfile.MaximumVulkan;
            _activeRun = run;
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
            if (!reused)
            {
                StartWorker(audioPath, transcript, profile, layers, threads, gpuCodec);
                _hardware = hardware;
            }
            var process = _process!;
            run.Details["workerProcessId"] = process.Id;
            using var abort = stop.Token.Register(() => StopWorker());
            await WaitReadyAsync(process, stop.Token).ConfigureAwait(false);
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(text, Encoding.UTF8), "text");
            form.Add(new StringContent(profile, Encoding.UTF8), "voice");
            form.Add(new StringContent(staging ?? _profiles, Encoding.UTF8), "voice_dir");
            if (!cached)
            {
                form.Add(new StringContent(transcript, Encoding.UTF8), "reference_text");
                form.Add(new ByteArrayContent(audio), "reference", "reference.wav");
            }
            run.Stage = cached ? "inference" : "referenceEncoding";
            using var response = await _client.PostAsync($"http://127.0.0.1:{_port}/generate", form, stop.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var data = await response.Content.ReadAsByteArrayAsync(stop.Token).ConfigureAwait(false);
            if (data.Length is <= 44 or > 64 * 1024 * 1024)
                throw new InvalidDataException("O Fish S2 Vulkan não gerou um WAV válido.");
            if (staging is not null)
            {
                var fresh = Path.Combine(staging, profile + ".s2voice");
                var checksum = ProfileDigest(fresh) ?? throw new InvalidDataException("O Fish S2 não gerou um perfil de voz válido.");
                File.WriteAllText(fresh + ".sha256", checksum);
                File.Move(fresh, profilePath, overwrite: true);
                File.Move(fresh + ".sha256", checksumPath, overwrite: true);
            }
            using var input = new WaveFileReader(new MemoryStream(data, writable: false));
            var output = new MemoryStream();
            try
            {
                WaveFileWriter.WriteWavFileToStream(new NAudio.Utils.IgnoreDisposeStream(output), new SampleToWaveProvider16(input.ToSampleProvider()));
                stop.Token.ThrowIfCancellationRequested();
                output.Position = 0;
                return output;
            }
            catch { output.Dispose(); throw; }
        }
        catch (Exception error)
        {
            StopWorker();
            token.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested) throw new TimeoutException("O Fish S2 Vulkan excedeu o tempo limite.", error);
            if (error is HttpRequestException && !string.IsNullOrWhiteSpace(_lastDiagnostic))
                throw new IOException($"O Fish S2 Vulkan falhou. {_lastDiagnostic}", error);
            throw;
        }
        finally
        {
            _activeRun = null;
            run.Metrics.ProviderTotalMs = watch.Elapsed.TotalMilliseconds;
            _gate.Release();
            if (staging is not null)
            {
                try { Directory.Delete(staging, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static string? ProfileDigest(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length is < 44 or > 4 * 1024 * 1024) return null;
        using var stream = info.OpenRead();
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private void StartWorker(string audioPath, string transcript, string profile, int layers, int threads, bool gpuCodec)
    {
        StopWorker();
        _lastDiagnostic = null;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var start = new ProcessStartInfo(Path.Combine(Root, "vulkan-build", "s2.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in new[] { "--model", Path.Combine(Root, "s2-pro-q4_k_m.gguf"), "--tokenizer", Path.Combine(Root, "tokenizer.json"),
            "--vulkan", "0", "--gpu-layers", layers.ToString(), gpuCodec ? "--codec-follow-backend" : "--codec-cpu", "--threads", threads.ToString(), "--server", "--host", "127.0.0.1", "--port", _port.ToString(),
            "--save-voice", "--voice", profile, "--voice-dir", _profiles, "--prompt-audio", audioPath, "--prompt-text", transcript })
            start.ArgumentList.Add(arg);
        var process = Process.Start(start) ?? throw new InvalidOperationException("Não foi possível iniciar o Fish S2 Vulkan.");
        _process = process;
        void Log(object sender, DataReceivedEventArgs e)
        {
            if (e.Data is not { Length: > 0 } message || !ReferenceEquals(_process, process)) return;
            _lastDiagnostic = message.Length > 1024 ? message[^1024..] : message;
            _activeRun?.ObserveProgress(message);
            InferenceRun.Event($"Fish S2 Vulkan · {message}");
            if (message.Contains("--- Pipeline Synthesize ---", StringComparison.Ordinal) && _activeRun is { } active)
                active.Stage = "inference";
            lock (_logLock) { _logs.Enqueue("Fish S2 Vulkan · " + _lastDiagnostic); while (_logs.Count > 200) _logs.Dequeue(); }
        }
        process.OutputDataReceived += Log;
        process.ErrorDataReceived += Log;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    private async Task WaitReadyAsync(Process process, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (process.HasExited) throw new IOException($"O Fish S2 Vulkan encerrou ao iniciar. {_lastDiagnostic}");
            using var client = new TcpClient();
            try { await client.ConnectAsync(IPAddress.Loopback, _port, token).ConfigureAwait(false); return; }
            catch (SocketException) { await Task.Delay(250, token).ConfigureAwait(false); }
        }
    }

    private void StopWorker()
    {
        var process = Interlocked.Exchange(ref _process, null);
        if (process is null) return;
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException) { }
        process.Dispose();
    }

    public void Dispose()
    {
        _disposed = true;
        StopWorker();
        _client.Dispose();
        _gate.Dispose();
    }
}

internal sealed class WslFishS2Session : IDisposable
{
    private const int MaximumWaveBytes = 64 * 1024 * 1024;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly PetWslConfiguration _configuration = new();
    private Process? _process;
    private bool _gpuCodec;
    private bool _disposed;
    private volatile string? _lastDiagnostic;
    private InferenceRun? _activeRun;
    private readonly object _logLock = new();
    private readonly Queue<string> _recentLogs = new();
    internal string RecentLogs
    {
        get { lock (_logLock) return string.Join(Environment.NewLine, _recentLogs); }
    }
    internal void ClearLogs()
    {
        lock (_logLock) _recentLogs.Clear();
    }

    internal Task<Stream> SynthesizeAsync(string text, string voice, CancellationToken token, bool gpuCodec)
    {
        if (text.Trim().EnumerateRunes().Count() is 0 or > 6000)
            throw new ArgumentException("O Fish S2 aceita de 1 a 6000 caracteres por fala.");
        if (!WslFishVoice.ListVoices(_configuration).Contains(voice, StringComparer.Ordinal))
            throw new InvalidOperationException("Selecione uma voz Fish com referência e transcrição disponíveis.");

        return new InferenceRun("fishSpeech", "speechSynthesis", voice)
            .ExecuteAsync(run => RunAsync(text, voice, gpuCodec, run, token), token);
    }

    private async Task<Stream> RunAsync(string text, string voice, bool gpuCodec, InferenceRun run, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(50));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
        var watch = Stopwatch.StartNew();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            stop.Token.ThrowIfCancellationRequested();
            var reused = _process is { HasExited: false } && _gpuCodec == gpuCodec;
            var process = reused ? _process! : StartWorker(voice, gpuCodec);
            InferenceRun.Event($"Fish S2 WSL · {voice} · {(reused ? "modelo residente" : "iniciando modelo")} · PID {process.Id}");
            _activeRun = run;
            run.Details["modelVersion"] = "S2 Pro";
            run.Details["device"] = "cpu";
            run.Details["gpuCodecRequested"] = gpuCodec;
            run.Details["workerReused"] = reused;
            run.Details["workerProcessId"] = process.Id;
            run.Stage = "worker";

            using var abort = stop.Token.Register(() => StopProcess(process));
            var input = process.StandardInput.BaseStream;
            var request = JsonSerializer.SerializeToUtf8Bytes(new { text, voice });
            await input.WriteAsync(request, stop.Token).ConfigureAwait(false);
            await input.WriteAsync("\n"u8.ToArray(), stop.Token).ConfigureAwait(false);
            await input.FlushAsync(stop.Token).ConfigureAwait(false);

            var output = process.StandardOutput.BaseStream;
            var header = new byte[sizeof(int)];
            await output.ReadExactlyAsync(header, stop.Token).ConfigureAwait(false);
            var size = BinaryPrimitives.ReadInt32LittleEndian(header);
            if (size == -1) throw new FishTextException();
            if (size is <= 44 or > MaximumWaveBytes)
                throw new InvalidDataException("O Fish S2 retornou um WAV com tamanho inválido.");
            var wav = new byte[size];
            await output.ReadExactlyAsync(wav, stop.Token).ConfigureAwait(false);
            stop.Token.ThrowIfCancellationRequested();
            return new MemoryStream(wav, writable: false);
        }
        catch (FishTextException) { throw; }
        catch (Exception error)
        {
            var lastDiagnostic = _lastDiagnostic;
            ReleaseWorker();
            token.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
                throw new TimeoutException("O Fish S2 no WSL excedeu o tempo limite.", error);
            if (error is IOException && !string.IsNullOrWhiteSpace(lastDiagnostic))
                throw new IOException($"O processo Fish S2 encerrou antes de entregar o áudio. {lastDiagnostic}", error);
            throw;
        }
        finally
        {
            _activeRun = null;
            run.Metrics.ProviderTotalMs = watch.Elapsed.TotalMilliseconds;
            _gate.Release();
        }
    }

    private sealed class FishTextException() : ArgumentException("O Fish S2 aceita de 1 a 6000 caracteres por fala.");

    private Process StartWorker(string voice, bool gpuCodec)
    {
        ReleaseWorker();
        _lastDiagnostic = null;
        var start = _configuration.FishS2(WslFishVoice.WorkerCode, voice, gpuCodec);
        start.ArgumentList.Add("--resident");
        var process = Process.Start(start)
            ?? throw new InvalidOperationException("Não foi possível iniciar o Fish S2 no WSL.");
        _process = process;
        _gpuCodec = gpuCodec;
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is { Length: > 0 } message && ReferenceEquals(_process, process))
            {
                _lastDiagnostic = message.Length > 1024 ? message[^1024..] : message;
                _activeRun?.ObserveProgress(message);
                InferenceRun.Event($"Fish S2 WSL · {message}");
                lock (_logLock)
                {
                    _recentLogs.Enqueue(_lastDiagnostic);
                    while (_recentLogs.Count > 200) _recentLogs.Dequeue();
                }
            }
        };
        process.BeginErrorReadLine();
        return process;
    }

    private static void StopProcess(Process process)
    {
        try { process.StandardInput.BaseStream.Close(); }
        catch (Exception error) when (error is IOException or InvalidOperationException) { }
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException) { }
    }

    private void ReleaseWorker()
    {
        if (_process is not { } process)
            return;
        _process = null;
        StopProcess(process);
        process.Dispose();
    }

    public void Dispose()
    {
        // The window finishes or cancels its active synthesis before closing.
        _disposed = true;
        ReleaseWorker();
        _gate.Dispose();
    }
}
