using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class SubdivisionChecks
{
    internal static async Task RunAsync(string root, Action<bool, string> check, bool runWorker)
    {
        var tracking = new BeatTrackingResult(1, "direct", 4.5, [0, 1, 2, 3, 4], [0, 2, 4]);
        var ternary = Enumerable.Range(0, 12).Select(step => step / 3d).ToArray();
        var binary = Enumerable.Range(0, 8).Select(step => step / 2d).ToArray();
        check(SubdivisionEvidence.NeedsEvidence(tracking)
            && !SubdivisionEvidence.NeedsEvidence(new(1, "direct", 4.5, [0, 1, 2, 3, 4], [0, 4])),
            "The onset worker is needed only when a complete two-pulse bar exists");
        check(SubdivisionEvidence.Classify(tracking, ternary).Values.SequenceEqual(
            [PulseSubdivision.Ternary, PulseSubdivision.Ternary]), "Both pulses need subdivisions at one and two thirds");
        check(SubdivisionEvidence.Classify(tracking, binary).Values.SequenceEqual(
            [PulseSubdivision.Binary, PulseSubdivision.Binary]), "Midpoint attacks support binary subdivision");
        check(SubdivisionEvidence.Classify(tracking, ternary.Concat(binary).Distinct().Order().ToArray()).Count == 0
            && SubdivisionEvidence.Classify(tracking, []).Count == 0,
            "Conflicting or absent attacks leave subdivision unknown");
        var inferred = RhythmAnalyzer.Analyze(tracking, SubdivisionEvidence.Classify(tracking, ternary));
        var rejected = RhythmAnalyzer.Analyze(tracking, SubdivisionEvidence.Classify(tracking, binary));
        check(inferred.Meter[0] is { Numerator: 6, Denominator: 8 }
            && inferred.Tempo[0] is { PulseNumerator: 3, PulseDenominator: 8 }
            && rejected.Meter.All(section => section.Numerator is null),
            "Two repeated ternary bars support 6/8 and binary evidence does not");

        try
        {
            OnsetDetectionService.Parse("""{"schemaVersion":1,"durationSeconds":2,"onsets":[0.5,0.4]}""");
            throw new InvalidOperationException("Expected rejection for unordered transients.");
        }
        catch (System.IO.InvalidDataException) { }
        check(true, "Worker timestamps are validated before musical inference");

        if (!runWorker) return;

        var fixtures = Directory.CreateDirectory(Path.Combine(root, "onset-fixtures")).FullName;
        var store = new StageArtifactStore(Path.Combine(root, "onset-cache"));
        var service = new OnsetDetectionService(store);
        foreach (var (numerator, denominator) in new[] { (6, 8), (4, 4) })
        {
            var (reference, wav) = ClickReference.Create(fixtures, numerator, denominator);
            var audio = await new CanonicalAudioNormalizer(store).NormalizeAsync(wav);
            var first = await service.DetectAsync(audio, CancellationToken.None);
            var hit = await service.DetectAsync(audio, CancellationToken.None);
            var onsets = OnsetDetectionService.Parse(await File.ReadAllTextAsync(hit.Path));
            var beatTimes = reference.Beats
                .Where((_, index) => denominator == 8 || index % 2 == 0)
                .Select(beat => beat.Seconds).ToArray();
            var downbeats = reference.Beats.Where(beat => beat.IsDownbeat).Select(beat => beat.Seconds).ToArray();
            var observations = new BeatTrackingResult(1, "direct", reference.DurationSeconds, beatTimes, downbeats);
            var evidence = SubdivisionEvidence.Classify(observations, onsets);
            var expected = denominator == 8 ? PulseSubdivision.Ternary : PulseSubdivision.Binary;
            check(!first.CacheHit && hit.CacheHit && first.Sha256 == hit.Sha256 && evidence.Count >= 6
                && evidence.Values.All(value => value == expected),
                $"Real SciPy worker classifies the annotated {numerator}/{denominator} fixture and reuses onsets");
            if (denominator == 8)
            {
                check(RhythmAnalyzer.Analyze(observations, evidence).Meter.Any(section => section.Numerator == 6),
                    "Real WAV transients and reference beat timestamps yield 6/8");
            }
        }
    }
}
