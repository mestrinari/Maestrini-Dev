namespace MaestriniDev.Services.MusicTutor.Rhythm;

// Ternary means independent evidence of three subdivisions per detected pulse.
internal enum PulseSubdivision { Unknown, Binary, Ternary }

internal static class RhythmAnalyzer
{
    internal static RhythmAnalysis Analyze(BeatTrackingResult tracking,
        IReadOnlyDictionary<double, PulseSubdivision>? subdivisions = null, int[]? changePoints = null,
        int? fixedPulsesPerBar = null, int? minimumSegmentIntervals = null)
    {
        tracking.Validate();
        var strong = tracking.Downbeats.ToHashSet();
        var beats = tracking.Beats.Select(time => new BeatEvent(time, strong.Contains(time), null)).ToArray();
        var meter = InferMeter(beats, tracking.DurationSeconds, subdivisions, fixedPulsesPerBar);
        var tempo = DescribeTempo(tracking.Beats, meter, changePoints ?? [], fixedPulsesPerBar, minimumSegmentIntervals);
        return new RhythmAnalysis(RhythmAnalysis.CurrentVersion, tracking.DurationSeconds, beats, tempo, meter);
    }

    private static MeterSection[] InferMeter(BeatEvent[] beats, double duration,
        IReadOnlyDictionary<double, PulseSubdivision>? subdivisions, int? fixedPulsesPerBar)
    {
        var downbeats = Enumerable.Range(0, beats.Length).Where(index => beats[index].IsDownbeat).ToArray();
        var bars = new List<MeterSection>();
        for (var i = 0; i + 1 < downbeats.Length; i++)
        {
            var first = downbeats[i];
            var end = downbeats[i + 1];
            var start = beats[first].Seconds;
            var pulseCount = fixedPulsesPerBar ?? (end - first);
            var subdivision = subdivisions?.GetValueOrDefault(start) ?? PulseSubdivision.Unknown;
            (int? Numerator, int? Denominator) signature = fixedPulsesPerBar is int fixedPulses
                ? fixedPulses switch
                {
                    2 when subdivision == PulseSubdivision.Ternary => (6, 8),
                    6 => (6, 8),
                    _ => (fixedPulses, 4)
                }
                : (pulseCount, subdivision) switch
                {
                    (2, PulseSubdivision.Ternary) => (6, 8),
                    (3, not PulseSubdivision.Ternary) => (3, 4),
                    (4, not PulseSubdivision.Ternary) => (4, 4),
                    _ => (null, null)
                };
            bars.Add(new MeterSection(start, beats[end].Seconds, signature.Numerator, signature.Denominator,
                signature.Numerator.HasValue ? 0.75 : 0));
        }
        if (fixedPulsesPerBar is int fixedSingle && bars.Count == 1 && bars[0].Numerator is null)
        {
            var sub = subdivisions?.GetValueOrDefault(bars[0].Start) ?? PulseSubdivision.Unknown;
            (int Num, int Den) sig = fixedSingle switch
            {
                2 when sub == PulseSubdivision.Ternary => (6, 8),
                6 => (6, 8),
                _ => (fixedSingle, 4)
            };
            bars[0] = bars[0] with { Numerator = sig.Num, Denominator = sig.Den, Confidence = 0.75 };
        }

        var sections = new List<MeterSection>();
        var cursor = 0d;
        for (var first = 0; first < bars.Count;)
        {
            var bar = bars[first];
            var end = first + 1;
            while (end < bars.Count && bars[end].Numerator == bar.Numerator && bars[end].Denominator == bar.Denominator)
                end++;

            AddUnknownUntil(bar.Start);
            var last = bars[end - 1].End;
            if ((end - first >= 2 || fixedPulsesPerBar.HasValue) && bar.Numerator.HasValue)
            {
                sections.Add(bar with { End = last });
                cursor = last;
            }
            else
            {
                AddUnknownUntil(last);
            }
            first = end;
        }

        if (sections.LastOrDefault() is { Numerator: not null } tailSection && duration > cursor)
        {
            var lastBarDuration = bars.Count > 0 ? bars[^1].End - bars[^1].Start : 0d;
            if (lastBarDuration > 0 && duration - cursor <= lastBarDuration * 1.5)
            {
                sections[^1] = tailSection with { End = duration };
                cursor = duration;
            }
        }
        AddUnknownUntil(duration);
        return [.. sections];

        void AddUnknownUntil(double end)
        {
            if (end <= cursor) return;
            if (sections.LastOrDefault() is { Numerator: null } previous)
                sections[^1] = previous with { End = end };
            else
                sections.Add(new MeterSection(cursor, end, null, null, 0));
            cursor = end;
        }
    }

