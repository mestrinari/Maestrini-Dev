namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class SubdivisionEvidence
{
    internal static bool NeedsEvidence(BeatTrackingResult tracking) =>
        TwoPulseBars(tracking).Any();

    internal static IReadOnlyDictionary<double, PulseSubdivision> Classify(BeatTrackingResult tracking, double[] onsets)
    {
        var evidence = new Dictionary<double, PulseSubdivision>();
        foreach (var (start, middle, end) in TwoPulseBars(tracking))
        {
            var first = ClassifyPulse(start, middle, onsets);
            var second = ClassifyPulse(middle, end, onsets);
            if (first == second && first != PulseSubdivision.Unknown)
                evidence.Add(start, first);
        }
        return evidence;
    }

    private static IEnumerable<(double Start, double Middle, double End)> TwoPulseBars(BeatTrackingResult tracking)
    {
        var beats = tracking.Beats;
        var strong = tracking.Downbeats;
        for (var i = 1; i < strong.Length; i++)
        {
            var start = Array.BinarySearch(beats, strong[i - 1]);
            var end = Array.BinarySearch(beats, strong[i]);
            if (start >= 0 && end == start + 2)
                yield return (beats[start], beats[start + 1], beats[end]);
        }
    }

    private static PulseSubdivision ClassifyPulse(double start, double end, double[] onsets)
    {
        var duration = end - start;
        var third = Near(1d / 3);
        var half = Near(0.5);
        var twoThirds = Near(2d / 3);
        if (third && twoThirds && !half) return PulseSubdivision.Ternary;
        if (half && !third && !twoThirds) return PulseSubdivision.Binary;
        return PulseSubdivision.Unknown;

        bool Near(double fraction)
        {
            var target = start + duration * fraction;
            var tolerance = Math.Min(duration * 0.075, 0.055);
            var index = Array.BinarySearch(onsets, target - tolerance);
            if (index < 0) index = ~index;
            return index < onsets.Length && onsets[index] <= target + tolerance;
        }
    }
}
