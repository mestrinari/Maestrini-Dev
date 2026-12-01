namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class PianoRhythmWorkflow
{
    internal sealed record Result(MusicAnalysisResult Music, RhythmAnalysis Rhythm, bool Cached, string? RhythmWarning);

    internal static async Task<Result> RunAsync(string path, string checkpoint, BeatSource source,
        Func<string, string, BeatSource, CancellationToken, Task<(RhythmAnalysis Analysis, bool Cached, string? Warning)>> analyzeRhythm,
        Func<string, CancellationToken, Task<MusicAnalysisResult>> transcribe, Action rhythmReady,
        ScoreTimingOverride timing, int? grid, bool autoGrid, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var (rhythm, cached, warning) = await analyzeRhythm(path, checkpoint, source, token).ConfigureAwait(false);
        rhythm.Validate();
        token.ThrowIfCancellationRequested();
        rhythmReady();
        token.ThrowIfCancellationRequested();
        var music = await transcribe(path, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();

        if (music.Transcription is { } transcription)
            music = TranscriptionQuantizer.ApplyForScore(music, timing.Apply(rhythm, transcription), grid, autoGrid);

        if (rhythm.Beats.Length == 0 || !ScoreTimeline.HasScoreTiming(rhythm))
        {
            const string insufficient = "O Beat This! não encontrou informação rítmica suficiente para montar a grade automática.";
            warning = warning is null ? insufficient : $"{warning}{Environment.NewLine}{insufficient}";
        }

        if (warning is not null)
            music = music with { Warnings = [.. music.Warnings, warning] };

        return new Result(music, rhythm, cached, warning);
    }
}
