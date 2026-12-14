using System.IO;
using System.Text;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class CachedAudioWorker(StageArtifactStore store, string scriptName, string stage, string provider,
    TimeSpan analysisTimeout)
{
    private readonly string _script = Path.Combine(AppContext.BaseDirectory, "Tools", "MusicAudio", scriptName);

    internal Task<StageArtifact> AnalyzeAsync(StageArtifact audio, Action<string> validate, CancellationToken token) =>
        AnalyzeAsync(audio, validate, null, token);

    internal async Task<StageArtifact> AnalyzeAsync(StageArtifact audio, Action<string> validate, string? configJson, CancellationToken token)
    {
        var scriptHash = await StageArtifactStore.HashFileAsync(_script, token).ConfigureAwait(false);
        var versions = await RunAsync("--describe", [], 16 * 1024, TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
        var parameters = new Dictionary<string, string> { ["runtime"] = versions };
        if (!string.IsNullOrEmpty(configJson))
            parameters["config"] = configJson;
        var key = StageArtifactStore.StageKey(audio.Sha256, stage, "1", scriptHash, parameters);
        return await store.GetOrCreateAsync(key, async (output, cancellation) =>
        {
            var path = OperatingSystem.IsWindows() ? MusicWslConfiguration.ConvertWindowsPathToWsl(audio.Path) : audio.Path;
            var args = string.IsNullOrEmpty(configJson) ? new[] { path } : new[] { path, "--config-json", configJson };
            var json = await RunAsync("--audio", args, 4 * 1024 * 1024, analysisTimeout, cancellation).ConfigureAwait(false);
            validate(json);
            await File.WriteAllTextAsync(output, json, cancellation).ConfigureAwait(false);
        }, token, validateCached: async (cachedPath, cancellation) =>
        {
            try
            {
                var cachedJson = await File.ReadAllTextAsync(cachedPath, cancellation).ConfigureAwait(false);
                validate(cachedJson);
                return true;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                return false;
            }
        }).ConfigureAwait(false);
    }

    private async Task<string> RunAsync(string option, string[] arguments, int limit, TimeSpan timeout,
        CancellationToken token)
    {
        var start = new MusicWslConfiguration().BuildBeatWorkerStartInfo(_script);
        start.ArgumentList.Add(option);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var output = new MemoryStream();
        await MusicPythonWorker.RunAsync(start, Stream.Null, output, limit, $"{provider} ({option})",
            timeout, token, inference: option == "--audio").ConfigureAwait(false);
        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
    }
}
