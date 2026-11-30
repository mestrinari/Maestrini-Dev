using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class BeatWorkerDiagnosticChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var missingPackage = BeatThisWorker.DescribeEnvironmentFailure(
            "Beat This! local encerrou com código 1. Traceback (most recent call last):\r\n"
            + "  from beat_this.inference import Audio2Beats\r\nModuleNotFoundError: No module named 'beat_this'");
        check(missingPackage is not null && missingPackage.Contains("'beat_this'")
            && missingPackage.Contains("MAESTRINI_BEAT_THIS_PYTHON") && !missingPackage.Contains("Traceback"),
            "Beat This! reports the missing Python module and points to the configured interpreter");

        var missingDistribution = BeatThisWorker.DescribeEnvironmentFailure(
            "importlib.metadata.PackageNotFoundError: No package metadata was found for beat-this\r\n");
        check(missingDistribution is not null && missingDistribution.Contains("pacote Python 'beat-this'"),
            "Beat This! identifies a missing distribution while checking worker versions");

        var missingInterpreter = BeatThisWorker.DescribeEnvironmentFailure(
            "Beat This! local encerrou com código 1. <3>WSL (15315 - Relay) ERROR: CreateProcessCommon:881: "
            + "execvpe(/home/mestrinari/AI-LAB/venvs/audio-rhythm/bin/python) failed: No such file or directory");
        check(missingInterpreter is not null && missingInterpreter.Contains("MAESTRINI_BEAT_THIS_PYTHON")
            && missingInterpreter.Contains("distribuição") && !missingInterpreter.Contains("15315"),
            "A missing WSL interpreter produces an actionable diagnostic");

        check(BeatThisWorker.DescribeEnvironmentFailure("FileNotFoundError: checkpoint.ckpt: No such file or directory") is null
            && BeatThisWorker.DescribeEnvironmentFailure("ModuleNotFoundError: No module named '") is null,
            "Unknown and incomplete worker failures retain their original diagnostics");
    }
}
