namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class TranscriptionQuantizer
{
    internal static MusicAnalysisResult ApplyForScore(MusicAnalysisResult analysis, RhythmAnalysis? rhythm,
        int? grid, bool autoPiano)
    {
        var piano = analysis.Transcription?.Engine == TranscriptionResult.PianoEngine;
        if (grid is null && autoPiano && piano && rhythm?.Tempo.Any(segment => segment.PulseNumerator.HasValue) == true)
            grid = 16;
        if (grid is not int denominator) return analysis;

        var anchor = piano && rhythm is not null
            ? (rhythm.Beats.FirstOrDefault(beat => beat.IsDownbeat) ?? rhythm.Beats.FirstOrDefault())?.Seconds ?? 0
            : 0;
        var quantized = Apply(analysis, rhythm, denominator, anchor);
        if (quantized.Transcription is { } transcription && transcription.Notes.Any(note => note.IsRest))
            ValidateRests(transcription.Notes);
        return quantized;
    }

    internal static MusicAnalysisResult Apply(MusicAnalysisResult analysis, RhythmAnalysis? rhythm, int denominator, double anchorSeconds = 0)
    {
        if (denominator is not (1 or 2 or 4 or 8 or 16 or 32 or 64))
            throw new ArgumentOutOfRangeException(nameof(denominator));
        if (!double.IsFinite(anchorSeconds))
            throw new ArgumentOutOfRangeException(nameof(anchorSeconds));
        if (analysis.Transcription is not { Notes.Count: > 0 } transcription)
            return analysis;

        var configured = transcription with { Quantization = denominator };
        var timeline = MusicXmlExporter.CreateScoreTimeline(configured, rhythm);
        var maxEnd = transcription.Notes.Where(n => double.IsFinite(n.EndSeconds)).Select(n => n.EndSeconds).DefaultIfEmpty(0).Max();
        var baseDuration = double.IsFinite(analysis.DurationSeconds) ? analysis.DurationSeconds : 0;
        var limit = Math.Max(baseDuration, maxEnd);
        var ticksPerStep = 4d / denominator * timeline.Divisions;
        var anchor = timeline.ElapsedTicksAt(anchorSeconds);
        var firstStep = Math.Ceiling(-anchor / ticksPerStep - 1e-9);
        var lastStep = Math.Floor((timeline.ElapsedTicksAt(limit) - anchor) / ticksPerStep + 1e-9);
        if (lastStep <= firstStep)
            return analysis;

        double RoundStep(double seconds) => Math.Round((timeline.ElapsedTicksAt(Math.Max(0, seconds)) - anchor) / ticksPerStep,
            MidpointRounding.AwayFromZero);
        var notes = transcription.Notes
            .Where(note => double.IsFinite(note.StartSeconds) && double.IsFinite(note.EndSeconds))
            .Select(note =>
            {
                var start = Math.Clamp(RoundStep(note.StartSeconds), firstStep, lastStep - 1);
                var end = Math.Clamp(RoundStep(note.EndSeconds), start + 1, lastStep);
                return note with
                {
                    StartSeconds = Math.Max(0, timeline.SecondsAtTick(anchor + start * ticksPerStep)),
                    EndSeconds = Math.Min(limit, timeline.SecondsAtTick(anchor + end * ticksPerStep))
                };
            }).OrderBy(note => note.StartSeconds).ThenBy(note => note.Midi).ToArray();

        return analysis with { Transcription = configured with { Notes = notes } };
    }

    internal static void ValidateRests(IReadOnlyList<TranscribedNote> notes)
    {
        if (!notes.Any(note => note.IsRest)) return;

        var indexed = notes.Select((note, index) => (Note: note, Row: index + 1));
        foreach (var lane in indexed.GroupBy(item => (Voice: item.Note.Notation?.Voice ?? 1, Staff: item.Note.Notation?.Staff ?? 1)))
        {
            double lastRestEnd = 0, lastNoteEnd = 0;
            foreach (var (note, row) in lane.OrderBy(item => item.Note.StartSeconds))
            {
                if (note.StartSeconds < lastRestEnd || (note.IsRest && note.StartSeconds < lastNoteEnd))
                    throw new FormatException($"Linha {row}: uma pausa se sobrepõe a outra pausa ou nota na voz {lane.Key.Voice}, pauta {lane.Key.Staff}.");
                if (note.IsRest) lastRestEnd = note.EndSeconds;
                else lastNoteEnd = Math.Max(lastNoteEnd, note.EndSeconds);
            }
        }
    }
}
