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

public sealed record AudioUrlDownloadHealth(
    [property: JsonPropertyName("schema_version")] string SchemaVersion,
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("versions")] IReadOnlyDictionary<string, string> Versions,
    [property: JsonPropertyName("warnings")] IReadOnlyList<string> Warnings);

public sealed record AudioUrlDownloadResult(
    string SchemaVersion,
    string Title,
    string WslPath,
    string WindowsPath,
    double DurationSeconds,
    string SourceUrl,
    double LatencyMs);

/// <summary>
/// Baixa o áudio de uma URL (via yt-dlp + ffmpeg no WSL) e converte para WAV para enviar aos stems.
/// </summary>
public static class WslAudioDownloadService
{
    private const int MaximumOutputBytes = 1024 * 1024;
    private static readonly TimeSpan HealthTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false
    };

    private sealed record RawDownloadResult(
        [property: JsonPropertyName("schema_version")] string SchemaVersion,
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("wsl_path")] string WslPath,
        [property: JsonPropertyName("duration_seconds")] double DurationSeconds,
        [property: JsonPropertyName("source_url")] string SourceUrl,
        [property: JsonPropertyName("latency_ms")] double LatencyMs);

    public static string ValidateUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            throw new ArgumentException("Informe uma URL válida para baixar o áudio.", nameof(url));

        var trimmed = url.Trim();
        if (trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            throw new ArgumentException("A URL não pode conter espaços ou quebras de linha.", nameof(url));

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new ArgumentException("A URL deve começar com http:// ou https://.", nameof(url));
        }

        return trimmed;
    }

    public static Task<AudioUrlDownloadHealth> RunHealthCheckAsync(CancellationToken cancellationToken = default) =>
        RunHealthCheckAsync(new MusicWslConfiguration(), cancellationToken);

    internal static async Task<AudioUrlDownloadHealth> RunHealthCheckAsync(
        MusicWslConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        var start = configuration.BuildDownloadUrlHealthStartInfo();
        using var output = new MemoryStream();
        await PetProcessRunner.RunAsync(
            start,
            Stream.Null,
            output,
            MaximumOutputBytes,
            "yt-dlp health no WSL",
            HealthTimeout,
            cancellationToken).ConfigureAwait(false);

        return DeserializeJson<AudioUrlDownloadHealth>(output, "yt-dlp health no WSL");
    }

    public static Task<AudioUrlDownloadResult> DownloadAsWavAsync(
        string url,
        string outputWindowsDir,
        CancellationToken cancellationToken = default) =>
        DownloadAsWavAsync(url, outputWindowsDir, new MusicWslConfiguration(), cancellationToken);

    internal static async Task<AudioUrlDownloadResult> DownloadAsWavAsync(
        string url,
        string outputWindowsDir,
        MusicWslConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        var validatedUrl = ValidateUrl(url);
        var fullOutputDir = Path.GetFullPath(outputWindowsDir);
        Directory.CreateDirectory(fullOutputDir);

        var start = configuration.BuildDownloadUrlStartInfo(validatedUrl, fullOutputDir);
        using var output = new MemoryStream();
        await PetProcessRunner.RunAsync(
            start,
            Stream.Null,
            output,
            MaximumOutputBytes,
            "Download de áudio (yt-dlp) no WSL",
            DownloadTimeout,
            cancellationToken).ConfigureAwait(false);

        var raw = DeserializeJson<RawDownloadResult>(output, "Download de áudio (yt-dlp) no WSL");
        var windowsPath = MusicWslConfiguration.ConvertWslPathToWindows(raw.WslPath);
        if (!File.Exists(windowsPath))
            throw new FileNotFoundException("O arquivo WAV baixado não foi encontrado após o download.", windowsPath);

        return new AudioUrlDownloadResult(
            raw.SchemaVersion,
            raw.Title,
            raw.WslPath,
            windowsPath,
            raw.DurationSeconds,
            raw.SourceUrl,
            raw.LatencyMs);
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

