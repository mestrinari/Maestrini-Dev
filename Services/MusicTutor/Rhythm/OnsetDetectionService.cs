using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class OnsetDetectionService(StageArtifactStore store)
{
    private readonly CachedAudioWorker _worker = new(store, "detect_onsets.py", "scipy-onsets",
        "detecção local de transientes", TimeSpan.FromMinutes(2));
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Result(int SchemaVersion, double DurationSeconds, double[] Onsets);

    internal Task<StageArtifact> DetectAsync(StageArtifact audio, CancellationToken token) =>
        DetectAsync(audio, null, token);

    internal Task<StageArtifact> DetectAsync(StageArtifact audio, OnsetParameters? parameters, CancellationToken token) =>
        _worker.AnalyzeAsync(audio, json => Parse(json),
            parameters is { IsDefault: false } ? parameters.ToCanonicalJson() : null, token);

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
}
