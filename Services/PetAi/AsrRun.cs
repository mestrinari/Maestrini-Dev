using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services.PetAi;

internal sealed record AsrWorkerResult(
    string? Transcript, JsonElement? EffectiveConfiguration, JsonElement? Runtime,
    string? AudioSha256, string? ModelSha256, string? ModelRevision, double? AudioSeconds,
    string? ErrorCode = null,
    InferenceMetrics? Metrics = null, string? Stage = null);

internal sealed class AsrRun(string engine, string model, string? directory = null)
{
    internal static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "PetAi", "AsrRuns");

    internal AsrProfile? Profile { get; private set; }
    internal string? ProfileSource { get; private set; }
    internal AsrWorkerResult? Observation { get; set; }
    internal string? AudioSha256 { get; set; }
    internal string? ErrorCode { get; set; }

    internal AsrProfile ResolveProfile()
    {
        var resolved = AsrProfile.Resolve();
        Profile = resolved.Profile;
        ProfileSource = resolved.Source;
        return resolved.Profile;
    }

    internal Task<T> ExecuteAsync<T>(Func<AsrRun, Task<T>> execute, CancellationToken token = default) =>
        new InferenceRun(engine, "transcription", model, directory ?? DefaultDirectory).ExecuteAsync(async run =>
        {
            try { return await execute(this).ConfigureAwait(false); }
            finally
            {
                run.ErrorCode = Observation?.ErrorCode ?? ErrorCode ?? run.ErrorCode;
                if (Observation?.Stage is { } stage)
                    run.Stage = stage;
                var metrics = run.Metrics;
                if (Observation?.Metrics is { } observed)
                {
                    metrics.RuntimeStartupMs = observed.RuntimeStartupMs;
                    metrics.ModelLoadMs = observed.ModelLoadMs;
                    metrics.InferenceMs = observed.InferenceMs;
                    metrics.WorkerCpuMs = observed.WorkerCpuMs;
                    metrics.WorkerPeakRssBytes = observed.WorkerPeakRssBytes;
                    metrics.WorkerAvailableMemoryBytes = observed.WorkerAvailableMemoryBytes;
                    metrics.Segments = observed.Segments;
                }
                metrics.AudioSeconds = Observation?.AudioSeconds;
                run.Details["profileSource"] = ProfileSource;
                run.Details["requestedConfiguration"] = Profile;
                run.Details["effectiveConfiguration"] = Observation?.EffectiveConfiguration;
                run.Details["runtime"] = Observation?.Runtime;
                run.Details["audioSha256"] = Observation?.AudioSha256 ?? AudioSha256;
                run.Details["modelSha256"] = Observation?.ModelSha256;
                run.Details["modelRevision"] = Observation?.ModelRevision;
                run.Details["audioSeconds"] = Observation?.AudioSeconds;
            }
        }, token);
}
