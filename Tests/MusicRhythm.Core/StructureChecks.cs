using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class StructureChecks
{
    internal static async Task RunAsync(string root, Action<bool, string> check, bool runWorker)
    {
        var parsed = StructureEstimate.Parse(
            """{"schemaVersion":1,"engine":"msaf-foote","durationSeconds":30,"boundaries":[1,10,10.5,20,29]}""");
        check(parsed.GetSections().SequenceEqual([new(0, 10), new(10, 20), new(20, 30)]),
            "Structural sections cover the track and suppress tiny fragments");

        foreach (var json in new[]
        {
            """{"schemaVersion":2,"engine":"msaf-foote","durationSeconds":4,"boundaries":[]}""",
            """{"schemaVersion":1,"engine":"other","durationSeconds":4,"boundaries":[]}""",
            """{"schemaVersion":1,"engine":"msaf-foote","durationSeconds":4,"boundaries":[2,1]}""",
            """{"schemaVersion":1,"engine":"msaf-foote","durationSeconds":4,"boundaries":[4]}""",
            """{"schemaVersion":2,"engine":"msaf-foote","durationSeconds":4,"boundaries":[2],"descriptors":[[0],[1]]}"""
        })
        {
            try
            {
                StructureEstimate.Parse(json);
                throw new InvalidOperationException("Invalid structural segmentation accepted.");
            }
            catch (InvalidDataException) { }
        }
        check(true, "Structure rejects invalid versions, engines, boundaries and descriptors");

        var grouped = new StructureEstimate(2, "msaf-foote", 30, [10, 20])
        {
            Descriptors = [Descriptor(0), Descriptor(2), Descriptor(0.1)]
        };
        check(grouped.GetSections().Select(section => section.Group).SequenceEqual(["A", "B", "A"]),
            "Similar nonadjacent sections get the same label in order of appearance");

        var chain = grouped with { Descriptors = [Descriptor(0), Descriptor(0.3), Descriptor(0.6)] };
        check(chain.GetSections().Select(section => section.Group).SequenceEqual(["A", "A", "B"]),
            "An intermediate descriptor cannot link dissimilar sections transitively");
        var merged = grouped with
        {
            Boundaries = [10, 10.5, 20],
            Descriptors = [Descriptor(0), Descriptor(0), Descriptor(2), Descriptor(0.1)]
        };
        check(merged.GetSections().SequenceEqual([new(0, 10, "A"), new(10, 20, "B"), new(20, 30, "A")]),
            "Grouping remains aligned after discarding a short fragment");

        var serialized = System.Text.Json.JsonSerializer.Serialize(grouped,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        check(StructureEstimate.Parse(serialized).GetSections().SequenceEqual(grouped.GetSections()),
            "Version 2 payload round-trip preserves the groups");

        if (!runWorker) return;

        var store = new StageArtifactStore(Path.Combine(root, "structure-cache"));
        var normalizer = new CanonicalAudioNormalizer(store);
        var service = new StructureService(store);
        var sample = Path.Combine(root, "structure-aba.wav");
        LoudnessChecks.WriteStereoWave(sample, 36, time =>
            0.24 * Math.Sin(2 * Math.PI * (time is >= 12 and < 24 ? 1500 : 220) * time));
        var audio = await normalizer.NormalizeAsync(sample);
        var (first, initialHit) = await service.AnalyzeAsync(audio, CancellationToken.None);
        var (reused, hit) = await service.AnalyzeAsync(audio, CancellationToken.None);
        var splits = first.GetSections().Skip(1).Select(section => section.StartSeconds).ToArray();
        check(splits.Length == 2 && Math.Abs(splits[0] - 12) < 1 && Math.Abs(splits[1] - 24) < 1,
            "Real MSAF recovers both spectrum changes within one second on the annotated A/B/A fixture");
        check(first.GetSections().Select(section => section.Group).SequenceEqual(["A", "B", "A"]),
            "Real MSAF features group the annotated A/B/A recording without forcing a cluster count");
        check(!initialHit && hit && reused.GetSections().SequenceEqual(first.GetSections()),
            "Real structure detection reuses the cached boundaries");

        var silence = Path.Combine(root, "structure-silence.wav");
        LoudnessChecks.WriteStereoWave(silence, 9, _ => 0);
        var silentAudio = await normalizer.NormalizeAsync(silence);
        var (silent, _) = await service.AnalyzeAsync(silentAudio, CancellationToken.None);
        check(silent.Boundaries.Length == 0 && silent.GetSections().SequenceEqual([new(0, 9)]),
            "Real MSAF worker does not invent divisions for silence");
    }

    private static double[] Descriptor(double value) => Enumerable.Repeat(value, 24).ToArray();
}
