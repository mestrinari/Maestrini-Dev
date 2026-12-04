namespace MaestriniDev.Services.MusicTutor;

internal readonly record struct StemTrackTiming(double Start, double End, double Offset, double FadeIn = 0, double FadeOut = 0)
{
    internal StemTrackTiming WithCut(double sourceTime, bool start) =>
        start ? this with { Start = sourceTime } : this with { End = sourceTime };

    internal double? ToTimeline(double sourceTime, bool includeEnd = false) =>
        double.IsFinite(sourceTime) && sourceTime >= Start && (sourceTime < End || (includeEnd && sourceTime == End))
            ? Offset + (sourceTime - Start)
            : null;

    internal double? ToSource(double timelineTime)
    {
        if (!double.IsFinite(timelineTime) || timelineTime < Offset || timelineTime > Offset + (End - Start))
            return null;
        return Math.Min(End, Start + (timelineTime - Offset));
    }
}

internal sealed class StemTimingHistory(StemMixer mixer)
{
    private const int Capacity = 32;
    private readonly List<Change> _changes = [];
    private int _cursor;

    internal bool CanUndo => _cursor > 0;
    internal bool CanRedo => _cursor < _changes.Count;

    internal void Apply(int index, StemTrackTiming timing)
    {
        var before = mixer.GetTiming(index);
        mixer.SetTiming(index, timing.Start, timing.End, timing.Offset, timing.FadeIn, timing.FadeOut);
        var after = mixer.GetTiming(index);
        if (after == before) return;

        _changes.RemoveRange(_cursor, _changes.Count - _cursor);
        _changes.Add(new Change(index, before, after));
        if (_changes.Count > Capacity) _changes.RemoveAt(0);
        _cursor = _changes.Count;
    }

    internal int Undo()
    {
        var change = _changes[_cursor - 1];
        Set(change.Index, change.Before);
        _cursor--;
        return change.Index;
    }

    internal int Redo()
    {
        var change = _changes[_cursor];
        Set(change.Index, change.After);
        _cursor++;
        return change.Index;
    }

    private void Set(int index, StemTrackTiming timing)
    {
        mixer.SetTiming(index, timing.Start, timing.End, timing.Offset, timing.FadeIn, timing.FadeOut);
    }

    private sealed record Change(int Index, StemTrackTiming Before, StemTrackTiming After);
}
