using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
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

    internal static async Task<MusicHealthReport> RunHealthCheckAsync(
        MusicWslConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        var start = configuration.BuildHealthStartInfo();
        using var output = new MemoryStream();
        await PetProcessRunner.RunAsync(
            start,
            Stream.Null,
            output,
            MaximumOutputBytes,
            "MusicAudio health no WSL",
            DefaultHealthTimeout,
            cancellationToken).ConfigureAwait(false);

        return DeserializeJson<MusicHealthReport>(output, "MusicAudio health no WSL");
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
            includeErrorDetail: piano).ConfigureAwait(false);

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

