using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor;

public sealed record LyricsHealthReport(
    [property: JsonPropertyName("schema_version")] string SchemaVersion,
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("versions")] IReadOnlyDictionary<string, string> Versions,
    [property: JsonPropertyName("cached_models")] IReadOnlyList<string> CachedModels,
    [property: JsonPropertyName("warnings")] IReadOnlyList<string> Warnings);

/// <summary>
/// Executa reconhecimento e alinhamento fino (palavra por palavra) de letras em canal de voz
/// usando faster-whisper + wav2vec2 CTC no WSL Ubuntu.
/// </summary>
public static class WslLyricsService
{
    private const int MaximumOutputBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan HealthTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan LyricsTimeout = TimeSpan.FromMinutes(20);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false
    };

    public static Task<LyricsHealthReport> RunHealthCheckAsync(CancellationToken cancellationToken = default) =>
        RunHealthCheckAsync(new MusicWslConfiguration(), cancellationToken);

    internal static async Task<LyricsHealthReport> RunHealthCheckAsync(
        MusicWslConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        var start = configuration.BuildLyricsHealthStartInfo();
        using var output = new MemoryStream();
        await PetProcessRunner.RunAsync(
            start,
            Stream.Null,
            output,
            MaximumOutputBytes,
            "Karaokê (lyrics) health no WSL",
            HealthTimeout,
            cancellationToken).ConfigureAwait(false);

        return DeserializeJson<LyricsHealthReport>(output, "Karaokê (lyrics) health no WSL");
    }

    public static Task<KaraokeLyricsDocument> TranscribeAndAlignAsync(
        string vocalsWindowsPath,
        string model = "large-v3",
        string language = "auto",
        bool useCtcAlignment = true,
        bool allowDownload = true,
        CancellationToken cancellationToken = default) =>
        TranscribeAndAlignAsync(
            vocalsWindowsPath,
            model,
            language,
            useCtcAlignment,
            allowDownload,
            new MusicWslConfiguration(),
            cancellationToken);

    internal static async Task<KaraokeLyricsDocument> TranscribeAndAlignAsync(
        string vocalsWindowsPath,
        string model,
        string language,
        bool useCtcAlignment,
        bool allowDownload,
        MusicWslConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        var fullVocals = Path.GetFullPath(vocalsWindowsPath);
        if (!File.Exists(fullVocals))
            throw new FileNotFoundException("Arquivo de voz (vocals) não encontrado.", fullVocals);

        var hashBefore = await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(fullVocals, cancellationToken).ConfigureAwait(false);
        var start = configuration.BuildLyricsTranscribeStartInfo(fullVocals, model, language, useCtcAlignment, allowDownload);
        using var output = new MemoryStream();
        await PetProcessRunner.RunInferenceAsync(
            start,
            Stream.Null,
            output,
            MaximumOutputBytes,
            "Reconhecimento de letra (Karaokê) no WSL",
            LyricsTimeout,
            cancellationToken).ConfigureAwait(false);

        var hashAfter = await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(fullVocals, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(hashBefore, hashAfter, StringComparison.Ordinal))
            throw new IOException("O áudio de voz foi alterado durante a análise de letra. Execute novamente.");

        var doc = DeserializeJson<KaraokeLyricsDocument>(output, "Reconhecimento de letra (Karaokê) no WSL");
        var sidecar = KaraokeSynchronizer.DefaultSidecarPath(fullVocals);
        doc = KaraokeSyllableAlignment.SanitizeDocumentSyllables(doc) with { SourceSha256 = hashBefore };
        KaraokeSynchronizer.Validate(doc);
        if (doc.Lines.Count > 0)
            await KaraokeSynchronizer.SaveAsync(sidecar, doc, cancellationToken).ConfigureAwait(false);
        return doc;
    }

    public static Task<KaraokeLyricsDocument> AlignCustomLyricsAsync(
        string vocalsWindowsPath,
        string lyricsText,
        string language = "pt",
        bool allowDownload = true,
        CancellationToken cancellationToken = default) =>
        AlignCustomLyricsAsync(
            vocalsWindowsPath,
            lyricsText,
            language,
            allowDownload,
            new MusicWslConfiguration(),
            cancellationToken);

    internal static async Task<KaraokeLyricsDocument> AlignCustomLyricsAsync(
        string vocalsWindowsPath,
        string lyricsText,
        string language,
        bool allowDownload,
        MusicWslConfiguration configuration,
        CancellationToken cancellationToken = default, bool persistSidecar = true)
    {
        var fullVocals = Path.GetFullPath(vocalsWindowsPath);
        if (!File.Exists(fullVocals))
            throw new FileNotFoundException("Arquivo de voz (vocals) não encontrado.", fullVocals);
        if (string.IsNullOrWhiteSpace(lyricsText))
            throw new ArgumentException("Informe a letra para alinhar.", nameof(lyricsText));

        var folder = Path.GetDirectoryName(fullVocals)!;
        var tempLyrics = Path.Combine(folder, $".panda-lyrics-input-{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllTextAsync(tempLyrics, lyricsText, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken)
                .ConfigureAwait(false);

            var hashBefore = await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(fullVocals, cancellationToken).ConfigureAwait(false);
            var start = configuration.BuildLyricsAlignStartInfo(fullVocals, tempLyrics, language, allowDownload);
            using var output = new MemoryStream();
            await PetProcessRunner.RunInferenceAsync(
                start,
                Stream.Null,
                output,
                MaximumOutputBytes,
                "Alinhamento fino de letra (Karaokê) no WSL",
                LyricsTimeout,
                cancellationToken).ConfigureAwait(false);

            var hashAfter = await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(fullVocals, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(hashBefore, hashAfter, StringComparison.Ordinal))
                throw new IOException("O áudio de voz foi alterado durante a análise de letra. Execute novamente.");

            var doc = DeserializeJson<KaraokeLyricsDocument>(output, "Alinhamento fino de letra (Karaokê) no WSL");
            var sidecar = KaraokeSynchronizer.DefaultSidecarPath(fullVocals);
            doc = KaraokeSyllableAlignment.SanitizeDocumentSyllables(doc) with { SourceSha256 = hashBefore };
            KaraokeSynchronizer.Validate(doc);
            if (persistSidecar && doc.Lines.Count > 0)
                await KaraokeSynchronizer.SaveAsync(sidecar, doc, cancellationToken).ConfigureAwait(false);
            return doc;
        }
        finally
        {
            try
            {
                if (File.Exists(tempLyrics)) File.Delete(tempLyrics);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static async Task<KaraokeLyricsDocument> AlignSyllablesAsync(string audio,KaraokeLyricsDocument document,string language="auto",CancellationToken cancellationToken=default)
    {
        var fullAudio=Path.GetFullPath(audio);
        if(!File.Exists(fullAudio))throw new FileNotFoundException("Arquivo de voz (vocals) não encontrado.",fullAudio);
        var hashBefore=await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(fullAudio,cancellationToken).ConfigureAwait(false);
        if(document.SourceSha256 is not null&&!string.Equals(document.SourceSha256,hashBefore,StringComparison.OrdinalIgnoreCase))
            throw new IOException("O áudio de voz não corresponde à letra sincronizada. Realinhe a letra antes de extrair sílabas.");
        var input=Path.Combine(Path.GetTempPath(),"panda-syllables-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            await File.WriteAllTextAsync(input,JsonSerializer.Serialize(document),cancellationToken).ConfigureAwait(false);
            var start=new MusicWslConfiguration().BuildSyllablesStartInfo(fullAudio,input,language);using var output=new MemoryStream();
            await PetProcessRunner.RunInferenceAsync(start,Stream.Null,output,MaximumOutputBytes,"Alinhamento de sílabas por CTC",LyricsTimeout,cancellationToken).ConfigureAwait(false);
            var hashAfter=await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(fullAudio,cancellationToken).ConfigureAwait(false);
            if(!string.Equals(hashBefore,hashAfter,StringComparison.Ordinal))
                throw new IOException("O áudio de voz foi alterado durante o alinhamento de sílabas. Execute novamente.");
            var result=DeserializeJson<KaraokeLyricsDocument>(output,"Alinhamento silábico");
            KaraokeSynchronizer.Validate(result,validateSyllables:false);
            var prepared=KaraokeSyllableAlignment.PrepareAugmentation(document,result with{SourceSha256=document.SourceSha256??hashBefore});
            KaraokeSynchronizer.Validate(prepared);
            return prepared;
        }
        finally{try{File.Delete(input);}catch(IOException){}catch(UnauthorizedAccessException){}}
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

