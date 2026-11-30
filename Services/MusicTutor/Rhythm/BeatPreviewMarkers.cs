namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal readonly record struct BeatPreviewMarkers(double Start, double End, bool Repeat)
{
    internal BeatPreviewMarkers? MarkStart(double position, double maximumStart)
    {
        if (!double.IsFinite(position) || position < 0 || position > maximumStart)
            return null;
        if (Repeat && !HasMinimumLength(position, End))
            return null;
        return this with { Start = position };
    }

    internal BeatPreviewMarkers? MarkEnd(double position, double maximumEnd)
    {
        if (!double.IsFinite(position) || position > maximumEnd || !HasMinimumLength(Start, position))
            return null;
        return this with { End = position, Repeat = true };
    }

    private static bool HasMinimumLength(double start, double end) =>
        end - start + 1e-9 >= LoopSampleProvider.MinimumDurationSeconds;
}
