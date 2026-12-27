using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.MusicTutor;

public sealed record SummarizedChordSegment(
    [property: JsonPropertyName("chord")] string Chord,
    [property: JsonPropertyName("grau")] string? RomanNumeral,
    [property: JsonPropertyName("inicio")] double StartSeconds,
    [property: JsonPropertyName("fim")] double EndSeconds);

public sealed record HarmonicSummary(
    [property: JsonPropertyName("tonalidade_estimada")] string? EstimatedKey,
    [property: JsonPropertyName("confianca_tonalidade")] double KeyConfidence,
    [property: JsonPropertyName("motor_principal")] string PrimaryEngine,
    [property: JsonPropertyName("sequencia_acordes")] IReadOnlyList<SummarizedChordSegment> Chords);

public sealed record TuningSummaryEntry(
    [property: JsonPropertyName("motor")] string Engine,
    [property: JsonPropertyName("corda")] string StringName,
    [property: JsonPropertyName("alvo_hz")] double TargetHz,
    [property: JsonPropertyName("detectado_hz")] double DetectedHz,
    [property: JsonPropertyName("cents")] double Cents,
    [property: JsonPropertyName("confianca")] double Confidence,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("acao_mecanica")] string MechanicalAction,
    [property: JsonPropertyName("possivel_erro_oitava")] bool PossibleOctaveError);

public sealed record TranscriptionSummary(
    [property: JsonPropertyName("modelo_base")] string BaseModel,
    [property: JsonPropertyName("total_notas")] int TotalNotes,
    [property: JsonPropertyName("notas_predominantes")] IReadOnlyList<string> PredominantNotes,
    [property: JsonPropertyName("polifonia_media")] double AveragePolyphony);

public sealed record MusicTutorSessionPayload(
    [property: JsonPropertyName("schema_version")] string SchemaVersion,
    [property: JsonPropertyName("instrumento")] string Instrument,
    [property: JsonPropertyName("duracao_s")] double DurationSeconds,
    [property: JsonPropertyName("afinacao")] IReadOnlyList<TuningSummaryEntry> Tuning,
    [property: JsonPropertyName("harmonia")] HarmonicSummary? Harmony,
    [property: JsonPropertyName("avisos")] IReadOnlyList<string> Warnings,
    [property: JsonPropertyName("resumo_transcricao")] TranscriptionSummary? Transcription = null);

public sealed record MusicTutorFeedback(
    [property: JsonPropertyName("resumo")] string Summary,
    [property: JsonPropertyName("dicas_afinacao")] string[] TuningTips,
    [property: JsonPropertyName("analise_harmonica")] string HarmonicAnalysis,
    [property: JsonPropertyName("exercicio_sugerido")] string SuggestedExercise,
    [property: JsonPropertyName("fala_curta_panda")] string ShortPandaSpeech);

/// <summary>
/// Enriquece e compacta a análise bruta do WSL (cálculo de cents, normalização e filtro de flicker de acordes,
/// estimativa determinística de tonalidade e graus romanos) antes do envio ao Ollama local.
/// </summary>
public static class MusicSessionSummarizer
{
    public const double DefaultMinimumChordDurationSeconds = 0.25;

    private static readonly string[] PitchClasses =
        ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    private static readonly (int SemitoneOffset, string Suffix, string Numeral)[] MajorScaleDegrees =
    [
        (0, "", "I"),
        (2, "m", "ii"),
        (4, "m", "iii"),
        (5, "", "IV"),
        (7, "", "V"),
        (9, "m", "vi"),
        (11, "dim", "vii°")
    ];

    public static MusicTutorSessionPayload BuildPayload(
        MusicAnalysisResult analysis,
        string instrument = "violao",
        string? expectedString = null,
        double minChordDurationSeconds = DefaultMinimumChordDurationSeconds,
        double minKeyConfidence = 0.5, bool mergeConsecutiveChords = true)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentException.ThrowIfNullOrWhiteSpace(instrument);

        var tuning = BuildTuningEntries(analysis.Tuner, expectedString);
        var harmony = BuildHarmony(analysis.Chords, minChordDurationSeconds, minKeyConfidence, mergeConsecutiveChords);
        var transcription = BuildTranscriptionSummary(analysis.Transcription);

