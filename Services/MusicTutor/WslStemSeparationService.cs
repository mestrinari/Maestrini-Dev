using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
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
        SeparateAsync(windowsInputPath, windowsOutputDir, model, new MusicWslConfiguration(), cancellationToken);

    internal static async Task<StemSeparationResult> SeparateAsync(
        string windowsInputPath,
        string windowsOutputDir,
        string model,
        MusicWslConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(windowsInputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(windowsOutputDir);
        if (model is not ("htdemucs_6s" or "htdemucs"))
            throw new ArgumentException("Modelo Demucs inválido. Use htdemucs_6s ou htdemucs.", nameof(model));
        if (!File.Exists(windowsInputPath))
            throw new FileNotFoundException("Arquivo de áudio de entrada não encontrado.", windowsInputPath);

        Directory.CreateDirectory(windowsOutputDir);
        var start = configuration.BuildStemsSeparateStartInfo(windowsInputPath, windowsOutputDir, model);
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

