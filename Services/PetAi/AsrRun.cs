using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services.PetAi;

internal sealed record AsrWorkerResult(
    string? Transcript, JsonElement? EffectiveConfiguration, JsonElement? Runtime,
    string? AudioSha256, string? ModelSha256, string? ModelRevision, double? AudioSeconds,
    string? ErrorCode = null);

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

    internal async Task<T> ExecuteAsync<T>(Func<AsrRun, Task<T>> execute)
    {
        var id = Guid.NewGuid();
        var startedAtUtc = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var status = "Completed";
        try
        {
            return await execute(this).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            status = "Cancelled";
            throw;
        }
        catch (TimeoutException)
        {
            status = "TimedOut";
            throw;
        }
        catch (Exception error)
        {
            status = "Failed";
            ErrorCode ??= error.GetType().Name;
            throw;
        }
        finally
        {
            var record = new
            {
                schemaVersion = 1, executionId = id, source = "application", engine, model,
                startedAtUtc, elapsedMs = stopwatch.Elapsed.TotalMilliseconds, status,
                errorCode = Observation?.ErrorCode ?? ErrorCode,
                profileSource = ProfileSource, requestedConfiguration = Profile,
                effectiveConfiguration = Observation?.EffectiveConfiguration, runtime = Observation?.Runtime,
                audioSha256 = Observation?.AudioSha256 ?? AudioSha256, modelSha256 = Observation?.ModelSha256,
                modelRevision = Observation?.ModelRevision, audioSeconds = Observation?.AudioSeconds
            };
            var root = directory ?? DefaultDirectory;
            var temporary = Path.Combine(root, $".{id:N}.tmp");
            try
            {
                Directory.CreateDirectory(root);
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    await JsonSerializer.SerializeAsync(output, record, AsrProfile.JsonOptions).ConfigureAwait(false);
                File.Move(temporary, Path.Combine(root, $"{id:N}.json"));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning("Panda ASR: falha ao gravar execução {0} ({1}).", id, error.GetType().Name);
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
