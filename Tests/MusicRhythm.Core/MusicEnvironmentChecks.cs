using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class MusicEnvironmentChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        var results = await MusicEnvironmentCheck.ProbeAsync([
            ("FFmpeg", _ => Task.CompletedTask),
            ("MSAF", _ => Task.FromException(new IOException("Dependência ausente."))),
            ("SciPy", _ => Task.CompletedTask)
        ], CancellationToken.None);
        check(results.Select(result => result.Name).SequenceEqual(["FFmpeg", "MSAF", "SciPy"])
            && results[0].Failure is null && results[1].Failure == "Dependência ausente." && results[2].Failure is null,
            "Environment checks report individual failures and continue to the next worker");

        using var cancel = new CancellationTokenSource();
        var nextRan = false;
        try
        {
            await MusicEnvironmentCheck.ProbeAsync([
                ("FFmpeg", _ => { cancel.Cancel(); return Task.CompletedTask; }),
                ("MSAF", _ => { nextRan = true; return Task.CompletedTask; })
            ], cancel.Token);
            throw new InvalidOperationException("Expected a canceled environment check.");
        }
        catch (OperationCanceledException)
        {
            check(!nextRan, "Canceling the environment check skips the remaining probes");
        }
    }
}
