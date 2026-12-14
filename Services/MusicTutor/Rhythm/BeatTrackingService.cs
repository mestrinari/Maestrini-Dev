using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal enum BeatSource { Direct, Hpss }

internal sealed record BeatTrackingResult(int SchemaVersion, string Source, double DurationSeconds,
    double[] Beats, double[] Downbeats)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static BeatTrackingResult Parse(string json, BeatSource source)
    {
        var result = JsonSerializer.Deserialize<BeatTrackingResult>(json, Options);
        if (result is null || result.Source != SourceName(source))
            throw new InvalidDataException("Resultado de batidas inválido ou incompatível.");
        result.Validate();
        return result;
    }

    internal void Validate()
    {
        if (SchemaVersion != 1 || Source is not ("direct" or "hpss")
            || !double.IsFinite(DurationSeconds) || DurationSeconds <= 0
            || !ValidTimes(Beats, DurationSeconds) || !ValidTimes(Downbeats, DurationSeconds)
            || Downbeats.Except(Beats).Any())
            throw new InvalidDataException("Resultado de batidas inválido ou incompatível.");
    }

    internal static string SourceName(BeatSource source) => source switch
    {
        BeatSource.Direct => "direct",
        BeatSource.Hpss => "hpss",
        _ => throw new ArgumentOutOfRangeException(nameof(source))
    };

    private static bool ValidTimes(double[]? times, double duration)
    {
        if (times is null) return false;
        var previous = -1d;
        foreach (var time in times)
        {
            if (!double.IsFinite(time) || time < 0 || time >= duration || time <= previous) return false;
            previous = time;
        }
        return true;
    }
}

internal sealed class BeatTrackingService(StageArtifactStore store, BeatThisWorker worker)
{
    internal Task<(BeatTrackingResult Result, bool CacheHit)> TrackAsync(StageArtifact audio, string checkpoint,
        BeatSource source, CancellationToken token = default) =>
        TrackAsync(audio, checkpoint, source, null, token);

    internal Task<(BeatTrackingResult Result, bool CacheHit)> TrackAsync(StageArtifact audio, string checkpoint,
        BeatSource source, BeatThisParameters? parameters, CancellationToken token = default) =>
        TrackAsync(audio, checkpoint, source, worker.GetIdentityAsync,
            (a, c, s, t) => worker.TrackAsync(a, c, s, parameters, t), parameters, token);

    internal Task<(BeatTrackingResult Result, bool CacheHit)> TrackAsync(StageArtifact audio, string checkpoint,
        BeatSource source, Func<BeatSource, CancellationToken, Task<string>> getWorkerIdentity,
        Func<string, string, BeatSource, CancellationToken, Task<string>> run, CancellationToken token) =>
        TrackAsync(audio, checkpoint, source, getWorkerIdentity, run, null, token);

    internal async Task<(BeatTrackingResult Result, bool CacheHit)> TrackAsync(StageArtifact audio, string checkpoint,
        BeatSource source, Func<BeatSource, CancellationToken, Task<string>> getWorkerIdentity,
        Func<string, string, BeatSource, CancellationToken, Task<string>> run, BeatThisParameters? parameters, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var mode = BeatTrackingResult.SourceName(source);
        checkpoint = Path.GetFullPath(checkpoint);
        var weights = await StageArtifactStore.HashFileAsync(checkpoint, token).ConfigureAwait(false);
        var workerIdentity = await getWorkerIdentity(source, token).ConfigureAwait(false);
        var keyParameters = new Dictionary<string, string> { ["source"] = mode, ["worker"] = workerIdentity };
        if (parameters is { IsDefault: false })
            keyParameters["config"] = parameters.ToCanonicalJson();
        var key = StageArtifactStore.StageKey(audio.Sha256, "beat-this", "1", weights, keyParameters);
        var artifact = await store.GetOrCreateAsync(key, async (output, cancellation) =>
        {
            var json = await run(audio.Path, checkpoint, source, cancellation).ConfigureAwait(false);
            BeatTrackingResult.Parse(json, source);
            if (weights != await StageArtifactStore.HashFileAsync(checkpoint, cancellation).ConfigureAwait(false))
                throw new IOException("O checkpoint mudou durante a detecção de batidas.");
            await File.WriteAllTextAsync(output, json, cancellation).ConfigureAwait(false);
        }, token, validateCached: async (cachedPath, cancellation) =>
        {
            try
            {
                var json = await File.ReadAllTextAsync(cachedPath, cancellation).ConfigureAwait(false);
                BeatTrackingResult.Parse(json, source);
                return true;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                return false;
            }
        }).ConfigureAwait(false);

        var cachedJson = await File.ReadAllTextAsync(artifact.Path, token).ConfigureAwait(false);
        return (BeatTrackingResult.Parse(cachedJson, source), artifact.CacheHit);
    }
}