    internal const int MinimumTrendIntervals = 8;

    internal static double[] EstimateTempoCurve(double[] beats)
    {
        if (beats.Length < 4) return [];
        var intervals = new double[beats.Length - 1];
        for (var i = 0; i < intervals.Length; i++)
            intervals[i] = beats[i + 1] - beats[i];

        var bpms = intervals.Select(interval => 60 / interval).ToArray();
        if (bpms.Any(bpm => !double.IsFinite(bpm))) return [];
        // Only repair isolated half/double time in the estimate; preserve raw beat times.
        for (var i = 1; i + 1 < intervals.Length; i++)
        {
            var previous = intervals[i - 1];
            var next = intervals[i + 1];
            var neighbor = (previous + next) / 2;
            var ratio = intervals[i] / neighbor;
            if (Math.Abs(previous - next) <= neighbor * 0.12
                && (ratio is >= 0.45 and <= 0.55 or >= 1.8 and <= 2.2))
                bpms[i] = 60 / neighbor;
        }

        // An extra detection often splits one normal interval into two short ones.
        for (var i = 1; i + 2 < intervals.Length; i++)
        {
            var left = intervals[i - 1];
            var right = intervals[i + 2];
            var neighbor = (left + right) / 2;
            if (Math.Abs(left - right) <= neighbor * 0.12
                && intervals[i] / neighbor is >= 0.3 and <= 0.7
                && intervals[i + 1] / neighbor is >= 0.3 and <= 0.7
                && Math.Abs(intervals[i] + intervals[i + 1] - neighbor) <= neighbor * 0.12)
            {
                bpms[i] = 60 / neighbor;
                bpms[i + 1] = bpms[i];
            }
        }

        var smooth = (double[])bpms.Clone();
        for (var i = 1; i + 1 < bpms.Length; i++)
            smooth[i] = Median(bpms[i - 1], bpms[i], bpms[i + 1]);

        return smooth;
    }

