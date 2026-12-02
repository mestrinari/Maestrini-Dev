using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MaestriniDev.Services.MusicTutor.Rhythm;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor;

public sealed record StemHealthReport(
    [property: JsonPropertyName("schema_version")] string SchemaVersion,
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("versions")] IReadOnlyDictionary<string, string> Versions,
    [property: JsonPropertyName("warnings")] IReadOnlyList<string> Warnings);

public sealed record StemFileInfo(string Name, string WslPath, string WindowsPath)
{
    public override string ToString() => $"{Name}  ({Path.GetFileName(WindowsPath)})";
}

public sealed record StemSeparationResult(
    string SchemaVersion,
    string Model,
    double LatencyMs,
    string OutputDirectory,
    IReadOnlyList<StemFileInfo> Stems,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Executa separação de stems (Demucs v4 em CPU) via WSL Ubuntu usando <see cref="PetProcessRunner"/>.
/// </summary>
public static class WslStemSeparationService
{
    private const int MaximumOutputBytes = 1024 * 1024;
    private static readonly TimeSpan HealthTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SeparationTimeout = TimeSpan.FromMinutes(15);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false
    };

    private sealed record RawStemEntry(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("wsl_path")] string WslPath);

    private sealed record RawSeparationResult(
        [property: JsonPropertyName("schema_version")] string SchemaVersion,
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("latency_ms")] double LatencyMs,
        [property: JsonPropertyName("output_dir")] string OutputDir,
        [property: JsonPropertyName("stems")] IReadOnlyList<RawStemEntry> Stems,
        [property: JsonPropertyName("warnings")] IReadOnlyList<string> Warnings);

    public static Task<StemHealthReport> RunHealthCheckAsync(CancellationToken cancellationToken = default) =>
        RunHealthCheckAsync(new MusicWslConfiguration(), cancellationToken);

    internal static async Task<StemHealthReport> RunHealthCheckAsync(
        MusicWslConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        var start = configuration.BuildStemsHealthStartInfo();
        using var output = new MemoryStream();
        await PetProcessRunner.RunAsync(
            start,
            Stream.Null,
            output,
            MaximumOutputBytes,
            "Demucs health no WSL",
            HealthTimeout,
            cancellationToken).ConfigureAwait(false);

        return DeserializeJson<StemHealthReport>(output, "Demucs health no WSL");
    }

    public static Task<StemSeparationResult> SeparateAsync(
        string windowsInputPath,
        string windowsOutputDir,
        string model = "htdemucs_6s",
        CancellationToken cancellationToken = default) =>
        SeparateAsync(windowsInputPath, windowsOutputDir, model, new MusicWslConfiguration(), null, cancellationToken);

    internal static async Task<StemSeparationResult> SeparateAsync(
        string windowsInputPath,
        string windowsOutputDir,
        string model,
        MusicWslConfiguration configuration,
        DemucsParameters? parameters = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(windowsInputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(windowsOutputDir);
        if (model is not ("htdemucs_6s" or "htdemucs"))
            throw new ArgumentException("Modelo Demucs inválido. Use htdemucs_6s ou htdemucs.", nameof(model));
        if (!File.Exists(windowsInputPath))
            throw new FileNotFoundException("Arquivo de áudio de entrada não encontrado.", windowsInputPath);

        Directory.CreateDirectory(windowsOutputDir);
        var start = configuration.BuildStemsSeparateStartInfo(windowsInputPath, windowsOutputDir, model, parameters);
        using var output = new MemoryStream();

        await PetProcessRunner.RunAsync(
            start,
            Stream.Null,
            output,
            MaximumOutputBytes,
            "Demucs no WSL",
            SeparationTimeout,
            cancellationToken).ConfigureAwait(false);

        var raw = DeserializeJson<RawSeparationResult>(output, "Demucs no WSL");
        var stems = raw.Stems
            .Select(s => new StemFileInfo(s.Name, s.WslPath, MusicWslConfiguration.ConvertWslPathToWindows(s.WslPath)))
            .ToArray();

        return new StemSeparationResult(
            raw.SchemaVersion,
            raw.Model,
            raw.LatencyMs,
            MusicWslConfiguration.ConvertWslPathToWindows(raw.OutputDir),
            stems,
            raw.Warnings);
    }

    private sealed record CachedStemsPayload(StemSeparationResult Result, Dictionary<string, string> StemHashes);

    internal static async Task<StemSeparationResult> SeparateCachedAsync(
        string windowsInputPath,
        string windowsOutputDir,
        StageArtifactStore store,
        string model = "htdemucs_6s",
        MusicWslConfiguration? configuration = null,
        Func<string, string, string, MusicWslConfiguration, CancellationToken, Task<StemSeparationResult>>? producer = null,
        DemucsParameters? demucsParameters = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(windowsInputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(windowsOutputDir);
        ArgumentNullException.ThrowIfNull(store);
        configuration ??= new MusicWslConfiguration();
        producer ??= (inPath, outDir, mdl, cfg, tok) => SeparateAsync(inPath, outDir, mdl, cfg, demucsParameters, tok);

        var audioHash = await StageArtifactStore.HashFileAsync(windowsInputPath, cancellationToken).ConfigureAwait(false);
        var parameters = configuration.DescribeStemsCacheParameters(model, windowsOutputDir, demucsParameters);
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Tools", "MusicAudio", "separate_stems.py");
        if (File.Exists(scriptPath))
            parameters["script_sha256"] = await StageArtifactStore.HashFileAsync(scriptPath, cancellationToken).ConfigureAwait(false);

        var key = StageArtifactStore.StageKey(audioHash, "demucs-stems", "1", model, parameters);
        async Task WritePayloadAsync(string outputPath, StemSeparationResult result, CancellationToken token)
        {
            var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var stem in result.Stems)
                if (File.Exists(stem.WindowsPath))
                    hashes[stem.Name] = await StageArtifactStore.HashFileAsync(stem.WindowsPath, token).ConfigureAwait(false);
            var payload = new CachedStemsPayload(result, hashes);
            await File.WriteAllTextAsync(outputPath, JsonSerializer.Serialize(payload), Encoding.UTF8, token).ConfigureAwait(false);
        }

        var artifact = await store.GetOrCreateAsync(key, async (outputPath, token) =>
        {
            var separated = await producer(windowsInputPath, windowsOutputDir, model, configuration, token).ConfigureAwait(false);
            await WritePayloadAsync(outputPath, separated, token).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        var cached = JsonSerializer.Deserialize<CachedStemsPayload>(
            await File.ReadAllTextAsync(artifact.Path, Encoding.UTF8, cancellationToken).ConfigureAwait(false),
            JsonOptions);

        if (cached is not null && await AllStemsIntactAsync(cached, cancellationToken).ConfigureAwait(false))
            return cached.Result;

        var fresh = await producer(windowsInputPath, windowsOutputDir, model, configuration, cancellationToken).ConfigureAwait(false);
        var artifactDir = Path.GetDirectoryName(artifact.Path);
        if (artifactDir is not null && Directory.Exists(artifactDir))
            Directory.Delete(artifactDir, recursive: true);
        await store.GetOrCreateAsync(key, (outputPath, token) => WritePayloadAsync(outputPath, fresh, token), cancellationToken)
            .ConfigureAwait(false);
        return fresh;
    }

    private static async Task<bool> AllStemsIntactAsync(CachedStemsPayload cached, CancellationToken token)
    {
        if (cached.Result.Stems.Count == 0)
            return false;

        foreach (var stem in cached.Result.Stems)
        {
            if (!File.Exists(stem.WindowsPath) || !cached.StemHashes.TryGetValue(stem.Name, out var expected))
                return false;
            var actual = await StageArtifactStore.HashFileAsync(stem.WindowsPath, token).ConfigureAwait(false);
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
                return false;
        }
        return true;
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