        return new MusicTutorSessionPayload(
            analysis.SchemaVersion,
            instrument.Trim(),
            Math.Round(analysis.DurationSeconds, 2),
            tuning,
            harmony,
            analysis.Warnings,
            transcription);
    }

    public static string NormalizeChordLabel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "N";

        var trimmed = raw.Trim();
        if (trimmed is "N" or "X")
            return "N";

        var slashIndex = trimmed.IndexOf('/');
        var bassRaw = slashIndex >= 0 ? trimmed[(slashIndex + 1)..].Trim() : null;
        var core = slashIndex >= 0 ? trimmed[..slashIndex] : trimmed;

        var colonIndex = core.IndexOf(':');
        if (colonIndex > 0)
        {
            var root = NormalizeRoot(core[..colonIndex]);
            var quality = core[(colonIndex + 1)..].Trim().ToLowerInvariant();
            var suffix = quality switch
            {
                "maj" => "",
                "min" => "m",
                "min7" => "m7",
                "maj7" => "maj7",
                "7" => "7",
                "sus4" => "sus4",
                "sus2" => "sus2",
                "dim" => "dim",
                "aug" => "aug",
                "hdim7" => "m7b5",
                _ => quality
            };
            var bass = bassRaw is null ? null : ResolveHarteOrNoteBass(root, bassRaw);
            return bass is not null ? $"{root}{suffix}/{bass}" : $"{root}{suffix}";
        }

        var plainBass = bassRaw is null ? null : NormalizeRoot(bassRaw);
        return plainBass is not null ? $"{NormalizeRootPrefix(core)}/{plainBass}" : NormalizeRootPrefix(core);
    }

    private static string? ResolveHarteOrNoteBass(string root, string bassToken)
    {
        if (string.IsNullOrWhiteSpace(bassToken))
            return null;

        // Notação Harte/MIREX: intervalo relativo após '/' (ex.: 3, b3, 5, b7, 7, 9).
        var intervalSemitones = bassToken switch
        {
            "1" => 0,
            "b2" => 1,
            "2" or "9" => 2,
            "b3" => 3,
            "3" => 4,
            "4" or "11" => 5,
            "b5" or "#4" => 6,
            "5" => 7,
            "#5" or "b6" => 8,
            "6" or "13" => 9,
            "b7" => 10,
            "7" => 11,
            _ => -1
        };
        if (intervalSemitones >= 0)
        {
            var rootIdx = Array.IndexOf(PitchClasses, root);
            if (rootIdx >= 0)
                return PitchClasses[(rootIdx + intervalSemitones) % 12];
        }
        return NormalizeRoot(bassToken);
    }

    public static IReadOnlyList<SummarizedChordSegment> FilterAndMergeChords(
        IReadOnlyList<ChordSegment> segments,
        double minDurationSeconds = DefaultMinimumChordDurationSeconds, bool mergeConsecutiveChords = true)
    {
        if (segments.Count == 0)
            return [];

        var merged = new List<SummarizedChordSegment>();
        var canMergePrevious = false;
        foreach (var seg in segments)
        {
            var normalized = NormalizeChordLabel(seg.Chord);
            var duration = seg.EndSeconds - seg.StartSeconds;
            if (normalized == "N")
            {
                canMergePrevious = false;
                continue;
            }
            if (duration < minDurationSeconds)
                continue;

            var start = Math.Round(seg.StartSeconds, 2);
            var end = Math.Round(seg.EndSeconds, 2);
            if (mergeConsecutiveChords && canMergePrevious && merged.Count > 0 && merged[^1].Chord == normalized)
            {
                var prev = merged[^1];
                merged[^1] = prev with { EndSeconds = Math.Max(prev.EndSeconds, end) };
            }
            else
            {
                merged.Add(new SummarizedChordSegment(normalized, null, start, end));
                canMergePrevious = true;
            }
        }

        return merged;
    }

    public static (string? Key, double Confidence, IReadOnlyList<SummarizedChordSegment> Annotated) EstimateMajorKey(
        IReadOnlyList<SummarizedChordSegment> chords, double minConfidence = 0.5)
    {
        if (chords.Count == 0)
            return (null, 0.0, chords);

        var totalDuration = chords.Sum(c => Math.Max(0.1, c.EndSeconds - c.StartSeconds));
        string? bestKey = null;
        double bestScore = -1.0;
        Dictionary<string, string>? bestDegrees = null;

        for (var tonic = 0; tonic < 12; tonic++)
        {
            var degreeMap = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (offset, suffix, numeral) in MajorScaleDegrees)
            {
                var root = PitchClasses[(tonic + offset) % 12];
                degreeMap[$"{root}{suffix}"] = numeral;
            }

            double score = 0.0;
            foreach (var seg in chords)
            {
                var triad = ExtractTriadForKeyMatching(seg.Chord);
                if (degreeMap.ContainsKey(triad))
                    score += Math.Max(0.1, seg.EndSeconds - seg.StartSeconds);
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestKey = $"{PitchClasses[tonic]} major";
                bestDegrees = degreeMap;
            }
        }

        var confidence = totalDuration > 0 ? Math.Round(Math.Clamp(bestScore / totalDuration, 0.0, 1.0), 2) : 0.0;
        if (bestKey is null || bestDegrees is null || confidence < minConfidence)
            return (null, confidence, chords);

        var annotated = chords
            .Select(seg => bestDegrees.TryGetValue(ExtractTriadForKeyMatching(seg.Chord), out var numeral)
                ? seg with { RomanNumeral = numeral }
                : seg)
            .ToArray();

        return (bestKey, confidence, annotated);
    }

    private static List<TuningSummaryEntry> BuildTuningEntries(TunerComparisonResult? tuner, string? expectedString)
    {
        var entries = new List<TuningSummaryEntry>();
        if (tuner is null)
            return entries;

        foreach (var engineName in new[] { "swiftf0", "pesto" })
        {
            if (!tuner.Engines.TryGetValue(engineName, out var result) || result.MedianHz is not > 0)
                continue;

            var eval = GuitarTuningCalculator.Evaluate(result.MedianHz.Value, result.Confidence, expectedString);
            entries.Add(new TuningSummaryEntry(
                engineName,
                eval.StringName,
                eval.TargetHz,
                eval.DetectedHz,
                eval.Cents,
                eval.Confidence,
                eval.Status,
                eval.MechanicalAction,
                eval.PossibleOctaveError));
        }

        return entries;
    }

    private static HarmonicSummary? BuildHarmony(ChordsComparisonResult? chords, double minDurationSeconds, double minKeyConfidence = 0.5, bool mergeConsecutiveChords = true)
    {
        if (chords is null || chords.Engines.Count == 0)
            return null;

        // Prioriza Chordino (mais rápido e estável no benchmark) e cai para BTC se ausente.
        string primaryEngine;
        ChordEngineResult primaryResult;
        if (chords.Engines.TryGetValue("chordino", out var chordino)
            && chordino.Segments.Any(s => NormalizeChordLabel(s.Chord) != "N"))
        {
            primaryEngine = "chordino";
            primaryResult = chordino;
        }
        else if (chords.Engines.TryGetValue("btc", out var btc))
        {
            primaryEngine = "btc";
            primaryResult = btc;
        }
        else
        {
            var first = chords.Engines.First();
            primaryEngine = first.Key;
            primaryResult = first.Value;
        }

        var filtered = FilterAndMergeChords(primaryResult.Segments, minDurationSeconds, mergeConsecutiveChords);
        var (key, confidence, annotated) = EstimateMajorKey(filtered, minKeyConfidence);
        return new HarmonicSummary(key, confidence, primaryEngine, annotated);
    }

    private static TranscriptionSummary? BuildTranscriptionSummary(TranscriptionResult? transcription)
    {
        var notes = transcription?.Notes.Where(note => !note.IsRest).ToList();
        if (notes is null || notes.Count == 0)
            return null;
        var predominant = notes
            .GroupBy(n => n.Note)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Take(6)
            .Select(g => g.Key)
            .ToArray();

        // Sweep-line O(N log N) para calcular polifonia média no início de cada nota (+20ms tolerância).
        var starts = new double[notes.Count];
        var ends = new double[notes.Count];
        for (var i = 0; i < notes.Count; i++)
        {
            starts[i] = notes[i].StartSeconds;
            ends[i] = notes[i].EndSeconds;
        }
        Array.Sort(starts);
        Array.Sort(ends);

        double overlapSum = 0;
        var startPtr = 0;
        var endPtr = 0;
        for (var i = 0; i < starts.Length; i++)
        {
            var queryTime = starts[i];
            var upperBound = queryTime + 0.02;
            while (startPtr < starts.Length && starts[startPtr] <= upperBound)
                startPtr++;
            while (endPtr < ends.Length && ends[endPtr] < queryTime)
                endPtr++;
            overlapSum += Math.Max(1, startPtr - endPtr);
        }

        var avgPolyphony = Math.Round(overlapSum / notes.Count, 2);
        return new TranscriptionSummary(transcription!.Engine, notes.Count, predominant, avgPolyphony);
    }

    private static string ExtractTriadForKeyMatching(string chord)
    {
        var slash = chord.IndexOf('/');
        var baseChord = slash >= 0 ? chord[..slash] : chord;
        var root = ExtractRootToken(baseChord);
        if (root.Length == 0)
            return baseChord;

        var rest = baseChord[root.Length..];
        var normalizedRoot = NormalizeRoot(root);
        if (rest.StartsWith("m7b5", StringComparison.Ordinal) || rest.StartsWith("dim", StringComparison.Ordinal))
            return $"{normalizedRoot}dim";
        if (rest.StartsWith("m", StringComparison.Ordinal) && !rest.StartsWith("maj", StringComparison.Ordinal))
            return $"{normalizedRoot}m";
        return normalizedRoot;
    }

    private static string NormalizeRootPrefix(string chord)
    {
        var root = ExtractRootToken(chord);
        return root.Length == 0 ? chord : NormalizeRoot(root) + chord[root.Length..];
    }

    private static string ExtractRootToken(string text)
    {
        if (text.Length == 0)
            return "";
        if (text.Length >= 2 && (text[1] == '#' || text[1] == 'b'))
            return text[..2];
        return text[..1];
    }

    private static string NormalizeRoot(string root) => root.Trim() switch
    {
        "Db" => "C#",
        "Eb" => "D#",
        "Gb" => "F#",
        "Ab" => "G#",
        "Bb" => "A#",
        var other => other
    };
}

