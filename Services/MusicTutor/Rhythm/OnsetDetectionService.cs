using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class OnsetDetectionService(StageArtifactStore store)
{
    private readonly string _script = Path.Combine(AppContext.BaseDirectory, "Tools", "MusicAudio", "detect_onsets.py");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Result(int SchemaVersion, double DurationSeconds, double[] Onsets);

    internal async Task<StageArtifact> DetectAsync(StageArtifact audio, CancellationToken token)
    {
        var scriptHash = await StageArtifactStore.HashFileAsync(_script, token).ConfigureAwait(false);
        var versions = await RunAsync("--describe", [], 16 * 1024, TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
        var key = StageArtifactStore.StageKey(audio.Sha256, "scipy-onsets", "1", scriptHash,
            new Dictionary<string, string> { ["runtime"] = versions });
        return await store.GetOrCreateAsync(key, async (output, cancellation) =>
        {
            var path = OperatingSystem.IsWindows() ? MusicWslConfiguration.ConvertWindowsPathToWsl(audio.Path) : audio.Path;
            var json = await RunAsync("--audio", [path], 1024 * 1024, TimeSpan.FromMinutes(2), cancellation).ConfigureAwait(false);
            Parse(json);
            await File.WriteAllTextAsync(output, json, cancellation).ConfigureAwait(false);
        }, token).ConfigureAwait(false);
    }

    internal static double[] Parse(string json)
    {
        var result = JsonSerializer.Deserialize<Result>(json, JsonOptions);
        if (result is null || result.SchemaVersion != 1 || !double.IsFinite(result.DurationSeconds)
            || result.DurationSeconds <= 0 || result.Onsets is null)
            throw new InvalidDataException("Resultado de transientes inválido.");

        var previous = -1d;
        foreach (var time in result.Onsets)
        {
            if (!double.IsFinite(time) || time < 0 || time <= previous || time >= result.DurationSeconds)
                throw new InvalidDataException("Transientes fora de ordem ou da duração do áudio.");
            previous = time;
        }
        return result.Onsets;
    }

    private async Task<string> RunAsync(string option, string[] arguments, int limit, TimeSpan timeout,
        CancellationToken token)
    {
        var start = new MusicWslConfiguration().BuildBeatWorkerStartInfo(_script);
        start.ArgumentList.Add(option);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var output = new MemoryStream();
        await PetProcessRunner.RunAsync(start, Stream.Null, output, limit, $"detecção local de transientes ({option})",
            timeout, token, includeErrorDetail: true).ConfigureAwait(false);
        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
    }
}
