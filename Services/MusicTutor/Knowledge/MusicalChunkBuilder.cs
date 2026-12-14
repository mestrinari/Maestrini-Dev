using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Services.MusicTutor.Knowledge;

internal static class MusicalChunkBuilder
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    internal static IReadOnlyList<MusicKnowledgeChunk> BuildChunks(
        KnowledgeSongEntry song,
        IReadOnlyList<AnalysisRunRecord> runs)
    {
        var active = PickActiveComposite(runs);
        var chunks = new List<MusicKnowledgeChunk>();

        var harmony = active.Harmony;
        var rhythm = active.Rhythm;
        var structure = active.Structure;
        var transcription = active.Analysis?.Transcription;
        var tuner = active.Analysis?.Tuner;

        // 1. SongProfile
        chunks.Add(BuildSongProfileChunk(song, runs, active));

        // 2. SectionSummary (MSAF sections or full track)
        var timeline = BuildTimeline(transcription, rhythm, song.DurationSeconds);
        var measureWindows = BuildMeasureBoundaries(timeline, song.DurationSeconds);
        var sections = structure?.GetSections();
        if (sections is { Count: > 0 })
        {
            for (var idx = 0; idx < sections.Count; idx++)
            {
                var section = sections[idx];
                var label = $"Seção {idx + 1}{(section.Group is not null ? $" ({section.Group})" : "")}";
                chunks.Add(BuildSectionChunk(song, active.RunId, label, section.StartSeconds, section.EndSeconds,
                    harmony, rhythm, transcription, measureWindows));
            }
        }
        else if (harmony is { Chords.Count: > 0 } || rhythm is { Tempo.Length: > 0 })
        {
            chunks.Add(BuildSectionChunk(song, active.RunId, "Seção Única", 0, Math.Max(0.1, song.DurationSeconds),
                harmony, rhythm, transcription, measureWindows));
        }

        // 3. MeasureWindow (4 compassos, overlap de 1 compasso -> passo 3)
        if (measureWindows.Count > 0 && (transcription is { Notes.Count: > 0 } || harmony is { Chords.Count: > 0 }))
        {
            const int windowSize = 4;
            const int step = 3;
            for (var i = 0; i < measureWindows.Count; i += step)
            {
                var endIdx = Math.Min(measureWindows.Count - 1, i + windowSize - 1);
                var mStart = measureWindows[i].Number;
                var mEnd = measureWindows[endIdx].Number;
                var tStart = measureWindows[i].StartSeconds;
                var tEnd = measureWindows[endIdx].EndSeconds;

                var chunk = BuildMeasureWindowChunk(song, active.RunId, mStart, mEnd, tStart, tEnd,
                    harmony, transcription, tuner, rhythm);
                if (chunk is not null)
                    chunks.Add(chunk);

                if (endIdx == measureWindows.Count - 1)
                    break;
            }
        }

        // 4. ExperimentDiff (comparação entre runs na mesma música)
        var nonMergedRuns = runs.Where(r => r.Kind != AnalysisRunKind.Merged).OrderBy(r => r.CreatedAtUtc).ToArray();
        for (var i = 1; i < nonMergedRuns.Length; i++)
        {
            var prev = nonMergedRuns[i - 1];
            var curr = nonMergedRuns[i];
            if (prev.Kind != curr.Kind
                && !(IsMusicKind(prev.Kind) && IsMusicKind(curr.Kind)))
                continue;

            chunks.Add(BuildExperimentDiffChunk(song, prev, curr));
        }

        // 5. UserAnnotation
        foreach (var note in song.UserNotes)
        {
            var start = note.StartSeconds ?? 0;
            var end = note.EndSeconds ?? Math.Max(start, song.DurationSeconds);
            var (mStart, mEnd) = FindMeasureRange(measureWindows, start, end);
            var header = $"[Música: {song.Title} | Anotação do Músico | {note.CreatedAtUtc.ToLocalTime():dd/MM HH:mm}]";
            var text = $"{header}\n{note.Text.Trim()}";
            chunks.Add(CreateChunk(song.SongId, song.Title, MusicChunkKind.UserAnnotation, null,
                "Anotação", mStart, mEnd, start, end, header, text, ["anotacao", "nota", "estudo"],
                sourceKey: note.NoteId));
        }

        return chunks;
    }

    private static bool IsMusicKind(AnalysisRunKind kind) =>
        kind is AnalysisRunKind.Full or AnalysisRunKind.Tuner or AnalysisRunKind.Chords
            or AnalysisRunKind.Transcribe or AnalysisRunKind.Piano;

    private sealed record CompositePick(
        string? RunId,
        MusicAnalysisResult? Analysis,
        HarmonicSummary? Harmony,
        RhythmAnalysis? Rhythm,
        StructureEstimate? Structure,
        double? IntegratedLufs,
        double? SamplePeakDbfs);

    private static CompositePick PickActiveComposite(IReadOnlyList<AnalysisRunRecord> runs)
    {
        var latestMusic = runs.LastOrDefault(r => r.Analysis is not null);
        var latestTuner = runs.LastOrDefault(r => r.Analysis?.Tuner?.Engines.Count > 0);
        var latestTranscription = runs.LastOrDefault(r => r.Analysis?.Transcription is not null);
        var latestHarmony = runs.LastOrDefault(r => r.Harmony is not null);
        var latestRhythm = runs.LastOrDefault(r => r.Rhythm is not null);
        var latestStructure = runs.LastOrDefault(r => r.Structure is not null);
        var latestLoudness = runs.LastOrDefault(r => r.Kind == AnalysisRunKind.Loudness
            || r.IntegratedLufs is not null || r.SamplePeakDbfs is not null);

        return new CompositePick(
            runs.LastOrDefault()?.RunId,
            latestMusic?.Analysis is { } analysis ? analysis with
            {
                Tuner = latestTuner?.Analysis?.Tuner,
                Transcription = latestTranscription?.Analysis?.Transcription
            } : null,
            latestHarmony?.Harmony,
            latestRhythm?.Rhythm,
            latestStructure?.Structure,
            latestLoudness?.IntegratedLufs,
            latestLoudness?.SamplePeakDbfs);
    }

    private static MusicKnowledgeChunk BuildSongProfileChunk(
        KnowledgeSongEntry song,
        IReadOnlyList<AnalysisRunRecord> runs,
        CompositePick active)
    {
        var header = $"[Música: {song.Title} | Ficha Técnica Consolidada]";
        var sb = new StringBuilder();
        sb.AppendLine(header);
        sb.AppendLine(string.Create(Invariant, $"Arquivo principal: {song.PrimaryFileName} · Duração: {song.DurationSeconds:F2} s · Stems/áudios vinculados: {song.LinkedAudioHashes.Length}"));
        if (!string.IsNullOrWhiteSpace(song.EstimatedKey))
            sb.AppendLine($"Tonalidade estimada: {song.EstimatedKey}");
        if (!string.IsNullOrWhiteSpace(song.PrimaryMeter) || song.AverageBpm is not null)
            sb.AppendLine(string.Create(Invariant, $"Compasso: {song.PrimaryMeter ?? "indeterminado"} · Andamento médio: {song.AverageBpm?.ToString("F1", Invariant) ?? "—"} BPM"));
        if (active.IntegratedLufs is not null || active.SamplePeakDbfs is not null)
            sb.AppendLine(string.Create(Invariant,
                $"Loudness: {active.IntegratedLufs?.ToString("F1", Invariant) ?? "—"} LUFS · Pico digital: {active.SamplePeakDbfs?.ToString("F1", Invariant) ?? "—"} dBFS"));

        if (active.Harmony is { Chords.Count: > 0 } harm)
        {
            var topChords = string.Join(" -> ", harm.Chords.Take(16).Select(c =>
                c.RomanNumeral is null ? c.Chord : $"{c.Chord}({c.RomanNumeral})"));
            sb.AppendLine($"Harmonia ({harm.PrimaryEngine}): {topChords}{(harm.Chords.Count > 16 ? " ..." : "")}");
        }

        if (active.Analysis?.Transcription is { Notes.Count: > 0 } tr)
        {
            var pitched = tr.Notes.Where(n => !n.IsRest).ToArray();
            var pedals = tr.Pedals?.Count ?? 0;
            if (pitched.Length > 0)
            {
                var minNote = pitched.MinBy(n => n.Midi)!.Note;
                var maxNote = pitched.MaxBy(n => n.Midi)!.Note;
                sb.AppendLine($"Transcrição ({tr.Engine}): {pitched.Length} notas ({minNote}..{maxNote}), {pedals} eventos de pedal CC64.");
            }
        }

        sb.AppendLine($"Total de execuções de IA registradas: {runs.Count}.");
        var keywords = new List<string> { song.Title, "perfil", "ficha" };
        if (song.EstimatedKey is not null) keywords.Add(song.EstimatedKey);
        if (song.PrimaryMeter is not null) keywords.Add(song.PrimaryMeter);
        return CreateChunk(song.SongId, song.Title, MusicChunkKind.SongProfile, active.RunId,
            "Geral", null, null, 0, Math.Max(0.1, song.DurationSeconds), header, sb.ToString().TrimEnd(), [.. keywords]);
    }

    private static MusicKnowledgeChunk BuildSectionChunk(
        KnowledgeSongEntry song,
        string? runId,
        string sectionLabel,
        double start,
        double end,
        HarmonicSummary? harmony,
        RhythmAnalysis? rhythm,
        TranscriptionResult? transcription,
        List<MeasureSpan> measureWindows)
    {
        var (mStart, mEnd) = FindMeasureRange(measureWindows, start, end);
        var measureTag = mStart is int a && mEnd is int b ? $"Compassos {a}–{b}" : "Compassos N/D";
        var header = string.Create(Invariant, $"[Música: {song.Title} | {sectionLabel} | {measureTag} | {start:F2}s–{end:F2}s]");
        var sb = new StringBuilder();
        sb.AppendLine(header);

        if (harmony is { Chords.Count: > 0 })
        {
            var segs = harmony.Chords.Where(c => c.EndSeconds > start && c.StartSeconds < end).ToArray();
            if (segs.Length > 0)
            {
                var prog = string.Join(" | ", segs.Select(c =>
                    c.RomanNumeral is null ? c.Chord : $"{c.Chord}({c.RomanNumeral})"));
                sb.AppendLine($"Acordes na seção: {prog}");
            }
        }

        if (rhythm is { Tempo.Length: > 0 })
        {
            var tempos = rhythm.Tempo.Where(t => t.End > start && t.Start < end).ToArray();
            if (tempos.Length > 0)
            {
                var minBpm = tempos.Min(t => Math.Min(t.StartBpm, t.EndBpm));
                var maxBpm = tempos.Max(t => Math.Max(t.StartBpm, t.EndBpm));
                var trends = string.Join(", ", tempos.Select(t => t.Trend.ToString()).Distinct());
                sb.AppendLine(string.Create(Invariant, $"Ritmo: {minBpm:F1}–{maxBpm:F1} BPM ({trends})"));
            }
        }

        if (transcription is { Notes.Count: > 0 })
        {
            var notes = transcription.Notes.Where(n => !n.IsRest && n.EndSeconds > start && n.StartSeconds < end).ToArray();
            if (notes.Length > 0)
            {
                var top = string.Join(", ", notes.GroupBy(n => n.Note).OrderByDescending(g => g.Count()).Take(6).Select(g => $"{g.Key}({g.Count()})"));
                sb.AppendLine($"Notas predominantes: {notes.Length} eventos · {top}");
            }
        }

        return CreateChunk(song.SongId, song.Title, MusicChunkKind.SectionSummary, runId,
            sectionLabel, mStart, mEnd, start, end, header, sb.ToString().TrimEnd(),
            [sectionLabel, measureTag]);
    }

    private static MusicKnowledgeChunk? BuildMeasureWindowChunk(
        KnowledgeSongEntry song,
        string? runId,
        int mStart,
        int mEnd,
        double tStart,
        double tEnd,
        HarmonicSummary? harmony,
        TranscriptionResult? transcription,
        TunerComparisonResult? tuner,
        RhythmAnalysis? rhythm)
    {
        var notes = transcription?.Notes.Where(n => !n.IsRest && n.EndSeconds > tStart && n.StartSeconds < tEnd).ToArray() ?? [];
        var chords = harmony?.Chords.Where(c => c.EndSeconds > tStart && c.StartSeconds < tEnd).ToArray() ?? [];
        var pedals = transcription?.Pedals?.Where(p => p.EndSeconds > tStart && p.StartSeconds < tEnd).ToArray() ?? [];
        if (notes.Length == 0 && chords.Length == 0 && pedals.Length == 0)
            return null;

        var header = string.Create(Invariant, $"[Música: {song.Title} | Compassos {mStart}–{mEnd} | {tStart:F2}s–{tEnd:F2}s]");
        var sb = new StringBuilder();
        sb.AppendLine(header);

        if (chords.Length > 0)
            sb.AppendLine("Acordes: " + string.Join(" -> ", chords.Select(c => c.RomanNumeral is null ? c.Chord : $"{c.Chord} ({c.RomanNumeral})")));

        if (notes.Length > 0)
        {
            var distinctNotes = string.Join(", ", notes.Select(n => n.Note).Distinct().Take(12));
            var minMidi = notes.MinBy(n => n.Midi)!;
            var maxMidi = notes.MaxBy(n => n.Midi)!;
            var avgVel = notes.Any(n => n.Velocity.HasValue)
                ? string.Create(Invariant, $" · velocity média {notes.Where(n => n.Velocity.HasValue).Average(n => n.Velocity!.Value):F0}")
                : "";
            sb.AppendLine($"Notas ({notes.Length}): região {minMidi.Note}–{maxMidi.Note}{avgVel} · alturas: {distinctNotes}");
        }

        if (pedals.Length > 0)
            sb.AppendLine($"Pedal sustain CC64: {pedals.Length} acionamento(s) no trecho.");

        if (rhythm is { Meter.Length: > 0 })
        {
            var meters = rhythm.Meter.Where(m => m.End > tStart && m.Start < tEnd && m.Numerator is not null)
                .Select(m => $"{m.Numerator}/{m.Denominator}").Distinct().ToArray();
            if (meters.Length > 0)
                sb.AppendLine($"Compasso: {string.Join(", ", meters)}");
        }

        if (tuner is not null)
        {
            var frames = tuner.Engines.SelectMany(kv => kv.Value.Frames
                .Where(f => f.TimeSeconds >= tStart && f.TimeSeconds <= tEnd)
                .Select(f => (Engine: kv.Key, f.Hz))).ToArray();
            if (frames.Length > 0)
                sb.AppendLine(string.Create(Invariant, $"F0 monofônico: {frames.Length} frames ({frames.Min(f => f.Hz):F1}–{frames.Max(f => f.Hz):F1} Hz)"));
        }

        var kw = new List<string> { $"compasso {mStart}", $"compassos {mStart}-{mEnd}" };
        kw.AddRange(chords.Select(c => c.Chord).Distinct());
        kw.AddRange(notes.Select(n => n.Note).Distinct().Take(8));
        if (pedals.Length > 0) kw.Add("CC64");

        return CreateChunk(song.SongId, song.Title, MusicChunkKind.MeasureWindow, runId,
            null, mStart, mEnd, tStart, tEnd, header, sb.ToString().TrimEnd(), [.. kw]);
    }

    private static MusicKnowledgeChunk BuildExperimentDiffChunk(
        KnowledgeSongEntry song,
        AnalysisRunRecord prev,
        AnalysisRunRecord curr)
    {
        var header = $"[Música: {song.Title} | Experimento de Parâmetros: {prev.ProfileName} -> {curr.ProfileName}]";
        var sb = new StringBuilder();
        sb.AppendLine(header);
        sb.AppendLine($"Run anterior ({prev.Kind}, {prev.ProfileName}): {prev.ParametersSummary} | Resultado: {prev.MetricsSummary}");
        sb.AppendLine($"Run novo ({curr.Kind}, {curr.ProfileName}): {curr.ParametersSummary} | Resultado: {curr.MetricsSummary}");

        var prevNotes = prev.Analysis?.Transcription?.Notes.Count(n => !n.IsRest) ?? 0;
        var currNotes = curr.Analysis?.Transcription?.Notes.Count(n => !n.IsRest) ?? 0;
        if (prevNotes > 0 || currNotes > 0)
            sb.AppendLine($"Variação de notas transcritas: {currNotes - prevNotes:+#;-#;0} ({prevNotes} -> {currNotes}).");

        var prevChords = prev.Harmony?.Chords.Count ?? 0;
        var currChords = curr.Harmony?.Chords.Count ?? 0;
        if (prevChords > 0 || currChords > 0)
            sb.AppendLine($"Variação de segmentos de acordes: {currChords - prevChords:+#;-#;0} ({prevChords} -> {currChords}).");

        return CreateChunk(song.SongId, song.Title, MusicChunkKind.ExperimentDiff, curr.RunId,
            "Experimento", null, null, 0, Math.Max(0.1, song.DurationSeconds), header, sb.ToString().TrimEnd(),
            ["experimento", "parametros", prev.ProfileName, curr.ProfileName]);
    }

    private sealed record MeasureSpan(int Number, double StartSeconds, double EndSeconds);

    private static ScoreTimeline BuildTimeline(TranscriptionResult? transcription, RhythmAnalysis? rhythm, double durationSeconds)
    {
        var fallback = rhythm ?? new RhythmAnalysis(RhythmAnalysis.CurrentVersion, Math.Max(1, durationSeconds), [], [], []);
        return new ScoreTimeline(fallback, ScoreTimeline.DivisionsPerQuarter, alignDownbeat: transcription?.Engine == TranscriptionResult.PianoEngine);
    }

    private static List<MeasureSpan> BuildMeasureBoundaries(ScoreTimeline timeline, double durationSeconds)
    {
        var maxTick = Math.Max(1, timeline.TickAt(Math.Max(0.5, durationSeconds)));
        var list = new List<MeasureSpan>();
        var meters = timeline.Meters;
        var meterIndex = 0;
        var pos = 0;
        while (pos < maxTick && list.Count < 2000)
        {
            var meter = meters[meterIndex];
            var length = meter.Numerator * timeline.Divisions * 4 / meter.Denominator;
            var end = pos == 0 && timeline.PickupTicks > 0 ? timeline.PickupTicks : pos + length;
            if (meterIndex + 1 < meters.Length)
                end = Math.Min(end, meters[meterIndex + 1].Tick);

            list.Add(new MeasureSpan(list.Count + 1, timeline.SecondsAtTick(pos), timeline.SecondsAtTick(end)));
            pos = end;
            if (meterIndex + 1 < meters.Length && pos == meters[meterIndex + 1].Tick)
                meterIndex++;
        }
        return list;
    }

    private static (int? Start, int? End) FindMeasureRange(List<MeasureSpan> windows, double start, double end)
    {
        var matching = windows.Where(w => w.EndSeconds > start && w.StartSeconds < end).ToArray();
        if (matching.Length == 0)
            return (null, null);
        return (matching[0].Number, matching[^1].Number);
    }

    private static MusicKnowledgeChunk CreateChunk(
        string songId,
        string songTitle,
        MusicChunkKind kind,
        string? runId,
        string? sectionLabel,
        int? measureStart,
        int? measureEnd,
        double startSeconds,
        double endSeconds,
        string header,
        string text,
        string[] keywords,
        string? sourceKey = null)
    {
        // Para chunks derivados de conteúdo musical estável, o ChunkId independe de runId para preservar embeddings entre análises complementares.
        var stableRunKey = kind == MusicChunkKind.ExperimentDiff ? runId : "";
        var idInput = string.IsNullOrEmpty(sourceKey)
            ? $"{songId}|{kind}|{stableRunKey}|{sectionLabel}|{measureStart}|{measureEnd}|{startSeconds:F3}|{text}"
            : $"{songId}|{kind}|{stableRunKey}|{sourceKey}|{sectionLabel}|{measureStart}|{measureEnd}|{startSeconds:F3}|{text}";
        var chunkId = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(idInput)))[..16];
        var tokens = Math.Max(1, (int)Math.Ceiling(text.Length / 3.8));
        return new MusicKnowledgeChunk(
            chunkId,
            songId,
            songTitle,
            kind,
            runId,
            sectionLabel,
            measureStart,
            measureEnd,
            Math.Round(startSeconds, 3),
            Math.Round(endSeconds, 3),
            header,
            text,
            keywords.Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            tokens);
    }
}
