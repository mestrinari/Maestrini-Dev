using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MaestriniDev.Services.MusicTutor.Rhythm;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor;

/// <summary>
/// Executa análise musical offline (SwiftF0, PESTO, Chordino e BTC) no WSL Ubuntu via <see cref="PetProcessRunner"/>.
/// </summary>
public static class WslMusicAnalysisService
{
    private const int MaximumOutputBytes = 16 * 1024 * 1024;
    private static readonly TimeSpan DefaultHealthTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan CheckpointIdentityTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan DefaultAnalysisTimeout = TimeSpan.FromMinutes(15);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false
    };

    private sealed record PianoIdentity(
        [property: JsonPropertyName("script_sha256")] string Script,
        [property: JsonPropertyName("checkpoint_sha256")] string Checkpoint);

    public static Task<MusicHealthReport> RunHealthCheckAsync(CancellationToken cancellationToken = default) =>
        RunHealthCheckAsync(new MusicWslConfiguration(), cancellationToken);

    internal static Task<MusicHealthReport> RunHealthCheckAsync(
        MusicWslConfiguration configuration,
        CancellationToken cancellationToken = default) =>
        RunHealthCheckAsync(configuration, ExecuteHealthStartInfoAsync, cancellationToken);

    internal static async Task<MusicHealthReport> RunHealthCheckAsync(
        MusicWslConfiguration configuration,
        Func<ProcessStartInfo, string, CancellationToken, Task<MusicHealthReport>> runner,
        CancellationToken cancellationToken = default)
    {
        var primary = await runner(configuration.BuildHealthStartInfo(), "MusicAudio health no WSL", cancellationToken)
            .ConfigureAwait(false);
        var engines = new Dictionary<string, bool>(primary.Engines, StringComparer.Ordinal);
        var versions = new Dictionary<string, string>(primary.Versions, StringComparer.Ordinal);
        var warnings = new List<string>(primary.Warnings);

        try
        {
            var piano = await runner(configuration.BuildPianoHealthStartInfo(), "Piano health no WSL", cancellationToken)
                .ConfigureAwait(false);
            engines["piano_transcription"] = piano.Ok;
            foreach (var (key, value) in piano.Versions)
                versions.TryAdd($"piano.{key}", value);
            foreach (var warning in piano.Warnings)
                warnings.Add($"piano: {warning}");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error)
        {
            engines["piano_transcription"] = false;
            warnings.Add($"piano: {error.Message}");
        }

        return primary with { Engines = engines, Versions = versions, Warnings = warnings };
    }

    internal static async Task<(bool Available, string Message)> CheckPianoAvailabilityAsync(
        CancellationToken token = default,
        MusicWslConfiguration? configuration = null)
    {
        try
        {
            var health = await ExecuteHealthStartInfoAsync(
                (configuration ?? new MusicWslConfiguration()).BuildPianoHealthStartInfo(),
                "Diagnóstico do piano no WSL",
                token).ConfigureAwait(false);
            return health.Ok
                ? (true, "Motor de piano (WSL venv audio-piano) disponível.")
                : (false, "Motor de piano indisponível no WSL (venv audio-piano): " + string.Join(" ", health.Warnings));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            return (false, "Motor de piano indisponível no WSL (venv audio-piano): " + error.Message);
        }
    }

    internal static async Task EnsurePianoAvailableAsync(CancellationToken token)
    {
        var check = await CheckPianoAvailabilityAsync(token).ConfigureAwait(false);
        if (!check.Available)
            throw new InvalidOperationException(check.Message);
    }

    private static async Task<MusicHealthReport> ExecuteHealthStartInfoAsync(
        ProcessStartInfo start,
        string provider,
        CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        try
        {
            await PetProcessRunner.RunAsync(
                start,
                Stream.Null,
                output,
                MaximumOutputBytes,
                provider,
                DefaultHealthTimeout,
                cancellationToken,
                includeErrorDetail: true,
                retainErrorTailOnly: true).ConfigureAwait(false);
        }
        catch (PetProcessExitException) when (output.Length > 0)
        {
            return DeserializeJson<MusicHealthReport>(output, provider);
        }

        return DeserializeJson<MusicHealthReport>(output, provider);
    }

    internal static async Task<MusicAnalysisResult> AnalyzeWavCachedAsync(
        string wavPath,
        StageArtifactStore store,
        MusicWslConfiguration? configuration = null,
        MusicAnalysisOptions? options = null,
        Func<string, MusicWslConfiguration, MusicAnalysisOptions, CancellationToken, Task<MusicAnalysisResult>>? producer = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wavPath);
        ArgumentNullException.ThrowIfNull(store);
        configuration ??= new MusicWslConfiguration();
        options ??= new MusicAnalysisOptions();
        options.Pitch?.Validate();
        options.Harmony?.Validate();
        options.BasicPitch?.Validate();
        options.Piano?.Validate();
        var start = configuration.BuildAnalysisStartInfo(options);
        var parameterHashes = await IdentifyAnalysisAsync(start, options, cancellationToken).ConfigureAwait(false);
        if (parameterHashes is null)
            return await Produce(cancellationToken).ConfigureAwait(false);

        async Task<MusicAnalysisResult> Produce(CancellationToken token)
        {
            var result = await (producer is null
                ? ExecuteAnalysisAsync(wavPath, start, options, token)
                : producer(wavPath, configuration, options, token)).ConfigureAwait(false);
            return ValidateAnalysisResult(result, options.Mode);
        }

        async Task<MusicAnalysisResult> ReadCached(string path, CancellationToken token)
        {
            var json = await File.ReadAllTextAsync(path, Encoding.UTF8, token).ConfigureAwait(false);
            return ValidateAnalysisResult(JsonSerializer.Deserialize<MusicAnalysisResult>(json, JsonOptions)
                ?? throw new InvalidDataException("Cache de análise musical retornou JSON nulo."), options.Mode);
        }

        MusicAnalysisResult? reused = null;
        async Task<bool> IsReusable(string path, CancellationToken token)
        {
            try
            {
                var cached = await ReadCached(path, token).ConfigureAwait(false);
                if (cached.Status == "PartialSuccess" || (cached.Status is null && cached.Warnings.Count > 0 &&
                    options.Mode != MusicAnalysisMode.PianoTranscribe))
                    return false;
                reused = cached;
                return true;
            }
            catch (Exception error) when (error is JsonException or InvalidDataException)
            {
                return false;
            }
        }

        var audioHash = await StageArtifactStore.HashFileAsync(wavPath, cancellationToken).ConfigureAwait(false);
        var stageName = options.Mode == MusicAnalysisMode.PianoTranscribe ? "music-piano" : "music-analysis";
        var key = StageArtifactStore.StageKey(audioHash, stageName, "2", options.Mode.ToString(), parameterHashes);
        MusicAnalysisResult? producedResult = null;
        try
        {
            var artifact = await store.GetOrCreateAsync(key, async (outputPath, token) =>
            {
                var result = await Produce(token).ConfigureAwait(false);
                producedResult = result;
                var after = await IdentifyAnalysisAsync(start, options, token).ConfigureAwait(false);
                if (after is null)
                {
                    // Se apenas a pós-verificação de identidade via WSL falhou/expirou, não descartar a transcrição já concluída.
                    throw new IdentityProbeBypassException();
                }
                if (!parameterHashes.SequenceEqual(after) ||
                    audioHash != await StageArtifactStore.HashFileAsync(wavPath, token).ConfigureAwait(false))
                    throw new IOException("O áudio ou os arquivos do analisador mudaram durante a análise. Execute novamente.");
                await File.WriteAllTextAsync(outputPath, JsonSerializer.Serialize(result), Encoding.UTF8, token).ConfigureAwait(false);
            }, cancellationToken, IsReusable).ConfigureAwait(false);

            return reused ?? await ReadCached(artifact.Path, cancellationToken).ConfigureAwait(false);
        }
        catch (IdentityProbeBypassException) when (producedResult is not null)
        {
            return producedResult;
        }
    }

    private sealed class IdentityProbeBypassException : Exception;

    private static async Task<Dictionary<string, string>?> IdentifyAnalysisAsync(
        ProcessStartInfo start, MusicAnalysisOptions options, CancellationToken token)
    {
        var args = start.ArgumentList;
        var identity = new Dictionary<string, string> { ["command"] = JsonSerializer.Serialize(args) };
        var files = new Dictionary<string, string> { ["script"] = args[args.IndexOf("--mode") - 1] };
        if (options.Mode == MusicAnalysisMode.PianoTranscribe)
        {
            var checkpoint = args.IndexOf("--checkpoint");
            if (checkpoint < 0)
            {
                // The worker resolves the default checkpoint under the WSL user's actual home.
                var resolved = await ReadPianoIdentityAsync(start, token).ConfigureAwait(false);
                if (resolved is null)
                    return null;
                identity["script_sha256"] = resolved.Script;
                identity["checkpoint_sha256"] = resolved.Checkpoint;
                return identity;
            }
            files["checkpoint"] = args[checkpoint + 1];
        }
        else if (options.Engines is { Count: > 0 }
            ? options.Engines.SelectMany(engine => engine.Split(',')).Any(engine => engine.Trim().Equals("btc", StringComparison.OrdinalIgnoreCase))
            : options.Mode is MusicAnalysisMode.Full or MusicAnalysisMode.Chords)
        {
            files["checkpoint"] = args[args.IndexOf("--btc-checkpoint") + 1];
            var repo = args[args.IndexOf("--btc-repo") + 1].TrimEnd('/');
            files["btc_config"] = repo + "/run_config.yaml";
            files["btc_model"] = repo + "/btc_model.py";
        }

        try
        {
            foreach (var (role, wslPath) in files)
            {
                var path = wslPath;
                if (OperatingSystem.IsWindows())
                {
                    path = MusicWslConfiguration.ConvertWslPathToWindows(wslPath);
                    if (path == wslPath)
                    {
                        var distro = args[args.IndexOf("-d") + 1];
                        if (distro.IndexOfAny(['\\', '/', ':']) >= 0)
                            return null;
                        path = $@"\\wsl.localhost\{distro}{wslPath.Replace('/', '\\')}";
                    }
                }
                identity[role + "_sha256"] = await StageArtifactStore.HashFileAsync(path, token).ConfigureAwait(false);
            }
            return identity;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static async Task<PianoIdentity?> ReadPianoIdentityAsync(ProcessStartInfo start, CancellationToken token)
    {
        var probe = new ProcessStartInfo(start.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in start.ArgumentList)
            probe.ArgumentList.Add(argument);
        probe.ArgumentList[probe.ArgumentList.IndexOf("--mode") + 1] = "identity";
        using var output = new MemoryStream();
        try
        {
            await PetProcessRunner.RunAsync(probe, Stream.Null, output, 8 * 1024,
                "Identidade dos artefatos de piano", CheckpointIdentityTimeout, token, retainErrorTailOnly: true).ConfigureAwait(false);
            var identity = DeserializeJson<PianoIdentity>(output, "Identidade dos artefatos de piano");
            return IsSha256(identity.Script) && IsSha256(identity.Checkpoint) ? identity : null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or Win32Exception or TimeoutException or PetProcessExitException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static Task<MusicAnalysisResult> AnalyzeWavAsync(
        string wavPath,
        MusicAnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        AnalyzeWavAsync(wavPath, new MusicWslConfiguration(), options, cancellationToken);

    internal static Task<MusicAnalysisResult> AnalyzeWavAsync(
        string wavPath,
        MusicWslConfiguration configuration,
        MusicAnalysisOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wavPath);
        options ??= new MusicAnalysisOptions();
        options.Pitch?.Validate();
        options.Harmony?.Validate();
        options.BasicPitch?.Validate();
        options.Piano?.Validate();
        return ExecuteAnalysisAsync(wavPath, configuration.BuildAnalysisStartInfo(options), options, cancellationToken);
    }

    private static Task<MusicAnalysisResult> ExecuteAnalysisAsync(
        string wavPath, ProcessStartInfo start, MusicAnalysisOptions options, CancellationToken cancellationToken) =>
        new InferenceRun("wsl", options.Mode.ToString(), null).ExecuteAsync(async run =>
        {
            var piano = options.Mode == MusicAnalysisMode.PianoTranscribe;
            var timeout = options.Timeout ?? (piano ? TimeSpan.FromMinutes(20) : DefaultAnalysisTimeout);
            var provider = piano ? "Transcrição de piano no WSL" : "MusicAudio no WSL";
            using var wav = PreparedWaveInput.OpenForTranscription(wavPath, cancellationToken);
            using var output = new MemoryStream();

            try
            {
                await PetProcessRunner.RunAsync(
                    start, wav, output, piano ? 16 * 1024 * 1024 : MaximumOutputBytes, provider, timeout,
                    cancellationToken, includeErrorDetail: piano, retainErrorTailOnly: true).ConfigureAwait(false);
            }
            catch (PetProcessExitException error) when (!piano && TryReadWorkerFailure(output, provider) is { } message)
            {
                throw new InvalidDataException(message, error);
            }

            run.Stage = "validation";
            var started = Stopwatch.GetTimestamp();
            var result = ValidateAnalysisResult(DeserializeJson<MusicAnalysisResult>(output, provider), options.Mode);
            run.Metrics.ValidationMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            run.Metrics.AudioSeconds = result.DurationSeconds;
            run.PartialResult = result.Status == "PartialSuccess";
            return result;
        }, cancellationToken);

    private static string? TryReadWorkerFailure(MemoryStream output, string provider)
    {
        try
        {
            var result = DeserializeJson<MusicAnalysisResult>(output, provider);
            return result.Status is "Failed" or "MissingDependency" or "InvalidConfiguration" ? FailureMessage(result) : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static string FailureMessage(MusicAnalysisResult result)
    {
        var detail = result.Warnings?.FirstOrDefault();
        return string.IsNullOrWhiteSpace(detail)
            ? "A análise musical falhou. Nenhum motor retornou um resultado válido."
            : $"A análise musical falhou. {detail}";
    }

    private static MusicAnalysisResult ValidateAnalysisResult(MusicAnalysisResult result, MusicAnalysisMode mode)
    {
        if (mode == MusicAnalysisMode.PianoTranscribe &&
            result.Transcription is not { Engine: TranscriptionResult.PianoEngine, Notes: not null })
            throw new InvalidDataException("O worker de piano não retornou uma transcrição válida.");
        if (result.Status is not (null or "Completed" or "PartialSuccess") || result.Warnings is null ||
            (result.Tuner?.Engines is not { Count: > 0 } && result.Chords?.Engines is not { Count: > 0 } &&
             result.Transcription?.Notes is null))
            throw new InvalidDataException(FailureMessage(result));
        return result;
    }

    private static T DeserializeJson<T>(MemoryStream output, string provider)
    {
        var json = Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length).TrimStart('\uFEFF').Trim();
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException($"{provider} não retornou dados JSON.");

        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions)
                ?? throw new InvalidDataException($"{provider} retornou JSON nulo.");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"{provider} retornou JSON inválido.", error);
        }
    }
}

