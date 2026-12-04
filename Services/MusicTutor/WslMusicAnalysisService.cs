using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
    private const int MaximumOutputBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan DefaultHealthTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DefaultAnalysisTimeout = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false
    };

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

    private static async Task<MusicHealthReport> ExecuteHealthStartInfoAsync(
        ProcessStartInfo start,
        string provider,
        CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        await PetProcessRunner.RunAsync(
            start,
            Stream.Null,
            output,
            MaximumOutputBytes,
            provider,
            DefaultHealthTimeout,
            cancellationToken,
            retainErrorTailOnly: true).ConfigureAwait(false);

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
        producer ??= AnalyzeWavAsync;

        var audioHash = await StageArtifactStore.HashFileAsync(wavPath, cancellationToken).ConfigureAwait(false);
        var parameters = configuration.DescribeAnalysisCacheParameters(options);
        var scriptName = options.Mode == MusicAnalysisMode.PianoTranscribe ? "analyze_piano.py" : "analyze_music.py";
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Tools", "MusicAudio", scriptName);
        if (File.Exists(scriptPath))
            parameters["script_sha256"] = await StageArtifactStore.HashFileAsync(scriptPath, cancellationToken).ConfigureAwait(false);

        var stageName = options.Mode == MusicAnalysisMode.PianoTranscribe ? "music-piano" : "music-analysis";
        var key = StageArtifactStore.StageKey(audioHash, stageName, "1", options.Mode.ToString(), parameters);
        var artifact = await store.GetOrCreateAsync(key, async (outputPath, token) =>
        {
            var result = await producer(wavPath, configuration, options, token).ConfigureAwait(false);
            await File.WriteAllTextAsync(outputPath, JsonSerializer.Serialize(result), Encoding.UTF8, token).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        var json = await File.ReadAllTextAsync(artifact.Path, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize<MusicAnalysisResult>(json, JsonOptions)
            ?? throw new InvalidDataException("Cache de análise musical retornou JSON nulo.");
    }

    public static Task<MusicAnalysisResult> AnalyzeWavAsync(
        string wavPath,
        MusicAnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        AnalyzeWavAsync(wavPath, new MusicWslConfiguration(), options, cancellationToken);

    internal static async Task<MusicAnalysisResult> AnalyzeWavAsync(
        string wavPath,
        MusicWslConfiguration configuration,
        MusicAnalysisOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wavPath);
        options ??= new MusicAnalysisOptions();

        var piano = options.Mode == MusicAnalysisMode.PianoTranscribe;
        var timeout = options.Timeout ?? (piano ? TimeSpan.FromMinutes(20) : DefaultAnalysisTimeout);
        var provider = piano ? "Transcrição de piano no WSL" : "MusicAudio no WSL";
        var start = configuration.BuildAnalysisStartInfo(options);
        using var wav = PreparedWaveInput.OpenForTranscription(wavPath, cancellationToken);
        using var output = new MemoryStream();

        await PetProcessRunner.RunAsync(
            start,
            wav,
            output,
            piano ? 16 * 1024 * 1024 : MaximumOutputBytes,
            provider,
            timeout,
            cancellationToken,
            includeErrorDetail: piano,
            retainErrorTailOnly: true).ConfigureAwait(false);

        var result = DeserializeJson<MusicAnalysisResult>(output, provider);
        if (piano && result.Transcription is not { Engine: TranscriptionResult.PianoEngine, Notes: not null })
            throw new InvalidDataException("O worker de piano não retornou uma transcrição válida.");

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

