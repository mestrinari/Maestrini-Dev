namespace MaestriniDev.Services.MusicTutor;
internal sealed record MusicAnalysisStep(string Name,Func<CancellationToken,Task<string>> Run);
internal sealed record MusicAnalysisStepResult(string Name,bool Completed,string Message);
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
