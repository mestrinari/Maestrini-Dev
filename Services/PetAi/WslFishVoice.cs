using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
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
            "--vulkan", "0", "--gpu-layers", "18", "--codec-cpu", "--threads", "12",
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
                run.Details["device"] = "Vulkan 0, 18 camadas";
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

    internal static async Task<Stream> SynthesizeAsync(string text, string voice, CancellationToken token,
        bool s2 = false, bool gpuCodec = false)
    {
        token.ThrowIfCancellationRequested();
        var configuration = new PetWslConfiguration();
        if (!ListVoices(configuration).Contains(voice, StringComparer.Ordinal))
            throw new InvalidOperationException("Selecione uma voz Fish com referência e transcrição disponíveis.");

        var start = s2 ? configuration.FishS2(WorkerCode, voice, gpuCodec) : configuration.Fish(WorkerCode, voice);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(text), writable: false);
        return await new InferenceRun("fishSpeech", "speechSynthesis", voice)
            .ExecuteAsync(run =>
            {
                run.Details["modelVersion"] = s2 ? "S2 Pro" : "1.5";
                run.Details["device"] = "cpu";
                if (s2)
                    run.Details["gpuCodecRequested"] = gpuCodec;
                return WslWaveCapture.RunAsync(start, input, 64 * 1024 * 1024, "Fish Speech no WSL",
                    TimeSpan.FromMinutes(50), token, includeErrorDetail: true);
            }, token).ConfigureAwait(false);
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
            if (size is <= 44 or > MaximumWaveBytes)
                throw new InvalidDataException("O Fish S2 retornou um WAV com tamanho inválido.");
            var wav = new byte[size];
            await output.ReadExactlyAsync(wav, stop.Token).ConfigureAwait(false);
            stop.Token.ThrowIfCancellationRequested();
            return new MemoryStream(wav, writable: false);
        }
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
            run.Metrics.ProviderTotalMs = watch.Elapsed.TotalMilliseconds;
            _gate.Release();
        }
    }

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