    private static TempoSegment[] DescribeTempo(double[] beats, MeterSection[] meter, int[] changePoints,
        int? fixedPulsesPerBar, int? minimumSegmentIntervals)
    {
        var smooth = EstimateTempoCurve(beats);
        if (smooth.Length == 0) return [];
        var candidates = changePoints.Distinct().Order().ToArray();
        var candidateIndex = 0;
        var segments = new List<TempoSegment>();
        var first = 0;
        var abrupt = false;
        var sectionIndex = 0;
        var pulse = PulseAt(beats[0]);
        for (var i = 1; i < smooth.Length; i++)
        {
            var nextPulse = PulseAt(beats[i]);
            var jump = IsJump(i);
            if (jump || nextPulse != pulse)
            {
                AddSegments(i);
                first = i;
                abrupt = jump;
                pulse = nextPulse;
            }
        }
        AddSegments(smooth.Length);
        return [.. segments];

        (int?, int?) PulseAt(double time)
        {
            while (sectionIndex + 1 < meter.Length && time >= meter[sectionIndex].End)
                sectionIndex++;
            var section = meter[sectionIndex];
            return (section.Numerator, section.Denominator) switch
            {
                (6, 8) when fixedPulsesPerBar == 6 => (1, 8),
                (6, 8) => (3, 8),
                (>= 1, 4) => (1, 4),
                _ => (null, null)
            };
        }

        bool IsJump(int index)
        {
            if (index - first < 3 || smooth.Length - index < 3) return false;
            var left = Median(smooth[index - 3], smooth[index - 2], smooth[index - 1]);
            var right = Median(smooth[index], smooth[index + 1], smooth[index + 2]);
            var threshold = Math.Max(6, left * 0.06);
            return Math.Abs(right - left) >= threshold && Math.Abs(smooth[index] - smooth[index - 1]) >= threshold;
        }

        void AddSegments(int end)
        {
            var minimumIntervals = Math.Clamp(minimumSegmentIntervals ?? MinimumTrendIntervals, 2, 64);
            var start = first;
            var jump = abrupt;
            while (candidateIndex < candidates.Length && candidates[candidateIndex] < end)
            {
                var candidate = candidates[candidateIndex++];
                if (candidate - start < minimumIntervals || end - candidate < minimumIntervals)
                    continue;

                // The worker proposes boundaries. The domain admits only distinct sustained regimes.
                var before = Fit(candidate - minimumIntervals, candidate, false);
                var after = Fit(candidate, candidate + minimumIntervals, false);
                var stableSplit = before.Trend == TempoTrend.Stable && after.Trend == TempoTrend.Stable
                    && Math.Abs(after.StartBpm - before.StartBpm) >= Math.Max(3.0, before.StartBpm * 0.03);
                if (!stableSplit && (before.Trend == after.Trend || before.Trend == TempoTrend.Variable || after.Trend == TempoTrend.Variable))
                    continue;

                segments.Add(Fit(start, candidate, jump));
                start = candidate;
                jump = false;
            }
            segments.Add(Fit(start, end, jump));
        }

        TempoSegment Fit(int first, int end, bool abrupt)
        {
            var count = end - first;
            var startTime = beats[first];
            var endTime = beats[end];
            var meanTime = 0d;
            var meanBpm = 0d;
            for (var j = first; j < end; j++)
            {
                meanTime += (beats[j] - startTime) / count;
                meanBpm += smooth[j] / count;
            }

            var variance = 0d;
            var covariance = 0d;
            for (var j = first; j < end; j++)
            {
                var time = beats[j] - startTime - meanTime;
                variance += time * time;
                covariance += time * (smooth[j] - meanBpm);
            }
            var slope = variance > 0 ? covariance / variance : 0;
            var residual = 0d;
            for (var j = first; j < end; j++)
            {
                var error = smooth[j] - (meanBpm + slope * (beats[j] - startTime - meanTime));
                residual += error * error / count;
            }

            var tolerance = Math.Max(3, meanBpm * 0.025);
            var variation = slope * (beats[end - 1] - startTime);
            var trend = abrupt ? TempoTrend.AbruptChange
                : Math.Sqrt(residual) > tolerance ? TempoTrend.Variable
                : count >= 4 && Math.Abs(slope) >= 0.15 && Math.Abs(variation) >= tolerance
                    ? slope > 0 ? TempoTrend.Accelerando : TempoTrend.Ritardando
                    : TempoTrend.Stable;
            var varying = trend is TempoTrend.Accelerando or TempoTrend.Ritardando;
            var startBpm = varying ? meanBpm - slope * meanTime : meanBpm;
            var endBpm = varying ? startBpm + variation : meanBpm;
            if (startBpm <= 1.0 || endBpm <= 1.0 || !double.IsFinite(startBpm) || !double.IsFinite(endBpm))
            {
                var safeMean = double.IsFinite(meanBpm) && meanBpm > 1.0 ? meanBpm : 60.0;
                return new TempoSegment(startTime, endTime, safeMean, safeMean, pulse.Item1, pulse.Item2, TempoTrend.Variable);
            }
            return new TempoSegment(startTime, endTime, startBpm, endBpm, pulse.Item1, pulse.Item2, trend);
        }
    }

    private static double Median(double a, double b, double c) =>
        Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));
}
