using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class MusicEnvironmentCommandChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        using var output = new StringWriter();
        BeatSource? used = null;
        var result = await MusicEnvironmentCommand.RunAsync(["--check-environment"], (source, _) =>
        {
            used = source;
            return Task.FromResult<MusicEnvironmentCheck.Result[]>([new("FFmpeg", null)]);
        }, output, default);
        check(result == 0 && used == BeatSource.Direct && output.ToString().Contains("PASS: FFmpeg")
            && LastLine(output) == "Total de testes aprovados  1", "Environment CLI defaults to direct mode and exits zero on success");

        output.GetStringBuilder().Clear();
        result = await MusicEnvironmentCommand.RunAsync(["--check-environment", "hpss"], (source, _) =>
        {
            used = source;
            return Task.FromResult<MusicEnvironmentCheck.Result[]>(
                [new("Beat This!", "librosa ausente"), new("FFmpeg", null)]);
        }, output, default);
        check(result == 1 && used == BeatSource.Hpss && output.ToString().Contains("FAIL: Beat This! — librosa ausente")
            && output.ToString().Contains("PASS: FFmpeg") && LastLine(output) == "Total de testes aprovados  1",
            "Environment CLI reports each worker and exits nonzero on partial failure");

        output.GetStringBuilder().Clear();
        result = await MusicEnvironmentCommand.RunAsync(["--check-environment", "invalid"],
            (_, _) => throw new InvalidOperationException("Unexpected probe."), output, default);
        check(result == 1 && output.ToString().Contains("Uso:") && LastLine(output) == "Total de testes aprovados  0",
            "Environment CLI rejects invalid modes before running probes");

        output.GetStringBuilder().Clear();
        const string checkpoint = "model with spaces.ckpt";
        string? verified = null;
        result = await MusicEnvironmentCommand.RunAsync(["--check-environment", "--checkpoint", checkpoint],
            (_, _) => Task.FromResult<MusicEnvironmentCheck.Result[]>([new("FFmpeg", null)]), output, default,
            (path, _) =>
            {
                verified = path;
                return Task.FromResult(new BeatCheckpointReport(1, "cpu", "1.0", "2.0"));
            });
        check(result == 0 && verified == Path.GetFullPath(checkpoint)
            && output.ToString().Contains("Checkpoint carregado em CPU") && LastLine(output) == "Total de testes aprovados  2",
            "Environment CLI includes the optional local checkpoint in the total");

        output.GetStringBuilder().Clear();
        result = await MusicEnvironmentCommand.RunAsync(["--check-environment", "hpss", "--checkpoint", checkpoint],
            (_, _) => Task.FromResult<MusicEnvironmentCheck.Result[]>([new("FFmpeg", null)]), output, default,
            (_, _) => Task.FromException<BeatCheckpointReport>(new FileNotFoundException("Checkpoint ausente.")));
        check(result == 1 && output.ToString().Contains("PASS: FFmpeg")
            && output.ToString().Contains("FAIL: Checkpoint — Checkpoint ausente.")
            && LastLine(output) == "Total de testes aprovados  1",
            "A failed checkpoint leaves the other results visible and returns a nonzero exit code");

        output.GetStringBuilder().Clear();
        result = await MusicEnvironmentCommand.RunAsync(["--check-environment", "--checkpoint"],
            (_, _) => throw new InvalidOperationException("Unexpected probe."), output, default);
        check(result == 1 && output.ToString().Contains("Uso:") && LastLine(output) == "Total de testes aprovados  0",
            "The checkpoint option requires a path before running any probe");

        output.GetStringBuilder().Clear();
        var canceled = new CancellationToken(true);
        result = await MusicEnvironmentCommand.RunAsync(["--check-environment"],
            (_, token) => Task.FromCanceled<MusicEnvironmentCheck.Result[]>(token), output, canceled);
        check(result == 130 && output.ToString().Contains("cancelada") && LastLine(output) == "Total de testes aprovados  0",
            "Environment CLI reports cancellation and keeps the total on the last line");
    }

    private static string LastLine(StringWriter output) => output.ToString().TrimEnd().Split('\n')[^1].TrimEnd('\r');
}
