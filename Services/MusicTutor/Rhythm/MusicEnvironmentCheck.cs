using System.IO;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class MusicEnvironmentCheck
{
    internal sealed record Result(string Name, string? Failure);

    internal static Task<Result[]> RunAsync(BeatSource source, CancellationToken token) =>
        ProbeAsync([
            ("FFmpeg", CanonicalAudioNormalizer.GetFfmpegIdentityAsync),
            ("Beat This!", cancellation => new BeatThisWorker().GetIdentityAsync(source, cancellation)),
            ("MSAF", cancellation => DescribeAsync("segment_structure.py", "MSAF", cancellation)),
            ("pyloudnorm", cancellation => DescribeAsync("measure_loudness.py", "pyloudnorm", cancellation)),
            ("SciPy", cancellation => DescribeAsync("detect_onsets.py", "SciPy", cancellation)),
            ("Ruptures", ProbeTempoAsync)
        ], token);

    internal static async Task<Result[]> ProbeAsync(
        (string Name, Func<CancellationToken, Task> Run)[] probes, CancellationToken token)
    {
        var results = new List<Result>(probes.Length);
        foreach (var (name, run) in probes)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                await run(token).ConfigureAwait(false);
                results.Add(new Result(name, null));
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                results.Add(new Result(name, error.Message));
            }
        }

        token.ThrowIfCancellationRequested();
        return results.ToArray();
    }

    private static async Task DescribeAsync(string scriptName, string provider, CancellationToken token)
    {
        var script = Path.Combine(AppContext.BaseDirectory, "Tools", "MusicAudio", scriptName);
        if (!File.Exists(script)) throw new FileNotFoundException($"Script {scriptName} ausente.");
        var start = new MusicWslConfiguration().BuildBeatWorkerStartInfo(script);
        start.ArgumentList.Add("--describe");
        using var output = new MemoryStream();
        await MusicPythonWorker.RunAsync(start, Stream.Null, output, 16 * 1024, provider,
            TimeSpan.FromSeconds(30), token, inference: false).ConfigureAwait(false);
    }

    private static Task ProbeTempoAsync(CancellationToken token)
    {
        var count = 2 * RhythmAnalyzer.MinimumTrendIntervals;
        var seconds = Enumerable.Range(0, count).Select(index => index * 0.5).ToArray();
        var bpms = seconds.Select((_, index) => index < count / 2 ? 100d : 120d).ToArray();
        return TempoChangeService.ProposeAsync(seconds, bpms, token);
    }
}
