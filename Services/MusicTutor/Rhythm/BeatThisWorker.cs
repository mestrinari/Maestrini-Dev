using System.IO;
using System.Text;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class BeatThisWorker
{
    private readonly string _script = Path.Combine(AppContext.BaseDirectory, "Tools", "MusicAudio", "track_beats.py");
    private readonly MusicWslConfiguration _configuration = new();

    internal async Task<string> GetIdentityAsync(BeatSource source, CancellationToken token)
    {
        var scriptHash = await StageArtifactStore.HashFileAsync(_script, token).ConfigureAwait(false);
        var versions = await RunAsync(source, ["--describe"], 16 * 1024, TimeSpan.FromSeconds(30), token)
            .ConfigureAwait(false);
        return scriptHash + "\n" + versions;
    }

    internal Task<string> TrackAsync(string audio, string checkpoint, BeatSource source, CancellationToken token) =>
        RunAsync(source, ["--audio", WorkerPath(audio), "--checkpoint", WorkerPath(checkpoint)],
            1024 * 1024, TimeSpan.FromMinutes(10), token);

    private static string WorkerPath(string path) =>
        OperatingSystem.IsWindows() ? MusicWslConfiguration.ConvertWindowsPathToWsl(path) : path;

    private async Task<string> RunAsync(BeatSource source, string[] arguments, int outputLimit, TimeSpan timeout,
        CancellationToken token)
    {
        var start = _configuration.BuildBeatWorkerStartInfo(_script);
        start.ArgumentList.Add("--mode");
        start.ArgumentList.Add(BeatTrackingResult.SourceName(source));
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var output = new MemoryStream();
        await PetProcessRunner.RunAsync(start, Stream.Null, output, outputLimit, "Beat This! local",
            timeout, token).ConfigureAwait(false);
        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
    }
}
