using System.Diagnostics;

namespace MaestriniDev.Services.MusicTutor;
internal sealed record MusicAnalysisStep(string Name,Func<CancellationToken,Task<string>> Run);
internal sealed record MusicAnalysisStepResult(string Name,bool Completed,string Message);
internal enum KaraokeOperationState { Queued, Executing, Validating, Completed, SkippedExisting, Partial, Failed, Canceled, DiscardedByContextChange }
internal sealed record KaraokeOperationTelemetry(
    string OperationId,
    string SessionId,
    string StageName,
    string? TrackId,
    int DocumentGeneration,
    string? InputSha256,
    string EngineIdentity,
    string ParametersSummary,
    KaraokeOperationState FinalState,
    DateTimeOffset StartedAtUtc,
    double ElapsedMs,
    long WorkingSetBytes,
    int EventCount,
    int WarningCount,
    string Detail);

internal sealed class KaraokeOperationTracker(string? sessionId = null, int maxHistory = 128)
{
    private readonly object _sync = new();
    private readonly List<KaraokeOperationTelemetry> _history = [];
    private readonly int _maxHistory = Math.Max(8, maxHistory);
    internal string SessionId { get; } = string.IsNullOrWhiteSpace(sessionId) ? Guid.NewGuid().ToString("N")[..12] : sessionId;

    internal IReadOnlyList<KaraokeOperationTelemetry> GetHistory()
    {
        lock (_sync) return _history.ToArray();
    }

    internal void Record(KaraokeOperationTelemetry entry)
    {
        var safeDetail = string.IsNullOrEmpty(entry.Detail)
            ? ""
            : entry.Detail.Length <= 240 ? entry.Detail : entry.Detail[..240];
        var sanitized = entry with { Detail = safeDetail };
        lock (_sync)
        {
            _history.Add(sanitized);
            while (_history.Count > _maxHistory)
                _history.RemoveAt(0);
        }
    }

    internal async Task<T> RunAsync<T>(
        string stageName,
        int generation,
        Func<int> currentGeneration,
        Func<bool> isClosed,
        string? trackId,
        string engineIdentity,
        string parametersSummary,
        Func<CancellationToken, Task<(T Value, KaraokeOperationState State, string? InputSha256, int EventCount, int WarningCount, string Detail)>> work,
        CancellationToken token)
    {
        var opId = Guid.NewGuid().ToString("N")[..12];
        var startedAt = DateTimeOffset.UtcNow;
        var sw = Stopwatch.StartNew();

        KaraokeOperationTelemetry MakeEntry(KaraokeOperationState state, string? sha, int events, int warnings, string detail) =>
            new(opId, SessionId, stageName, trackId, generation, sha, engineIdentity, parametersSummary,
                state, startedAt, Math.Round(sw.Elapsed.TotalMilliseconds, 2), Environment.WorkingSet, events, warnings, detail);

        if (token.IsCancellationRequested)
        {
            Record(MakeEntry(KaraokeOperationState.Canceled, null, 0, 0, "Cancelada antes de iniciar."));
            throw new OperationCanceledException(token);
        }
        if (isClosed() || generation != currentGeneration())
        {
            Record(MakeEntry(KaraokeOperationState.DiscardedByContextChange, null, 0, 0, "Contexto/sessão alterados antes de iniciar."));
            throw new OperationCanceledException(token);
        }

        var recorded = false;
        try
        {
            var outcome = await work(token).ConfigureAwait(false);
            if (isClosed() || generation != currentGeneration())
            {
                Record(MakeEntry(KaraokeOperationState.DiscardedByContextChange, outcome.InputSha256, outcome.EventCount, outcome.WarningCount, "Resultado descartado por mudança de sessão/contexto."));
                recorded = true;
                throw new OperationCanceledException(token);
            }
            Record(MakeEntry(outcome.State, outcome.InputSha256, outcome.EventCount, outcome.WarningCount, outcome.Detail));
            recorded = true;
            return outcome.Value;
        }
        catch (OperationCanceledException)
        {
            if (!recorded)
            {
                var state = isClosed() || generation != currentGeneration()
                    ? KaraokeOperationState.DiscardedByContextChange
                    : KaraokeOperationState.Canceled;
                Record(MakeEntry(state, null, 0, 0, state == KaraokeOperationState.DiscardedByContextChange ? "Operação descartada por mudança de contexto." : "Operação cancelada."));
            }
            throw;
        }
        catch (Exception error)
        {
            Record(MakeEntry(KaraokeOperationState.Failed, null, 0, 0, error.Message));
            throw;
        }
    }
}

internal static class MusicAnalysisSequence
{
    internal static async Task<IReadOnlyList<MusicAnalysisStepResult>> RunAsync(IReadOnlyList<MusicAnalysisStep> steps,
        IProgress<string>? progress,CancellationToken token)
    {
        var results=new List<MusicAnalysisStepResult>();
        for(var i=0;i<steps.Count;i++)
        {
            token.ThrowIfCancellationRequested();var step=steps[i];progress?.Report($"{i+1}/{steps.Count} · {step.Name}");
            try {var message=await step.Run(token);token.ThrowIfCancellationRequested();results.Add(new(step.Name,true,message));}
            catch(OperationCanceledException){throw;}
            catch(Exception error){results.Add(new(step.Name,false,error.Message));}
            var last=results[^1];progress?.Report($"{i+1}/{steps.Count} · {last.Name}: {(last.Completed?"concluído":"falhou")} · {last.Message}");
        }
        return results;
    }
}
