namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class RhythmFusionEngine
{
    private const double ClusterToleranceSeconds = 0.08;

    internal static RhythmAnalysis Merge(IReadOnlyList<RhythmAnalysis> analyses, double duration,
        int? fixedPulsesPerBar = null)
    {
        if (analyses.Count == 0)
            throw new ArgumentException("Informe pelo menos uma análise rítmica.", nameof(analyses));

        var safeDuration = double.IsFinite(duration) ? Math.Max(0.1, duration) : 0.1;
        var maxBeatTime = Math.Max(0.0, safeDuration - 1e-4);
        var observations = analyses
            .SelectMany((analysis, sourceIndex) => analysis.Beats.Select(beat =>
                (Time: beat.Seconds, Downbeat: beat.IsDownbeat, SourceIndex: sourceIndex)))
            .Where(item => double.IsFinite(item.Time) && item.Time >= 0)
            .OrderBy(item => item.Time)
            .ToArray();

        var merged = new List<BeatEvent>();
        for (var index = 0; index < observations.Length;)
        {
            var anchorTime = observations[index].Time;
            var times = new List<double>();
            var usedSources = new HashSet<int>();
            var downbeats = 0;
            while (index < observations.Length && observations[index].Time - anchorTime <= ClusterToleranceSeconds)
            {
                var obs = observations[index];
                if (usedSources.Add(obs.SourceIndex))
                {
                    times.Add(obs.Time);
                    if (obs.Downbeat) downbeats++;
                    index++;
                }
                else
                {
                    break;
                }
            }

            if (times.Count == 0)
            {
                index++;
                continue;
            }
            var time = Math.Min(maxBeatTime, times.OrderBy(value => value).ElementAt(times.Count / 2));
            if (merged.Count > 0 && time <= merged[^1].Seconds)
                continue;
            var threshold = Math.Max(1, times.Count);
            merged.Add(new BeatEvent(time, downbeats * 2 >= threshold, null));
        }

        var tracking = new BeatTrackingResult(1, "direct", safeDuration,
            merged.Select(beat => beat.Seconds).ToArray(),
            merged.Where(beat => beat.IsDownbeat).Select(beat => beat.Seconds).ToArray());
        return RhythmAnalyzer.Analyze(tracking, fixedPulsesPerBar: fixedPulsesPerBar);
    }
}
