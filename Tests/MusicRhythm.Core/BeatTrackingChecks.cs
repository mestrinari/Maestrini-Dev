using System.Diagnostics;
using System.Text.Json;
using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class BeatTrackingChecks
{
    internal static async Task RunAsync(string root, Action<bool, string> check)
    {
        var checkpoint = Path.Combine(root, "fake.ckpt");
        await File.WriteAllTextAsync(checkpoint, "weights-v1");
        var input = new StageArtifact(Path.Combine(root, "audio.wav"), "test-audio-hash", false);
        var service = new BeatTrackingService(new StageArtifactStore(Path.Combine(root, "beats")), new BeatThisWorker());
        var identity = "worker-v1";
        var calls = 0;
        Task<string> Identify(BeatSource _, CancellationToken token) => Task.FromResult(identity);

        Task<string> Run(string audio, string weights, BeatSource source, CancellationToken token)
        {
            check(audio == input.Path && weights == checkpoint, "worker receives canonical audio and local checkpoint");
            calls++;
            return Task.FromResult(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, source = BeatTrackingResult.SourceName(source), durationSeconds = 2,
                beats = new[] { 0d, 0.5, 1 }, downbeats = new[] { 0d }
            }));
        }

        Task<(BeatTrackingResult Result, bool CacheHit)> Track(BeatSource source) =>
            service.TrackAsync(input, checkpoint, source, Identify, Run, CancellationToken.None);

        var first = await Track(BeatSource.Direct);
        var second = await Track(BeatSource.Direct);
        check(!first.CacheHit && second.CacheHit && calls == 1 && second.Result.Downbeats.SequenceEqual([0d]),
            "validated beats and downbeats are reused without rerunning inference");
        check(!(await Track(BeatSource.Hpss)).CacheHit && calls == 2, "direct and HPSS results have distinct cache keys");
        await File.WriteAllTextAsync(checkpoint, "weights-v2");
        check(!(await Track(BeatSource.Direct)).CacheHit && calls == 3, "checkpoint content invalidates cached beats");
        identity = "worker-v2";
        check(!(await Track(BeatSource.Direct)).CacheHit && calls == 4, "worker identity invalidates cached beats");

        identity = "bad-worker";
        try
        {
            await service.TrackAsync(input, checkpoint, BeatSource.Direct, Identify, (_, _, _, _) =>
                Task.FromResult("""{"schemaVersion":1,"source":"direct","durationSeconds":2,"beats":[0.25],"downbeats":[0.5]}"""),
                CancellationToken.None);
            throw new InvalidOperationException("Expected a rejection for a downbeat outside the beat sequence.");
        }
        catch (InvalidDataException) { }
        check(!(await Track(BeatSource.Direct)).CacheHit, "invalid worker output never enters the cache");

        var noBeats = BeatTrackingResult.Parse(
            """{"schemaVersion":1,"source":"direct","durationSeconds":2,"beats":[],"downbeats":[]}""", BeatSource.Direct);
        check(noBeats.Beats.Length == 0, "audio with no detected pulse has an empty valid result");

        check(Match([0, 0.5, 1], [0.03, 0.49, 0.51, 1.2]) == 2,
            "benchmark counts a single detection per reference within 70 ms");
    }

    internal static async Task BenchmarkAsync(string root, string checkpoint, CancellationToken token = default)
    {
        var store = new StageArtifactStore(Path.Combine(root, "benchmark-cache"));
        var normalizer = new CanonicalAudioNormalizer(store);
        var service = new BeatTrackingService(store, new BeatThisWorker());
        Console.WriteLine("Compasso | Entrada | F1 batidas (±70ms) | F1 tempos fortes (±70ms) | Tempo decorrido (s)");
        foreach (var (numerator, denominator) in new[] { (3, 4), (4, 4), (6, 8) })
        {
            var (reference, wav) = ClickReference.Create(root, numerator, denominator);
            var canonical = await normalizer.NormalizeAsync(wav, token);
            var beats = reference.Beats.Select(beat => beat.Seconds).ToArray();
            var downbeats = reference.Beats.Where(beat => beat.IsDownbeat).Select(beat => beat.Seconds).ToArray();
            foreach (var source in new[] { BeatSource.Direct, BeatSource.Hpss })
            {
                var start = Stopwatch.StartNew();
                var (result, _) = await service.TrackAsync(canonical, checkpoint, source, token);
                Console.WriteLine($"{numerator}/{denominator} | {result.Source} | {F1(beats, result.Beats):F3} | "
                    + $"{F1(downbeats, result.Downbeats):F3} | {start.Elapsed.TotalSeconds:F2}");
            }
        }
    }

    private static double F1(double[] reference, double[] actual) =>
        reference.Length + actual.Length == 0 ? 1d : 2d * Match(reference, actual) / (reference.Length + actual.Length);

    private static int Match(double[] reference, double[] actual)
    {
        const double tolerance = 0.07;
        var matches = 0;
        var expected = 0;
        var detected = 0;
        while (expected < reference.Length && detected < actual.Length)
        {
            var difference = actual[detected] - reference[expected];
            if (difference < -tolerance) detected++;
            else if (difference > tolerance) expected++;
            else
            {
                matches++;
                expected++;
                detected++;
            }
        }
        return matches;
    }
}
