using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class RhythmAnalyzerChecks
{
    internal static void Run(string root, Action<bool, string> check)
    {
        foreach (var meter in new[] { (3, 4), (4, 4), (6, 8) })
        {
            var directory = Path.Combine(root, "rhythm");
            Directory.CreateDirectory(directory);
            var (reference, _) = ClickReference.Create(directory, meter.Item1, meter.Item2);
            var tracking = new BeatTrackingResult(1, "direct", reference.DurationSeconds,
                reference.Beats.Select(beat => beat.Seconds).ToArray(),
                reference.Beats.Where(beat => beat.IsDownbeat).Select(beat => beat.Seconds).ToArray());
            var evidence = tracking.Downbeats.ToDictionary(time => time, _ => PulseSubdivision.Ternary);
            var analysis = RhythmAnalyzer.Analyze(tracking, meter.Item2 == 8 ? evidence : null);

            check(analysis.Meter[0].Numerator == meter.Item1 && analysis.Meter[0].Denominator == meter.Item2,
                $"Repeated bars establish {meter.Item1}/{meter.Item2}");
            var jump = analysis.Tempo.Single(segment => segment.Trend == TempoTrend.AbruptChange);
            check(Near(jump.Start, reference.Tempo[1].Start) && Near(jump.StartBpm, 125)
                && jump.PulseNumerator == reference.Tempo[1].PulseNumerator
                && jump.PulseDenominator == reference.Tempo[1].PulseDenominator,
                $"A 100-to-125 BPM change lands on the reference beat in {meter.Item1}/{meter.Item2}");
            var roundTrip = RhythmAnalysis.Parse(analysis.Serialize());
            check(roundTrip.Beats.All(beat => beat.Confidence is null), "Beat This! confidence stays unknown after JSON round-trip");

            if (meter.Item2 == 8)
            {
                var unknown = RhythmAnalyzer.Analyze(tracking);
                check(unknown.Meter.All(section => section.Numerator is null)
                    && unknown.Tempo.All(segment => segment.PulseNumerator is null),
                    "Two pulses per bar alone cannot identify 6/8 or determine the BPM unit");
            }
        }

        var (meterBeats, meterDownbeats) = Pattern([4, 4, 4, 3, 3, 3]);
        var changes = RhythmAnalyzer.Analyze(new(1, "direct", meterBeats[^1] + 0.5, meterBeats, meterDownbeats));
        check(changes.Meter[0].Numerator == 4 && changes.Meter[1].Numerator == 3
            && Near(changes.Meter[1].Start, 6), "A sustained change from 4/4 to 3/4 starts at the correct downbeat");

        var (isolatedBeats, isolatedDownbeats) = Pattern([4, 4, 3, 4, 4]);
        var isolated = RhythmAnalyzer.Analyze(new(1, "direct", isolatedBeats[^1] + 0.5, isolatedBeats, isolatedDownbeats));
        check(isolated.Meter.All(section => section.Numerator != 3), "An isolated three-pulse bar does not establish 3/4");

        foreach (var (start, step, trend) in new[] { (90, 2, TempoTrend.Accelerando), (126, -2, TempoTrend.Ritardando) })
        {
            var ramp = FromBpms(Enumerable.Range(0, 18).Select(i => (double)(start + i * step)));
            var segment = ramp.Tempo.Single();
            check(segment.Trend == trend && Math.Sign(segment.EndBpm - segment.StartBpm) == Math.Sign(step),
                $"A smooth BPM ramp is classified as {trend}");
        }

        var steady = FromBpms([120, 121, 119, 120, 60, 120, 121, 119, 120, 120]);
        check(steady.Tempo.Single().Trend == TempoTrend.Stable && Near(steady.Tempo[0].StartBpm, 120, 1)
            && Near(steady.Beats[5].Seconds - steady.Beats[4].Seconds, 1),
            "Small jitter and an isolated half-tempo interval leave the estimate stable and preserve raw beats");
        var splitBeat = FromBpms([120, 120, 120, 240, 240, 120, 120, 120, 120]);
        check(splitBeat.Tempo.Single().Trend == TempoTrend.Stable
            && Near(splitBeat.Tempo[0].StartBpm, 120), "An extra beat does not create a false double-tempo segment");
        var sustainedJump = FromBpms([70, 70, 70, 70, 70, 140, 140, 140, 140, 140]);
        check(sustainedJump.Tempo.Any(segment => segment.Trend == TempoTrend.AbruptChange && Near(segment.StartBpm, 140)),
            "An enduring change at twice the BPM is preserved as a candidate tempo jump");

        var silence = RhythmAnalyzer.Analyze(new(1, "direct", 2, [], []));
        check(silence.Tempo.Length == 0 && silence.Meter.Single().Numerator is null,
            "Silence returns an indeterminate meter and no tempo");

        var legacy = new RhythmAnalysis(1, 2, [new(0, true, 1)],
            [new(0, 2, 120, 120, 1, 4, TempoTrend.Stable)], []);
        check(RhythmAnalysis.Parse(legacy.Serialize()).SchemaVersion == 1, "Version 1 rhythm JSON remains readable");

        var fiveFourBeats = Enumerable.Range(0, 11).Select(index => index * (60d / 90)).ToArray();
        var fiveFour = RhythmAnalyzer.Analyze(
            new(1, "direct", fiveFourBeats[^1] + 0.5, fiveFourBeats, [fiveFourBeats[0], fiveFourBeats[5], fiveFourBeats[10]]),
            fixedPulsesPerBar: 5);
        var fiveFourTimeline = new ScoreTimeline(fiveFour);
        check(fiveFour.Meter[0].Numerator == 5 && fiveFour.Meter[0].Denominator == 4
            && fiveFour.Tempo[0].PulseNumerator == 1 && fiveFour.Tempo[0].PulseDenominator == 4
            && Near(fiveFourTimeline.Tempos[0].QuarterBpm, 90, 0.1),
            "Fixed 5/4 pulse keeps its 1/4 beat unit and 90 BPM tempo in ScoreTimeline");

        var sixEightBeats = Enumerable.Range(0, 13).Select(index => index * (60d / 180)).ToArray();
        var sixEightFixed = RhythmAnalyzer.Analyze(
            new(1, "direct", sixEightBeats[^1] + 0.5, sixEightBeats, [sixEightBeats[0], sixEightBeats[6], sixEightBeats[12]]),
            fixedPulsesPerBar: 6);
        var sixEightTimeline = new ScoreTimeline(sixEightFixed);
        check(sixEightFixed.Meter[0].Numerator == 6 && sixEightFixed.Meter[0].Denominator == 8
            && sixEightFixed.Tempo[0].PulseNumerator == 1 && sixEightFixed.Tempo[0].PulseDenominator == 8
            && Near(sixEightTimeline.Tempos[0].QuarterBpm, 90, 0.1),
            "Fixed 6/8 pulse maps 6 subdivisions per bar to 1/8 pulse without tripling BPM");

        double[] shortSegmentBpms = [90, 90, 90, 90, 94, 98, 102, 106];
        var shortTimes = new List<double> { 0 };
        foreach (var bpm in shortSegmentBpms)
            shortTimes.Add(shortTimes[^1] + 60 / bpm);
        var shortTracking = new BeatTrackingResult(1, "direct", shortTimes[^1] + 0.5, [.. shortTimes], []);
        var shortIgnored = RhythmAnalyzer.Analyze(shortTracking, changePoints: [4]);
        var shortApplied = RhythmAnalyzer.Analyze(shortTracking, changePoints: [4], minimumSegmentIntervals: 4);
        check(shortIgnored.Tempo.Length == 1 && shortApplied.Tempo.Length == 2
            && shortApplied.Tempo[0].Trend == TempoTrend.Stable
            && shortApplied.Tempo[1].Trend == TempoTrend.Accelerando,
            "MinimumSegmentIntervals is forwarded to RhythmAnalyzer to allow shorter tempo segments");

        // Steep ritardando must never emit non-positive StartBpm/EndBpm
        var steepRit = FromBpms([40, 38, 35, 31, 26, 20, 15, 10]);
        check(steepRit.Tempo.All(seg => seg.StartBpm > 0 && seg.EndBpm > 0 && double.IsFinite(seg.StartBpm) && double.IsFinite(seg.EndBpm)),
            "Steep ritardando clamps tempo segments to positive finite BPM");

        // RhythmFusionEngine must clamp beat == duration without throwing
        var beatAtEnd = new RhythmAnalysis(4, 1, [new(0, true, 1), new(1, false, 1), new(2, false, 1), new(3, false, 1), new(4.0, true, 1)], [], []);
        var fused = RhythmFusionEngine.Merge([beatAtEnd], 4.0);
        check(fused.Beats.All(b => b.Seconds < 4.0),
            "RhythmFusionEngine clamps beat timestamps strictly below duration");
    }

    private static RhythmAnalysis FromBpms(IEnumerable<double> bpms)
    {
        var times = new List<double> { 0 };
        foreach (var bpm in bpms)
            times.Add(times[^1] + 60 / bpm);
        return RhythmAnalyzer.Analyze(new(1, "direct", times[^1] + 0.5, [.. times], []));
    }

    private static (double[], double[]) Pattern(int[] bars)
    {
        var beats = Enumerable.Range(0, bars.Sum() + 1).Select(index => index * 0.5).ToArray();
        var downbeats = new List<double> { 0 };
        foreach (var bar in bars)
            downbeats.Add(downbeats[^1] + bar * 0.5);
        return (beats, [.. downbeats]);
    }

    private static bool Near(double actual, double expected, double tolerance = 0.00001) =>
        Math.Abs(actual - expected) < tolerance;
}
