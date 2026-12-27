using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class BeatWorkerDiagnosticChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var missingPackage = MusicPythonWorker.DescribeEnvironmentFailure(
            "Beat This! local encerrou com código 1. Traceback (most recent call last):\r\n"
            + "  from beat_this.inference import Audio2Beats\r\nModuleNotFoundError: No module named 'beat_this'");
        check(missingPackage is not null && missingPackage.Contains("'beat_this'")
            && missingPackage.Contains("MAESTRINI_BEAT_THIS_PYTHON") && !missingPackage.Contains("Traceback"),
            "Beat This! reports the missing Python module and points to the configured interpreter");

        var missingDistribution = MusicPythonWorker.DescribeEnvironmentFailure(
            "importlib.metadata.PackageNotFoundError: No package metadata was found for beat-this\r\n");
        check(missingDistribution is not null && missingDistribution.Contains("pacote Python 'beat-this'"),
            "Beat This! identifies a missing distribution while checking worker versions");

        var missingInterpreter = MusicPythonWorker.DescribeEnvironmentFailure(
            "Beat This! local encerrou com código 1. <3>WSL (15315 - Relay) ERROR: CreateProcessCommon:881: "
            + "execvpe(/home/mestrinari/AI-LAB/venvs/audio-rhythm/bin/python) failed: No such file or directory");
        check(missingInterpreter is not null && missingInterpreter.Contains("MAESTRINI_BEAT_THIS_PYTHON")
            && missingInterpreter.Contains("distribuição") && !missingInterpreter.Contains("15315"),
            "A missing WSL interpreter produces an actionable diagnostic");

        foreach (var dependency in new[] { "scipy", "ruptures", "pyloudnorm", "msaf" })
        {
            var details = MusicPythonWorker.DescribeEnvironmentFailure(
                $"ModuleNotFoundError: No module named '{dependency}'");
            check(details is not null && details.Contains($"'{dependency}'"),
                $"The shared audio worker diagnostic identifies missing {dependency}");
        }

        var declared = MusicPythonWorker.DescribeEnvironmentFailure(
            "medição local (--describe) encerrou com código 1. Dependências ausentes: soundfile, pyloudnorm. Python: /usr/bin/python3");
        check(declared is not null && declared.StartsWith("Dependências ausentes: soundfile, pyloudnorm.")
            && declared.Contains("/usr/bin/python3") && declared.Contains("MAESTRINI_BEAT_THIS_PYTHON"),
            "A worker dependency list preserves the module names and actual Python path");

        check(MusicPythonWorker.DescribeEnvironmentFailure("FileNotFoundError: checkpoint.ckpt: No such file or directory") is null
            && MusicPythonWorker.DescribeEnvironmentFailure("ModuleNotFoundError: No module named '") is null,
            "Unknown and incomplete worker failures retain their original diagnostics");
    }
}
