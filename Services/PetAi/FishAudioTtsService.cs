using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MaestriniDev.Services.PetAi;

public static class FishAudioTtsService
{
    public const string Endpoint = "https://api.fish.audio/v1/tts";
    public const string ApiKeyEnvironmentVariable = "MAESTRINI_FISH_AUDIO_API_KEY";
    public const string DefaultModel = "s3-pro-free";
    public const string DefaultReferenceId = "d2c7aa12dde0499eb62cef1d43eb227c";
    public const string DefaultFormat = "mp3";

    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromMinutes(2)
    };

    public static string DefaultSaveDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev",
        "PetAi",
        "FishAudio");

    public static string ResolveSaveDirectory(FishAudioConfig? config) =>
        string.IsNullOrWhiteSpace(config?.SaveDirectory)
            ? DefaultSaveDirectory
            : config.SaveDirectory.Trim();

    public static string ResolveApiKey(FishAudioConfig? config)
    {
        if (!string.IsNullOrWhiteSpace(config?.ApiKey))
            return config.ApiKey.Trim();

        var env = Environment.GetEnvironmentVariable(ApiKeyEnvironmentVariable);
        return string.IsNullOrWhiteSpace(env) ? string.Empty : env.Trim();
    }

    public static async Task<string> SynthesizeToFileAsync(
        string text,
        FishAudioConfig? config,
        string? fileNameWithoutExtension = null,
        CancellationToken cancellationToken = default) =>
        (await SynthesizeOutputAsync(text, config, fileNameWithoutExtension, cancellationToken).ConfigureAwait(false)).Path;

    internal static Task<(string Path, string Prompt)> SynthesizeOutputAsync(
        string text, FishAudioConfig? config, string? fileNameWithoutExtension, CancellationToken token, HttpClient? client = null) =>
        new InferenceRun("fish-audio", "speechSynthesis", string.IsNullOrWhiteSpace(config?.Model) ? DefaultModel : config.Model.Trim())
            .ExecuteAsync(_ => SynthesizeCoreAsync(client ?? SharedHttpClient, text, config, fileNameWithoutExtension, token),
                token, local: false);

    internal static async Task<string> SynthesizeToFileAsync(
        HttpClient httpClient, string text, FishAudioConfig? config, string? fileNameWithoutExtension = null,
        CancellationToken cancellationToken = default) =>
        (await SynthesizeCoreAsync(httpClient, text, config, fileNameWithoutExtension, cancellationToken).ConfigureAwait(false)).Path;

    private static async Task<(string Path, string Prompt)> SynthesizeCoreAsync(
        HttpClient httpClient,
        string text,
        FishAudioConfig? config,
        string? fileNameWithoutExtension = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        PetSpeechText.Validate(text);

        var formattedText = config is { EnablePromptFormatting: false }
            ? FishAudioPromptFormatter.NormalizeFishTagsAndEmojis(text)
            : FishAudioPromptFormatter.Format(text, config);
        PetSpeechText.Validate(formattedText);

        var apiKey = ResolveApiKey(config);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(
                "Chave da Fish Audio API não configurada. Informe a API Key em 'Configurar IAs'.");
        }

        var model = string.IsNullOrWhiteSpace(config?.Model) ? DefaultModel : config.Model.Trim();
        var referenceId = string.IsNullOrWhiteSpace(config?.ReferenceId) ? DefaultReferenceId : config.ReferenceId.Trim();
        var format = NormalizeFormat(config?.Format);
        var saveDirectory = ResolveSaveDirectory(config);
        var normalizeLoudness = config?.NormalizeLoudness ?? false;
        Directory.CreateDirectory(saveDirectory);

        var payload = new
        {
            text = formattedText,
            reference_id = referenceId,
            format,
            prosody = new
            {
                normalize_loudness = normalizeLoudness
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.TryAddWithoutValidation("model", model);
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        var run = InferenceRun.Current;
        if (run is not null) run.Stage = "inference";
        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (run is not null) run.HttpStatus = (int)response.StatusCode;

        if (!response.IsSuccessStatusCode)
        {
            var summary = await ReadLimitedErrorAsync(response.Content, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(
                $"Fish Audio API retornou {(int)response.StatusCode} ({response.ReasonPhrase}). {summary}".Trim());
        }

        if (run is not null) run.Stage = "receivingAudio";
        if (response.Content.Headers.ContentLength > PetSpeechArtifact.MaximumWaveBytes)
            throw new InvalidDataException("O áudio da Fish Audio API excede 64 MiB.");
        using var received = PetSpeechArtifact.CreateBuffer(response.Content.Headers.ContentLength);
        using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (received.Length + read > PetSpeechArtifact.MaximumWaveBytes)
                throw new InvalidDataException("O áudio da Fish Audio API excede 64 MiB.");
            await received.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            run?.ObserveAudioDownload(received.Length);
        }
        InferenceRun.Event($"Fish Audio API · áudio recebido · {received.Length} bytes");
        if (received.Length == 0)
            throw new InvalidOperationException("A Fish Audio API retornou um arquivo de áudio vazio.");

        var outputPath = Path.Combine(saveDirectory, BuildOutputFileName(fileNameWithoutExtension, format));
        if (run is not null) run.Stage = "publishing";
        received.Position = 0;
        await PetSpeechExport.WriteWaveAsync(outputPath, received, cancellationToken).ConfigureAwait(false);
        return (outputPath, formattedText);
    }

    internal static string BuildOutputFileName(string? fileNameWithoutExtension, string format)
    {
        var normalizedFormat = NormalizeFormat(format);
        if (string.IsNullOrWhiteSpace(fileNameWithoutExtension))
            return $"tts_{DateTime.Now:yyyyMMdd_HHmmss_fff}.{normalizedFormat}";

        var baseName = fileNameWithoutExtension.Trim();
        if (baseName.EndsWith($".{normalizedFormat}", StringComparison.OrdinalIgnoreCase))
            baseName = baseName[..^(normalizedFormat.Length + 1)];

        foreach (var ch in Path.GetInvalidFileNameChars())
            baseName = baseName.Replace(ch, '_');

        if (string.IsNullOrWhiteSpace(baseName))
            baseName = $"tts_{DateTime.Now:yyyyMMdd_HHmmss_fff}";

        return $"{baseName}.{normalizedFormat}";
    }

    private static async Task<string> ReadLimitedErrorAsync(HttpContent content, CancellationToken cancellationToken)
    {
        try
        {
            const int maxBytes = 64 * 1024;
            using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            int read;
            while (buffer.Length < maxBytes &&
                   (read = await stream.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, maxBytes - buffer.Length)), cancellationToken).ConfigureAwait(false)) > 0)
                buffer.Write(chunk, 0, read);
            var text = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length).Trim();
            return text.Length > 400 ? text[..400] + "…" : text;
        }
        catch (Exception error) when (error is IOException or HttpRequestException)
        {
            return string.Empty;
        }
    }

    private static string NormalizeFormat(string? format) =>
        string.IsNullOrWhiteSpace(format)
            ? DefaultFormat
            : format.Trim().TrimStart('.').ToLowerInvariant();
}

