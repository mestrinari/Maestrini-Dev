using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed record AudioLoudness(int SchemaVersion, double DurationSeconds, double? IntegratedLufs, double? SamplePeakDbfs)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static AudioLoudness Parse(string json)
    {
        var result = JsonSerializer.Deserialize<AudioLoudness>(json, JsonOptions);
        if (result is null || result.SchemaVersion != 1 || !double.IsFinite(result.DurationSeconds) || result.DurationSeconds <= 0
            || result.SamplePeakDbfs is double peak && (!double.IsFinite(peak) || peak > 0)
            || result.IntegratedLufs is double lufs && (!double.IsFinite(lufs)
                || result.DurationSeconds < 0.4 || result.SamplePeakDbfs is null))
            throw new InvalidDataException("Medição de loudness inválida.");

        return result;
    }
}

internal sealed class LoudnessService(StageArtifactStore store)
{
    private readonly CachedAudioWorker _worker = new(store, "measure_loudness.py", "pyloudnorm",
        "medição local de loudness", TimeSpan.FromMinutes(3));

    internal async Task<(AudioLoudness Measurement, bool Cached)> MeasureAsync(StageArtifact audio, CancellationToken token)
    {
        var artifact = await _worker.AnalyzeAsync(audio, json => AudioLoudness.Parse(json), token).ConfigureAwait(false);
        var json = await File.ReadAllTextAsync(artifact.Path, token).ConfigureAwait(false);
        return (AudioLoudness.Parse(json), artifact.CacheHit);
    }
}
