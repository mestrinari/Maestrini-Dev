namespace MaestriniDev.Services.MusicTutor.Rhythm;

// MusicXML describes playback in quarter notes, even when the detected pulse is dotted.
internal sealed class ScoreTimeline
{
    internal const int DivisionsPerQuarter = 4;
    private const double DefaultTempo = 120;
    internal readonly record struct TempoPoint(double Seconds, double QuarterBpm, double Ticks);
    internal readonly record struct MeterPoint(int Tick, int Numerator, int Denominator);

    internal int Divisions { get; }
    internal int PickupTicks { get; }
    internal TempoPoint[] Tempos { get; }
    internal MeterPoint[] Meters { get; }

    internal static bool HasScoreTiming(RhythmAnalysis? rhythm) =>
        rhythm is not null && (rhythm.Tempo.Any(segment => segment.PulseNumerator.HasValue)
            || rhythm.Meter.Any(section => section.Numerator.HasValue));

    internal ScoreTimeline(RhythmAnalysis rhythm, int divisions = DivisionsPerQuarter, bool alignDownbeat = false)
    {
        rhythm.Validate();
        Divisions = divisions;
        var tempo = new List<TempoPoint> { new(0, DefaultTempo, 0) };
        foreach (var segment in rhythm.Tempo)
        {
            if (segment.PulseNumerator is not int numerator || segment.PulseDenominator is not int denominator)
                continue;
            var quartersPerPulse = 4d * numerator / denominator;
            var start = segment.StartBpm * quartersPerPulse;
            var finish = segment.EndBpm * quartersPerPulse;
            if (!double.IsFinite(start) || !double.IsFinite(finish) || start <= 0 || finish <= 0)
                continue;

            AddTempo(segment.Start, start);
            if (start != finish)
            {
                var duration = segment.End - segment.Start;
                var pieces = (int)Math.Clamp(Math.Ceiling(duration), 1, 512);
                for (var step = 1; step <= pieces; step++)
                {
                    var fraction = step / (double)pieces;
                    AddTempo(segment.Start + duration * fraction, start + (finish - start) * fraction);
                }
            }
        }

        Tempos = [.. tempo];
        var meters = new List<MeterPoint> { new(0, 4, 4) };
        foreach (var section in rhythm.Meter)
        {
            if (section.Numerator is not (>= 1 and <= 32) || section.Denominator is not (1 or 2 or 4 or 8 or 16))
                continue;

            var last = meters[^1];
            var candidate = new MeterPoint(TickAt(section.Start), section.Numerator.Value, section.Denominator.Value);
            if (candidate.Numerator == last.Numerator && candidate.Denominator == last.Denominator)
                continue;
            if (candidate.Tick == last.Tick)
                meters[^1] = candidate;
            else
                meters.Add(candidate);
        }

        Meters = [.. meters];
        if (alignDownbeat && rhythm.Beats.FirstOrDefault(beat => beat.IsDownbeat) is { Seconds: > 0 } downbeat)
        {
            var firstBar = Meters[0];
            var tick = TickAt(downbeat.Seconds);
            if (tick > 0 && tick < firstBar.Numerator * Divisions * 4 / firstBar.Denominator)
                PickupTicks = tick;
        }

        void AddTempo(double seconds, double bpm)
        {
            var last = tempo[^1];
            if (seconds == last.Seconds)
                tempo[^1] = last with { QuarterBpm = bpm };
            else if (bpm != last.QuarterBpm)
                tempo.Add(new TempoPoint(seconds, bpm, TicksFrom(last, seconds)));
        }
    }

    internal int TickAt(double seconds) =>
        checked((int)Math.Round(ElapsedTicksAt(seconds), MidpointRounding.AwayFromZero));

    internal double EndAfterQuarterNotes(double startSeconds, double quarterNotes)
        => SecondsAtTick(ElapsedTicksAt(startSeconds) + quarterNotes * Divisions);

    internal double SecondsAtTick(double tick)
    {
        var point = Tempos[FindTempoPoint(tick, byTicks: true)];
        return point.Seconds + (tick - point.Ticks) * 60 / (point.QuarterBpm * Divisions);
    }

    internal double ElapsedTicksAt(double seconds) => TicksFrom(Tempos[FindTempoPoint(seconds, byTicks: false)], seconds);

    private int FindTempoPoint(double value, bool byTicks)
    {
        var low = 0;
        var high = Tempos.Length;
        while (low + 1 < high)
        {
            var middle = low + (high - low) / 2;
            if ((byTicks ? Tempos[middle].Ticks : Tempos[middle].Seconds) <= value)
                low = middle;
            else
                high = middle;
        }

        return low;
    }

    private double TicksFrom(TempoPoint point, double seconds) =>
        point.Ticks + (seconds - point.Seconds) * point.QuarterBpm * Divisions / 60;
}
