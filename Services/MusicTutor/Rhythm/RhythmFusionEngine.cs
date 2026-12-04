namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class RhythmFusionEngine
{
    private const double ClusterToleranceSeconds = 0.08;

    internal static RhythmAnalysis Merge(IReadOnlyList<RhythmAnalysis> analyses, double duration,
        int? fixedPulsesPerBar = null)
    {
        if (analyses.Count == 0)
            throw new ArgumentException("Informe pelo menos uma análise rítmica.", nameof(analyses));

        var observations = analyses.SelectMany(analysis => analysis.Beats.Select(beat =>
            (Time: beat.Seconds, Downbeat: beat.IsDownbeat))).OrderBy(item => item.Time).ToArray();
        var merged = new List<BeatEvent>();
        for (var index = 0; index < observations.Length;)
        {
            var first = index;
            var times = new List<double>();
            var downbeats = 0;
            var last = observations[index].Time;
            while (index < observations.Length && observations[index].Time - last <= ClusterToleranceSeconds)
            {
                times.Add(observations[index].Time);
                if (observations[index].Downbeat) downbeats++;
                last = observations[index].Time;
                index++;
            }

            var time = times.OrderBy(value => value).ElementAt(times.Count / 2);
            var sourceCount = index - first;
            merged.Add(new BeatEvent(time, downbeats * 2 >= sourceCount, null));
        }

        var tracking = new BeatTrackingResult(1, "direct", Math.Max(0.1, duration),
            merged.Select(beat => beat.Seconds).ToArray(),
            merged.Where(beat => beat.IsDownbeat).Select(beat => beat.Seconds).ToArray());
        return RhythmAnalyzer.Analyze(tracking, fixedPulsesPerBar: fixedPulsesPerBar);
    }
}
