using System.Globalization;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Services.MusicTutor;

public enum AnalysisRunKind
{
    Full,
    Tuner,
    Chords,
    Transcribe,
    Piano,
    Rhythm,
    Structure,
    Loudness,
    Stems,
    Merged
}

internal sealed record AnalysisRunRecord(
    string RunId,
    DateTimeOffset CreatedAtUtc,
    string SongId,
    string AudioFileName,
    string AudioSha256,
    AnalysisRunKind Kind,
    string ProfileName,
    string ParametersSummary,
    MusicAiParameterProfile Profile,
    MusicAnalysisResult? Analysis = null,
    HarmonicSummary? Harmony = null,
    RhythmAnalysis? Rhythm = null,
    StructureEstimate? Structure = null,
    double? IntegratedLufs = null,
    double? SamplePeakDbfs = null,
    string MetricsSummary = "")
{
    public string DisplayLabel =>
        $"{CreatedAtUtc.ToLocalTime():HH:mm:ss} · {Kind} · {ProfileName}" +
        (string.IsNullOrWhiteSpace(MetricsSummary) ? "" : $" ({MetricsSummary})");

    internal static string DescribeMetrics(
        MusicAnalysisResult? analysis,
        HarmonicSummary? harmony,
        RhythmAnalysis? rhythm,
        StructureEstimate? structure,
        double? lufs)
    {
        var parts = new List<string>();
        if (analysis?.Tuner?.Engines.Count > 0)
            parts.Add($"F0:{analysis.Tuner.Engines.Count}");
        if (harmony is { Chords.Count: > 0 })
            parts.Add($"{harmony.Chords.Count} acordes{(harmony.EstimatedKey is not null ? $" ({harmony.EstimatedKey})" : "")}");
        if (analysis?.Transcription is { Notes.Count: > 0 } tr)
            parts.Add($"{tr.Notes.Count(n => !n.IsRest)} notas ({tr.Engine})");
        if (rhythm is { Beats.Length: > 0 })
            parts.Add($"{rhythm.Beats.Length} batidas");
        if (structure is not null)
            parts.Add($"{structure.GetSections().Count} seções");
        if (lufs is double value)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{value:F1} LUFS"));
        return parts.Count == 0 ? "sem eventos" : string.Join(" · ", parts);
    }
}

internal sealed record CompositeAnalysisResult(
    AnalysisRunRecord MergedRun,
    MusicAnalysisResult Music,
    MusicTutorSessionPayload Session,
    RhythmAnalysis? Rhythm,
    StructureEstimate? Structure,
    double? IntegratedLufs,
    double? SamplePeakDbfs);

internal static class AnalysisFusionEngine
{
    internal static CompositeAnalysisResult Merge(
        string songId,
        string audioFileName,
        string audioSha256,
        double durationSeconds,
        int sampleRate,
        AnalysisRunRecord? tunerRun,
        AnalysisRunRecord? harmonyRun,
        AnalysisRunRecord? transcriptionRun,
        AnalysisRunRecord? rhythmRun,
        AnalysisRunRecord? structureRun,
        AnalysisRunRecord? loudnessRun,
        string? expectedString = null,
        string? instrument = null)
    {
        var warnings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var run in new[] { tunerRun, harmonyRun, transcriptionRun })
            if (run?.Analysis?.Warnings is { Count: > 0 } w)
                foreach (var item in w)
                    warnings.Add(item);

        var maxDuration = new[]
        {
            durationSeconds,
            tunerRun?.Analysis?.DurationSeconds ?? 0,
            harmonyRun?.Analysis?.DurationSeconds ?? 0,
            transcriptionRun?.Analysis?.DurationSeconds ?? 0,
            rhythmRun?.Rhythm?.DurationSeconds ?? 0,
            structureRun?.Structure?.DurationSeconds ?? 0
        }.Max();

        var resolvedSr = transcriptionRun?.Analysis?.SampleRate
            ?? harmonyRun?.Analysis?.SampleRate
            ?? tunerRun?.Analysis?.SampleRate
            ?? (sampleRate > 0 ? sampleRate : 44100);

        var mergedMusic = new MusicAnalysisResult(
            "1.0",
            resolvedSr,
            Math.Max(0.1, maxDuration),
            tunerRun?.Analysis?.Tuner,
            harmonyRun?.Analysis?.Chords,
            warnings.ToArray(),
            transcriptionRun?.Analysis?.Transcription);

        var harmonyProfile = harmonyRun?.Profile.Harmony ?? new HarmonyParameters();
        var cleanInstrument = !string.IsNullOrWhiteSpace(instrument)
            ? instrument
            : mergedMusic.Transcription?.Engine == TranscriptionResult.PianoEngine ? "piano" : "violao";

        var session = MusicSessionSummarizer.BuildPayload(
            mergedMusic,
            cleanInstrument,
            expectedString,
            harmonyProfile.MinChordDurationSeconds,
            harmonyProfile.MinKeyConfidence);

        var rhythm = rhythmRun?.Rhythm;
        var structure = structureRun?.Structure;
        var lufs = loudnessRun?.IntegratedLufs;
        var peak = loudnessRun?.SamplePeakDbfs;

        var profile = transcriptionRun?.Profile ?? harmonyRun?.Profile ?? tunerRun?.Profile ?? MusicAiParameterProfile.Default;
        var sourceNames = new List<string>();
        if (tunerRun is not null) sourceNames.Add($"F0:{tunerRun.Kind}");
        if (harmonyRun is not null) sourceNames.Add($"Harm:{harmonyRun.Kind}");
        if (transcriptionRun is not null) sourceNames.Add($"Notas:{transcriptionRun.Kind}");
        if (rhythmRun is not null) sourceNames.Add($"Ritmo:{rhythmRun.Kind}");
        if (structureRun is not null) sourceNames.Add($"Estrut:{structureRun.Kind}");
        if (loudnessRun is not null) sourceNames.Add($"LUFS:{loudnessRun.Kind}");

        var metrics = AnalysisRunRecord.DescribeMetrics(mergedMusic, session.Harmony, rhythm, structure, lufs);
        var mergedRun = new AnalysisRunRecord(
            Guid.NewGuid().ToString("N")[..12],
            DateTimeOffset.UtcNow,
            songId,
            audioFileName,
            audioSha256,
            AnalysisRunKind.Merged,
            $"Fusão ({string.Join("+", sourceNames)})",
            profile.SummaryText(),
            profile,
            mergedMusic,
            session.Harmony,
            rhythm,
            structure,
            lufs,
            peak,
            metrics);

        return new CompositeAnalysisResult(mergedRun, mergedMusic, session, rhythm, structure, lufs, peak);
    }
}

