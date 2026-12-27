namespace MaestriniDev.Services.MusicTutor;

internal sealed class KaraokeChordTimeline
{
    internal SummarizedChordSegment[] Segments { get; }
    private readonly double[] _maximumEnds;

    internal KaraokeChordTimeline(IEnumerable<SummarizedChordSegment> segments)
    {
        Segments = segments.Where(segment => segment is not null && !string.IsNullOrWhiteSpace(segment.Chord)
            && double.IsFinite(segment.StartSeconds) && double.IsFinite(segment.EndSeconds)
            && segment.StartSeconds >= 0 && segment.EndSeconds > segment.StartSeconds)
            .OrderBy(segment => segment.StartSeconds).ThenBy(segment => segment.EndSeconds).ToArray();
        _maximumEnds = new double[Segments.Length];
        for (var i = 0; i < Segments.Length; i++) _maximumEnds[i] = Math.Max(i == 0 ? 0 : _maximumEnds[i - 1], Segments[i].EndSeconds);
    }

    internal int Find(double? seconds)
    {
        if (seconds is not { } time || !double.IsFinite(time) || time < 0) return -1;
        var low = 0; var high = Segments.Length - 1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            if (Segments[middle].StartSeconds <= time) low = middle + 1;
            else high = middle - 1;
        }
        for (var i = high; i >= 0 && _maximumEnds[i] > time; i--)
            if (time < Segments[i].EndSeconds) return i;
        return -1;
    }
}
