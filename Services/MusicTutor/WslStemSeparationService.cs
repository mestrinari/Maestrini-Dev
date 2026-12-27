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
using NAudio.Wave;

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
    private static readonly TimeSpan HealthTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan SeparationTimeout = TimeSpan.FromMinutes(15);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SortedDictionary<string, string>> IdentityCache = new(StringComparer.Ordinal);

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
        PublishRunAsync(windowsInputPath, windowsOutputDir, model,
            (input, staging, token) => RunWorkerAsync(input, staging, model, new MusicWslConfiguration(), null, token),
            cancellationToken);

    private static async Task<StemSeparationResult> RunWorkerAsync(
        string windowsInputPath,
        string windowsOutputDir,
        string model,
        MusicWslConfiguration configuration,
        DemucsParameters? parameters = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(windowsInputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(windowsOutputDir);
        ExpectedStems(model);
        if (!File.Exists(windowsInputPath))
            throw new FileNotFoundException("Arquivo de áudio de entrada não encontrado.", windowsInputPath);

        Directory.CreateDirectory(windowsOutputDir);
        var start = configuration.BuildStemsSeparateStartInfo(windowsInputPath, windowsOutputDir, model, parameters);
        using var output = new MemoryStream();

        await PetProcessRunner.RunInferenceAsync(
            start,
            Stream.Null,
            output,
            MaximumOutputBytes,
            "Demucs no WSL",
            model == "htdemucs_ft" ? TimeSpan.FromHours(1) : SeparationTimeout,
            cancellationToken, includeErrorDetail: true, retainErrorTailOnly: true, model: model).ConfigureAwait(false);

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
        ExpectedStems(model);
        demucsParameters?.Validate();

        var audioHash = await StageArtifactStore.HashFileAsync(windowsInputPath, cancellationToken).ConfigureAwait(false);
        var parameters = configuration.DescribeStemsCacheParameters(model, windowsOutputDir, demucsParameters);
        if (producer is null)
        {
            var identityCacheKey = $"{model}|{parameters["distro"]}|{parameters["user"]}|{parameters["python"]}|{parameters["cache_dir"]}|{parameters["script_override"]}";
            if (!IdentityCache.TryGetValue(identityCacheKey, out var identityFields))
            {
                using var identity = new MemoryStream();
                await PetProcessRunner.RunAsync(configuration.BuildStemsIdentityStartInfo(model), Stream.Null, identity,
                    MaximumOutputBytes, "Ambiente local do Demucs", HealthTimeout, cancellationToken,
                    includeErrorDetail: true, retainErrorTailOnly: true).ConfigureAwait(false);
                identityFields = DeserializeJson<SortedDictionary<string, string>>(identity, "Ambiente local do Demucs");
                if (!identityFields.TryGetValue("weights_sha256", out var weights) || weights.Length != 64
                    || !identityFields.TryGetValue("worker_sha256", out var script) || script.Length != 64)
                    throw new InvalidDataException("O Demucs não identificou os pesos locais e o script em uso.");
                IdentityCache[identityCacheKey] = identityFields;
            }
            parameters["identity"] = JsonSerializer.Serialize(identityFields);
        }
        producer ??= (inPath, outDir, mdl, cfg, tok) => RunWorkerAsync(inPath, outDir, mdl, cfg, demucsParameters, tok);

        var key = StageArtifactStore.StageKey(audioHash, "demucs-stems", "2", model, parameters);
        StemSeparationResult? result = null;
        string? producedRoot = null;
        try
        {
            await store.GetOrCreateAsync(key, async (outputPath, token) =>
            {
                result = await PublishRunAsync(windowsInputPath, windowsOutputDir, model,
                    (input, staging, runToken) => producer(input, staging, model, configuration, runToken), token,
                    root => producedRoot = root).ConfigureAwait(false);
                if (audioHash != await StageArtifactStore.HashFileAsync(windowsInputPath, token).ConfigureAwait(false))
                    throw new IOException("O áudio de entrada mudou durante a separação. Tente novamente.");
                var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var stem in result.Stems)
                    hashes[stem.Name] = await StageArtifactStore.HashFileAsync(stem.WindowsPath, token).ConfigureAwait(false);
                await File.WriteAllTextAsync(outputPath,
                    JsonSerializer.Serialize(new CachedStemsPayload(result, hashes)), Encoding.UTF8, token).ConfigureAwait(false);
            }, cancellationToken, async (path, token) =>
            {
                try
                {
                    var cached = JsonSerializer.Deserialize<CachedStemsPayload>(
                        await File.ReadAllTextAsync(path, Encoding.UTF8, token).ConfigureAwait(false), JsonOptions);
                    if (cached is null || !await AllStemsIntactAsync(cached, token).ConfigureAwait(false)) return false;
                    result = cached.Result;
                    return true;
                }
                catch (JsonException) { return false; }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }).ConfigureAwait(false);
            return result ?? throw new InvalidDataException("Demucs concluiu sem resultado publicado.");
        }
        catch
        {
            if (producedRoot is not null) DeleteUnpublishedFolder(producedRoot);
            throw;
        }
    }

    private static async Task<StemSeparationResult> PublishRunAsync(string input, string output, string model,
        Func<string, string, CancellationToken, Task<StemSeparationResult>> run, CancellationToken token,
        Action<string>? published = null)
    {
        token.ThrowIfCancellationRequested();
        var expected = ExpectedStems(model);
        var root = Path.GetFullPath(output);
        var destination = Path.Combine(root, $"run-{Guid.NewGuid():N}");
        var staging = destination + ".tmp";
        Directory.CreateDirectory(staging);
        try
        {
            var result = await run(input, staging, token).ConfigureAwait(false);
            var relativeFolder = RelativeChild(staging, result.OutputDirectory);
            if (result.Model != model || result.Stems.Count != expected.Length
                || !expected.ToHashSet(StringComparer.Ordinal).SetEquals(result.Stems.Select(stem => stem.Name)))
                throw new InvalidDataException("O Demucs não retornou o conjunto completo de stems esperado.");

            (int Rate, int Channels, long Frames)? format = null;
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var stems = new List<StemFileInfo>(expected.Length);
            foreach (var stem in result.Stems)
            {
                token.ThrowIfCancellationRequested();
                var relative = RelativeChild(staging, stem.WindowsPath);
                var filename = Path.GetFullPath(stem.WindowsPath);
                if (!files.Add(filename)
                    || !string.Equals(Path.GetDirectoryName(filename), Path.GetFullPath(result.OutputDirectory), StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(Path.GetExtension(filename), ".wav", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("O Demucs retornou um caminho de stem inválido.");

                using var inputFile = File.OpenRead(filename);
                using var wave = new WaveFileReader(inputFile);
                var alignment = wave.WaveFormat.BlockAlign;
                if (alignment <= 0 || wave.Length <= 0 || wave.Length % alignment != 0
                    || wave.Length > inputFile.Length - inputFile.Position || wave.WaveFormat.SampleRate <= 0
                    || wave.WaveFormat.Channels <= 0)
                    throw new InvalidDataException($"O stem '{stem.Name}' está vazio, truncado ou tem formato inválido.");

                var current = (wave.WaveFormat.SampleRate, wave.WaveFormat.Channels, wave.Length / alignment);
                if (format is not null && format.Value != current)
                    throw new InvalidDataException("Os stems do Demucs não têm a mesma taxa, canais e duração.");
                format = current;

                var finalPath = Path.Combine(destination, relative);
                stems.Add(stem with
                {
                    WindowsPath = finalPath,
                    WslPath = OperatingSystem.IsWindows() ? MusicWslConfiguration.ConvertWindowsPathToWsl(finalPath) : finalPath
                });
            }

            token.ThrowIfCancellationRequested();
            Directory.Move(staging, destination);
            published?.Invoke(destination);
            return result with { OutputDirectory = Path.Combine(destination, relativeFolder), Stems = stems };
        }
        finally
        {
            DeleteUnpublishedFolder(staging);
        }
    }

    private static void DeleteUnpublishedFolder(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string RelativeChild(string parent, string path)
    {
        var relative = Path.GetRelativePath(parent, path);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("O Demucs retornou um caminho fora da pasta da execução.");
        return relative;
    }

    private static string[] ExpectedStems(string model) => model switch
    {
        "htdemucs" or "htdemucs_ft" => ["bass", "drums", "other", "vocals"],
        "htdemucs_6s" => ["bass", "drums", "guitar", "other", "piano", "vocals"],
        _ => throw new ArgumentException("Modelo Demucs inválido. Use htdemucs_6s, htdemucs ou htdemucs_ft.", nameof(model))
    };

    private static async Task<bool> AllStemsIntactAsync(CachedStemsPayload cached, CancellationToken token)
    {
        if (cached.Result?.Stems is not { Count: > 0 } || cached.StemHashes is null)
            return false;

        foreach (var stem in cached.Result.Stems)
        {
            if (stem is null || string.IsNullOrWhiteSpace(stem.WindowsPath) || string.IsNullOrWhiteSpace(stem.Name)
                || !File.Exists(stem.WindowsPath) || !cached.StemHashes.TryGetValue(stem.Name, out var expected))
                return false;
            try
            {
                var actual = await StageArtifactStore.HashFileAsync(stem.WindowsPath, token).ConfigureAwait(false);
                if (!string.Equals(actual, expected, StringComparison.Ordinal))
                    return false;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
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

