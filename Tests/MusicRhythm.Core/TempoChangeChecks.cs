using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class TempoChangeChecks
{
    internal static async Task RunAsync(Action<bool, string> check, bool runWorker)
    {
        var bpms = Enumerable.Repeat(100d, 16)
            .Concat(Enumerable.Range(0, 17).Select(index => 100d + index * 2))
            .Concat(Enumerable.Repeat(132d, 16)).ToArray();
        var mixed = Tracking(bpms);
        var analysis = RhythmAnalyzer.Analyze(mixed, changePoints: [16, 32]);
        check(analysis.Tempo.Select(segment => segment.Trend).SequenceEqual(
                [TempoTrend.Stable, TempoTrend.Accelerando, TempoTrend.Stable]),
            "Approved boundaries separate a tempo ramp from stable sections");
        check(analysis.Tempo[1].Start == mixed.Beats[16] && analysis.Tempo[1].End == mixed.Beats[32],
            "Trend boundaries use the original beat timestamps");

        var steady = Tracking(Enumerable.Repeat(120d, 36).ToArray());
        check(RhythmAnalyzer.Analyze(steady, changePoints: [10, 18, 20]).Tempo is [{ Trend: TempoTrend.Stable }],
            "False change points do not split a steady tempo");
        var jump = Tracking([.. Enumerable.Repeat(90d, 16), .. Enumerable.Repeat(120d, 16)]);
        check(RhythmAnalyzer.Analyze(jump, changePoints: [15, 16, 17]).Tempo is
            [{ Trend: TempoTrend.Stable }, { Trend: TempoTrend.AbruptChange }],
            "Worker proposals do not override a confirmed abrupt change");
        check((await TempoChangeService.ProposeAsync(steady.Beats, RhythmAnalyzer.EstimateTempoCurve(steady.Beats),
            CancellationToken.None)).Length == 0, "A flat tempo bypasses the worker");

        foreach (var invalid in new[] { """{"schemaVersion":1,"breakpoints":[16,16]}""",
            """{"schemaVersion":1,"breakpoints":[16,49]}""", """{"schemaVersion":2,"breakpoints":[16]}""" })
        {
            try
            {
                TempoChangeService.Parse(System.Text.Encoding.UTF8.GetBytes(invalid), 49);
                throw new InvalidOperationException("Invalid change-point response was accepted.");
            }
            catch (InvalidDataException) { }
        }
        check(true, "Invalid worker schema or breakpoint indexes are rejected");

        if (!runWorker) return;
        var candidates = await TempoChangeService.ProposeAsync(mixed.Beats, RhythmAnalyzer.EstimateTempoCurve(mixed.Beats),
            CancellationToken.None);
        var inferred = RhythmAnalyzer.Analyze(mixed, changePoints: candidates);
        check(candidates.Any(index => Math.Abs(index - 16) <= 2) && candidates.Any(index => Math.Abs(index - 32) <= 2)
            && inferred.Tempo.Select(segment => segment.Trend).SequenceEqual(
                [TempoTrend.Stable, TempoTrend.Accelerando, TempoTrend.Stable]),
            "Real Ruptures proposes both edges of a tempo ramp and C# verifies the regimes");

        var falling = Tracking(bpms.Reverse().ToArray());
        var descending = await TempoChangeService.ProposeAsync(falling.Beats, RhythmAnalyzer.EstimateTempoCurve(falling.Beats),
            CancellationToken.None);
        check(RhythmAnalyzer.Analyze(falling, changePoints: descending).Tempo.Select(segment => segment.Trend)
            .SequenceEqual([TempoTrend.Stable, TempoTrend.Ritardando, TempoTrend.Stable]),
            "Real Ruptures separates a ritardando from stable passages");
    }

    private static BeatTrackingResult Tracking(double[] bpm)
    {
        var times = new List<double> { 0 };
        foreach (var value in bpm) times.Add(times[^1] + 60 / value);
        return new BeatTrackingResult(1, "direct", times[^1] + 0.5, [.. times], []);
    }
}
