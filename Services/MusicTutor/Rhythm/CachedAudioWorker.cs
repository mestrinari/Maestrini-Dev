using System.IO;
using System.Text;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class CachedAudioWorker(StageArtifactStore store, string scriptName, string stage, string provider,
    TimeSpan analysisTimeout)
{
    private readonly string _script = Path.Combine(AppContext.BaseDirectory, "Tools", "MusicAudio", scriptName);

    internal async Task<StageArtifact> AnalyzeAsync(StageArtifact audio, Action<string> validate, CancellationToken token)
    {
        var scriptHash = await StageArtifactStore.HashFileAsync(_script, token).ConfigureAwait(false);
        var versions = await RunAsync("--describe", [], 16 * 1024, TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
        var key = StageArtifactStore.StageKey(audio.Sha256, stage, "1", scriptHash,
            new Dictionary<string, string> { ["runtime"] = versions });
        return await store.GetOrCreateAsync(key, async (output, cancellation) =>
        {
            var path = OperatingSystem.IsWindows() ? MusicWslConfiguration.ConvertWindowsPathToWsl(audio.Path) : audio.Path;
            var json = await RunAsync("--audio", [path], 1024 * 1024, analysisTimeout, cancellation).ConfigureAwait(false);
            validate(json);
            await File.WriteAllTextAsync(output, json, cancellation).ConfigureAwait(false);
        }, token).ConfigureAwait(false);
    }

    private async Task<string> RunAsync(string option, string[] arguments, int limit, TimeSpan timeout,
        CancellationToken token)
    {
        var start = new MusicWslConfiguration().BuildBeatWorkerStartInfo(_script);
        start.ArgumentList.Add(option);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var output = new MemoryStream();
        await PetProcessRunner.RunAsync(start, Stream.Null, output, limit, $"{provider} ({option})",
            timeout, token, includeErrorDetail: true).ConfigureAwait(false);
        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
    }
}
