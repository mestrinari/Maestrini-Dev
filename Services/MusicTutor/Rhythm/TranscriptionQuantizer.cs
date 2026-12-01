namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class TranscriptionQuantizer
{
    internal static MusicAnalysisResult Apply(MusicAnalysisResult analysis, RhythmAnalysis? rhythm, int denominator)
    {
        if (denominator is not (1 or 2 or 4 or 8 or 16 or 32 or 64))
            throw new ArgumentOutOfRangeException(nameof(denominator));
        if (analysis.Transcription is not { Notes.Count: > 0 } transcription)
            return analysis;

        var timeline = MusicXmlExporter.CreateScoreTimeline(transcription, rhythm);
        var limit = Math.Max(analysis.DurationSeconds, transcription.Notes.Max(note => note.EndSeconds));
        var ticksPerStep = 4d / denominator * timeline.Divisions;
        var lastStep = Math.Floor(timeline.ElapsedTicksAt(limit) / ticksPerStep + 1e-9);
        if (lastStep < 1)
            return analysis;

        double RoundStep(double seconds) => Math.Round(timeline.ElapsedTicksAt(Math.Max(0, seconds)) / ticksPerStep,
            MidpointRounding.AwayFromZero);
        var notes = transcription.Notes.Select(note =>
        {
            var start = Math.Clamp(RoundStep(note.StartSeconds), 0, lastStep - 1);
            var end = Math.Clamp(RoundStep(note.EndSeconds), start + 1, lastStep);
            return note with
            {
                StartSeconds = timeline.SecondsAtTick(start * ticksPerStep),
                EndSeconds = Math.Min(limit, timeline.SecondsAtTick(end * ticksPerStep))
            };
        }).OrderBy(note => note.StartSeconds).ThenBy(note => note.Midi).ToArray();

        return analysis with { Transcription = transcription with { Notes = notes, Quantization = denominator } };
    }
}
