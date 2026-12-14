using System.Diagnostics;
using System.IO;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class MusicPythonWorker
{
    internal static async Task RunAsync(ProcessStartInfo start, Stream input, Stream output,
        int outputLimit, string provider, TimeSpan timeout, CancellationToken token, bool inference = true)
    {
        try
        {
            var execution = inference
                ? PetProcessRunner.RunInferenceAsync(start, input, output, outputLimit, provider, timeout, token, includeErrorDetail: true, retainErrorTailOnly: true)
                : PetProcessRunner.RunAsync(start, input, output, outputLimit, provider, timeout, token, includeErrorDetail: true, retainErrorTailOnly: true);
            await execution.ConfigureAwait(false);
        }
        catch (PetProcessExitException error)
        {
            var diagnosis = DescribeEnvironmentFailure(error.Message);
            if (diagnosis is null) throw;
            throw new IOException($"{provider} encerrou com código {error.ExitCode}. {diagnosis}", error);
        }
    }

    internal static string? DescribeEnvironmentFailure(string message)
    {
        foreach (var line in message.Split('\n'))
        {
            if (line.Contains("WSL", StringComparison.Ordinal)
                && line.Contains("execvpe(", StringComparison.Ordinal)
                && line.Contains("No such file or directory", StringComparison.Ordinal))
                return "O WSL não conseguiu iniciar o Python da análise musical. Confira MAESTRINI_BEAT_THIS_PYTHON "
                    + "e se o executável existe na distribuição e no usuário WSL configurados.";

            const string declaredMissing = "Dependências ausentes: ";
            var declared = line.IndexOf(declaredMissing, StringComparison.Ordinal);
            if (declared >= 0)
                return $"{line[declared..].Trim().TrimEnd('.')}. {DependencyHint}";

            const string missingModule = "ModuleNotFoundError: No module named '";
            var marker = line.IndexOf(missingModule, StringComparison.Ordinal);
            if (marker < 0)
            {
                const string missingDistribution = "PackageNotFoundError: No package metadata was found for ";
                var distribution = line.IndexOf(missingDistribution, StringComparison.Ordinal);
                if (distribution < 0) continue;

                var package = line[(distribution + missingDistribution.Length)..].Trim();
                if (package.Length is > 0 and <= 100
                    && package.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-'))
                    return MissingDependency("pacote", package);

                continue;
            }

            var start = marker + missingModule.Length;
            var end = line.IndexOf('\'', start);
            if (end <= start) continue;

            var module = line[start..end];
            if (module.Length <= 100 && module.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.'))
                return MissingDependency("módulo", module);
        }

        return null;
    }

    private const string DependencyHint =
        "Instale as dependências no mesmo Python usado pelo Panda (MAESTRINI_BEAT_THIS_PYTHON).";

    private static string MissingDependency(string kind, string name) =>
        $"O {kind} Python '{name}' está ausente no ambiente da análise musical. "
        + DependencyHint;
}
