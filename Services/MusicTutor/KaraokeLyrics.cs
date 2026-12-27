using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace MaestriniDev.Services.MusicTutor;

public sealed record KaraokeSyllable(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("start")] double Start,
    [property: JsonPropertyName("end")] double End,
    [property: JsonPropertyName("character_start")] int CharacterStart,
    [property: JsonPropertyName("character_length")] int CharacterLength,
    [property: JsonPropertyName("confidence")] double? Confidence=null);

public sealed record KaraokeWord(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("start")] double Start,
    [property: JsonPropertyName("end")] double End,
    [property: JsonPropertyName("confidence")] double? Confidence = null,
    [property: JsonPropertyName("join_with_previous"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool JoinWithPrevious = false,
    [property: JsonPropertyName("syllables"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<KaraokeSyllable>? Syllables=null);

public sealed record KaraokeLine(
    [property: JsonPropertyName("start")] double Start,
    [property: JsonPropertyName("end")] double End,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("words")] IReadOnlyList<KaraokeWord> Words);

public sealed record KaraokeLyricsDocument(
    [property: JsonPropertyName("schema_version")] string SchemaVersion,
    [property: JsonPropertyName("language")] string Language,
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("alignment_engine")] string AlignmentEngine,
    [property: JsonPropertyName("duration_seconds")] double DurationSeconds,
    [property: JsonPropertyName("lines")] IReadOnlyList<KaraokeLine> Lines,
    [property: JsonPropertyName("warnings")] IReadOnlyList<string> Warnings,
    [property: JsonPropertyName("latency_ms")] double LatencyMs = 0.0,
    [property: JsonPropertyName("source_sha256"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceSha256 = null);

public readonly record struct KaraokePlaybackState(
    int LineIndex,
    int WordIndex,
    double WordProgress)
{
    public static KaraokePlaybackState Empty { get; } = new(-1, -1, 0.0);
}

public static class KaraokeSynchronizer
{
    public const string SidecarFileName = "lyrics.karaoke.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false
    };

    public static string DefaultSidecarPath(string vocalsWindowsPath)
    {
        var full = Path.GetFullPath(vocalsWindowsPath);
        var directory = Path.GetDirectoryName(full)
            ?? throw new ArgumentException("Caminho inválido para o arquivo de voz.", nameof(vocalsWindowsPath));
        return Path.Combine(directory, $"{Path.GetFileName(full)}.{SidecarFileName}");
    }

    internal static string ResolveSidecar(string audio, string preferred, string legacyName, bool packaged)
    {
        if (File.Exists(preferred)) return preferred;
        var folder = Path.GetDirectoryName(Path.GetFullPath(audio))!;
        var legacy = Path.Combine(folder, legacyName);
        if (!File.Exists(legacy)) return preferred;
        return packaged || Directory.EnumerateFiles(folder, "*.wav").Take(2).Count() == 1 ? legacy : preferred;
    }

    internal const int MaximumLines = 10_000;
    internal const int MaximumWords = 100_000;
    internal const int MaximumSyllablesPerWord = 64;
    internal const int MaximumWarnings = 1_000;

    internal static void Validate(KaraokeLyricsDocument document, bool validateSyllables = true)
    {
        if (document.SchemaVersion is not ("1" or "1.0") || document.Language is null || document.Model is null ||
            document.AlignmentEngine is null || document.Lines is null || document.Warnings is null ||
            !double.IsFinite(document.DurationSeconds) || document.DurationSeconds < 0)
            throw new InvalidDataException("Documento de letra inválido.");
        if (document.Lines.Count > MaximumLines || document.Warnings.Count > MaximumWarnings || document.Warnings.Any(w => w is null))
            throw new InvalidDataException("Documento de letra excede os limites permitidos.");
        if (document.SourceSha256 is not null && (document.SourceSha256.Length != 64 || !document.SourceSha256.All(Uri.IsHexDigit)))
            throw new InvalidDataException("Hash de origem inválido no documento de letra.");

        static bool ValidRange(double start, double end, double minimum, double maximum) =>
            double.IsFinite(start) && double.IsFinite(end) && start >= minimum && end >= start && end <= maximum;
        double previousLine = 0;
        var totalWords = 0;
        foreach (var line in document.Lines)
        {
            if (line is null || line.Text is null || line.Words is null ||
                !ValidRange(line.Start, line.End, previousLine, document.DurationSeconds + 0.002))
                throw new InvalidDataException("Frase fora dos limites da letra sincronizada.");
            totalWords += line.Words.Count;
            if (totalWords > MaximumWords)
                throw new InvalidDataException("Documento de letra excede o limite de palavras.");
            previousLine = line.End;
            var previousWord = line.Start;
            foreach (var word in line.Words)
            {
                if (word is null || string.IsNullOrWhiteSpace(word.Text) ||
                    !ValidRange(word.Start, word.End, previousWord, line.End) ||
                    word.Confidence is double confidence && (!double.IsFinite(confidence) || confidence is < 0 or > 1))
                    throw new InvalidDataException("Palavra inválida na letra sincronizada.");
                if (validateSyllables && word.Syllables is { Count: > 0 })
                {
                    if (word.Syllables.Count > MaximumSyllablesPerWord)
                        throw new InvalidDataException($"Sílaba inválida na palavra '{word.Text}': excesso de sílabas");
                    if (!KaraokeSyllableAlignment.IsStrictlyValid(word, out var reason))
                        throw new InvalidDataException($"Sílaba inválida na palavra '{word.Text}': {reason}");
                }
                previousWord = word.End;
            }
        }
    }

    internal const int MaximumDocumentBytes = 16 * 1024 * 1024;

    public static KaraokePlaybackState FindState(KaraokeLyricsDocument? document, double sourceSeconds)
    {
        if (document is null || document.Lines.Count == 0 || !double.IsFinite(sourceSeconds))
            return KaraokePlaybackState.Empty;

        var lines = document.Lines;
        var lineIndex = FindLineIndex(lines, sourceSeconds);
        if (lineIndex < 0)
            return KaraokePlaybackState.Empty;

        var line = lines[lineIndex];
        var words = line.Words;
        if (words.Count == 0)
            return new KaraokePlaybackState(lineIndex, -1, 0.0);

        var wordIndex = FindWordIndex(words, sourceSeconds);
        if (wordIndex < 0)
            return new KaraokePlaybackState(lineIndex, -1, 0.0);

        var word = words[wordIndex];
        double progress;
        if (sourceSeconds < word.Start)
        {
            progress = 0.0;
        }
        else if (sourceSeconds >= word.End)
        {
            progress = 1.0;
        }
        else
        {
            var span = Math.Max(0.01, word.End - word.Start);
            progress = Math.Clamp((sourceSeconds - word.Start) / span, 0.0, 1.0);
        }

        return new KaraokePlaybackState(lineIndex, wordIndex, progress);
    }

    private static int FindLineIndex(IReadOnlyList<KaraokeLine> lines, double t)
    {
        if (t < lines[0].Start)
            return -1;
        if (t > lines[^1].End)
            return -1;

        var lo = 0;
        var hi = lines.Count - 1;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            var line = lines[mid];
            if (t < line.Start)
                hi = mid - 1;
            else if (t > line.End)
                lo = mid + 1;
            else
                return mid;
        }

        // Em pausas curtas entre duas linhas (< 3s), mantém a linha anterior até 0.5s antes da próxima
        if (hi >= 0 && lo < lines.Count)
        {
            var next = lines[lo];
            if (next.Start - t <= 0.45)
                return lo;
            if (t - lines[hi].End <= 2.5)
                return hi;
        }
        return -1;
    }

    private static int FindWordIndex(IReadOnlyList<KaraokeWord> words, double t)
    {
        if (t < words[0].Start)
            return -1;
        if (t >= words[^1].End)
            return words.Count - 1;

        var lo = 0;
        var hi = words.Count - 1;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            var word = words[mid];
            if (t < word.Start)
                hi = mid - 1;
            else if (t > word.End)
                lo = mid + 1;
            else
                return mid;
        }

        // Entre palavras dentro da mesma linha: retorna a palavra anterior (já cantada)
        return Math.Clamp(hi, 0, words.Count - 1);
    }

    public static async Task SaveAsync(string path, KaraokeLyricsDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        Validate(document);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $".panda-lyrics-{Guid.NewGuid():N}.tmp");
        try
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(document, JsonOptions);
            await File.WriteAllBytesAsync(temp, json, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, fullPath, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static async Task<KaraokeLyricsDocument?> TryLoadAsync(string path, CancellationToken cancellationToken = default, string? expectedAudioPath = null)
    {
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
            return null;

        try
        {
            if (new FileInfo(fullPath).Length > MaximumDocumentBytes) return null;
            var bytes = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
            var doc = JsonSerializer.Deserialize<KaraokeLyricsDocument>(bytes, JsonOptions);
            if (doc is not null) Validate(doc);
            if (doc is not null && expectedAudioPath is not null && doc.SourceSha256 is not null)
            {
                if (!File.Exists(expectedAudioPath)) return null;
                var actualHash = await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(expectedAudioPath, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(doc.SourceSha256, actualHash, StringComparison.OrdinalIgnoreCase))
                    return null;
            }
            return doc;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static async Task<KaraokeLyricsDocument?> TryLoadForSourceAsync(string vocalsWindowsPath, bool packaged, CancellationToken cancellationToken = default)
    {
        var preferred = DefaultSidecarPath(vocalsWindowsPath);
        var resolved = ResolveSidecar(vocalsWindowsPath, preferred, SidecarFileName, packaged);
        if (!File.Exists(resolved)) return null;
        var doc = await TryLoadAsync(resolved, cancellationToken, expectedAudioPath: vocalsWindowsPath).ConfigureAwait(false);
        if (doc is not null && !packaged && !string.Equals(resolved, preferred, StringComparison.OrdinalIgnoreCase) && !File.Exists(preferred))
        {
            try
            {
                if (File.Exists(vocalsWindowsPath))
                {
                    var hash = doc.SourceSha256 ?? await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(vocalsWindowsPath, cancellationToken).ConfigureAwait(false);
                    var migrated = doc with { SourceSha256 = hash };
                    await SaveAsync(preferred, migrated, cancellationToken).ConfigureAwait(false);
                    doc = migrated;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return doc;
    }

    public static string BuildEditableText(KaraokeLyricsDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return string.Join(Environment.NewLine, document.Lines.Select(line => line.Text));
    }

    public static string ExportEnhancedLrc(KaraokeLyricsDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(document.Language))
            sb.AppendLine($"[la:{document.Language}]");
        sb.AppendLine($"[re:Panda Karaoke ({document.AlignmentEngine})]");

        foreach (var line in document.Lines)
        {
            sb.Append('[').Append(FormatLrcTime(line.Start)).Append(']');
            foreach (var word in line.Words)
            {
                sb.Append(" <").Append(FormatLrcTime(word.Start)).Append("> ").Append(word.Text);
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string FormatLrcTime(double seconds)
    {
        var clamped = Math.Max(0.0, seconds);
        var totalCentiseconds = (int)Math.Round(clamped * 100.0, MidpointRounding.AwayFromZero);
        var minutes = totalCentiseconds / 6000;
        var secs = (totalCentiseconds % 6000) / 100;
        var cs = totalCentiseconds % 100;
        return string.Create(CultureInfo.InvariantCulture, $"{minutes:00}:{secs:00}.{cs:00}");
    }
}

