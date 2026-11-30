using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class MusicEnvironmentCommand
{
    internal static async Task<int> RunAsync(string[] args,
        Func<BeatSource, CancellationToken, Task<MusicEnvironmentCheck.Result[]>> probe,
        TextWriter output, CancellationToken token)
    {
        var passed = 0;
        var exitCode = 0;
        try
        {
            var source = args switch
            {
                ["--check-environment"] or ["--check-environment", "direct"] => BeatSource.Direct,
                ["--check-environment", "hpss"] => BeatSource.Hpss,
                _ => throw new ArgumentException("Uso: --check-environment [direct|hpss]")
            };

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
