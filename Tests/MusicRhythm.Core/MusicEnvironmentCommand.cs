using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class MusicEnvironmentCommand
{
    internal static async Task<int> RunAsync(string[] args,
        Func<BeatSource, CancellationToken, Task<MusicEnvironmentCheck.Result[]>> probe,
        TextWriter output, CancellationToken token,
        Func<string, CancellationToken, Task<BeatCheckpointReport>>? verifyCheckpoint = null)
    {
        var passed = 0;
        var exitCode = 0;
        try
        {
            var (source, checkpoint) = args switch
            {
                ["--check-environment"] or ["--check-environment", "direct"] => (BeatSource.Direct, (string?)null),
                ["--check-environment", "hpss"] => (BeatSource.Hpss, null),
                ["--check-environment", "--checkpoint", var path] => (BeatSource.Direct, path),
                ["--check-environment", "direct", "--checkpoint", var path] => (BeatSource.Direct, path),
                ["--check-environment", "hpss", "--checkpoint", var path] => (BeatSource.Hpss, path),
                _ => throw new ArgumentException("Uso: --check-environment [direct|hpss] [--checkpoint <arquivo.ckpt>]")
            };

            if (checkpoint is not null)
                checkpoint = Path.GetFullPath(checkpoint);

            foreach (var result in await probe(source, token))
            {
                if (result.Failure is null)
                {
                    output.WriteLine($"PASS: {result.Name} disponível");
                    passed++;
                }
                else
                {
                    output.WriteLine($"FAIL: {result.Name} — {result.Failure}");
                    exitCode = 1;
                }
            }

            if (checkpoint is not null)
            {
                verifyCheckpoint ??= new BeatThisWorker().CheckCheckpointAsync;
                try
                {
                    var report = await verifyCheckpoint(checkpoint, token);
                    output.WriteLine($"PASS: Checkpoint carregado em CPU · Beat This! {report.BeatThisVersion} · PyTorch {report.TorchVersion}");
                    passed++;
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    output.WriteLine($"FAIL: Checkpoint — {error.Message}");
                    exitCode = 1;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            output.WriteLine("Verificação do ambiente cancelada.");
            exitCode = 130;
        }
        catch (Exception error)
        {
            output.WriteLine($"FAIL: {error.Message}");
            exitCode = 1;
        }

        output.WriteLine($"Total de testes aprovados  {passed}");
        return exitCode;
    }
}
