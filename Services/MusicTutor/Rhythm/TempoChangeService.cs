using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class TempoChangeService
{
    private sealed record Result(int SchemaVersion, int[] Breakpoints);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static Task<int[]> ProposeAsync(double[] beats, double[] bpms, CancellationToken token) =>
        ProposeAsync(beats, bpms, null, token);

    internal static async Task<int[]> ProposeAsync(double[] beats, double[] bpms, TempoSegmentParameters? parameters, CancellationToken token)
    {
        var minIntervals = parameters?.MinimumSegmentIntervals ?? RhythmAnalyzer.MinimumTrendIntervals;
        var penalty = parameters?.Penalty ?? 0.002;
        if (bpms.Length < 2 * minIntervals) return [];
        // A nearly flat curve does not need an external process.
        if (bpms.Max() - bpms.Min() < 3) return [];

        var script = Path.Combine(AppContext.BaseDirectory, "Tools", "MusicAudio", "segment_tempo.py");
        var start = new MusicWslConfiguration().BuildBeatWorkerStartInfo(script);
        using var input = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new
        {
            bpms,
            seconds = beats[..bpms.Length],
            minimumSegmentIntervals = minIntervals,
            penalty
        }));
        using var output = new MemoryStream();
        await MusicPythonWorker.RunAsync(start, input, output, 64 * 1024, "segmentação local com Ruptures",
            TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
        return Parse(output.GetBuffer().AsSpan(0, (int)output.Length), bpms.Length);
    }

    internal static int[] Parse(ReadOnlySpan<byte> json, int intervalCount)
    {
        var result = JsonSerializer.Deserialize<Result>(json, JsonOptions);
        if (result is null || result.SchemaVersion != 1 || result.Breakpoints is null)
            throw new InvalidDataException("Resposta inválida da segmentação de andamento.");
        var previous = 0;
        foreach (var index in result.Breakpoints)
        {
            if (index <= previous || index >= intervalCount)
                throw new InvalidDataException("Ponto de mudança fora de ordem ou fora da curva de andamento.");
            previous = index;
        }
        return result.Breakpoints;
    }
}
