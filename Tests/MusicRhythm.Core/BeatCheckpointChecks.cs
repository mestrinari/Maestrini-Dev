using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class BeatCheckpointChecks
{
    internal static void Run(string root, Action<bool, string> check)
    {
        var folder = Path.Combine(root, "checkpoint");
        var settings = new BeatCheckpointSettings(folder);
        check(settings.Resolve(null) is null && !BeatCheckpointSettings.IsAvailable("final0.ckpt"),
            "Checkpoint lookup requires an available absolute path and does not download a model");

        Directory.CreateDirectory(Path.GetDirectoryName(settings.DefaultPath)!);
        File.WriteAllText(settings.DefaultPath, "fixture");
        check(settings.Resolve(null) == settings.DefaultPath,
            "The default final0 checkpoint is discovered in the Panda model folder");

        var selected = Path.Combine(folder, "selecionado.CKPT");
        File.WriteAllText(selected, "fixture");
        settings.Save(selected);
        check(new BeatCheckpointSettings(folder).Resolve(null) == selected
            && !Directory.EnumerateFiles(folder, "*.tmp").Any(),
            "A manual checkpoint choice survives a new window without leaving a staging file");

        var configured = Path.Combine(folder, "configured.ckpt");
        check(settings.Resolve(configured) == configured && !BeatCheckpointSettings.IsAvailable(configured),
            "An explicit environment override remains visible even if the file is missing");

        File.Delete(selected);
        check(settings.Resolve(null) == settings.DefaultPath,
            "A removed saved checkpoint falls back to the available default model");
        File.Delete(settings.DefaultPath);
        check(settings.Resolve(null) == selected && !BeatCheckpointSettings.IsAvailable(selected),
            "A removed checkpoint remains identifiable when no default is available");
        var report = BeatCheckpointReport.Parse(
            """{"schemaVersion":1,"device":"cpu","beatThisVersion":"1.1","torchVersion":"2.8+cpu"}""");
        check(report is { Device: "cpu", BeatThisVersion: "1.1", TorchVersion: "2.8+cpu" },
            "The checkpoint diagnostic reports CPU, Beat This! and PyTorch");
        try
        {
            BeatCheckpointReport.Parse(
                """{"schemaVersion":1,"device":"cuda","beatThisVersion":"1.1","torchVersion":"2.8"}""");
            throw new InvalidOperationException("A non-CPU checkpoint diagnostic was accepted.");
        }
        catch (InvalidDataException)
        {
            check(true, "Non-CPU checkpoint diagnostics are rejected");
        }
    }
}
