using System.Text.Json;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.PetAi;
using NAudio.Wave;

internal static class GuidedGuitarChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        using var inconclusive = JsonDocument.Parse("""{"references":null}""");
        check(GuidedGuitarSeparation.ParseSuggestion(inconclusive.RootElement, 6) is null,
            "Guided guitar suggestions can report an inconclusive result");
        using var valid = JsonDocument.Parse("""{"references":[0.25,1.5,3.25,4.5]}""");
        var references = GuidedGuitarSeparation.ParseSuggestion(valid.RootElement, 6)!;
        check(references.A.Start == 0.25 && references.B.End == 4.5,
            "Guided guitar keeps the exact bounds of suggested reference regions");
        Reject("""{"references":[0,2,1,3]}""");
        Reject("""{"references":[0,2,5,7]}""");
        Reject("""{"references":[0,0.2,3,4]}""");
        check(true, "Guided guitar rejects overlapping, out-of-bounds and undersized references");

        var settings = new Dictionary<string, string>
        {
            ["MAESTRINI_BANQUET_REPO"] = "/home/test/model repos/query-bandit",
            ["MAESTRINI_BANQUET_CHECKPOINT"] = "/mnt/d/Modelos locais/ev-pre-aug.ckpt",
            ["MAESTRINI_BANQUET_PYTHON"] = "/home/test/audio-banquet/bin/python"
        };
        var process = new MusicWslConfiguration(key => settings.GetValueOrDefault(key))
            .BuildBanquetWorkerStartInfo(OperatingSystem.IsWindows() ? @"D:\Panda\separate_guitar_banquet.py" : "/tmp/separate_guitar_banquet.py");
        check(process.ArgumentList.TakeLast(4).SequenceEqual(new[] { "--repo", settings["MAESTRINI_BANQUET_REPO"],
                "--checkpoint", settings["MAESTRINI_BANQUET_CHECKPOINT"] })
            && (OperatingSystem.IsWindows() ? process.ArgumentList.Contains(settings["MAESTRINI_BANQUET_PYTHON"])
                : process.FileName == settings["MAESTRINI_BANQUET_PYTHON"]),
            "BANQUET uses its own Python and preserves spaces in explicit local repository and weights paths");

        new GuidedGuitarSeparation.BanquetPreview(4, 20).Validate(5);
        try
        {
            new GuidedGuitarSeparation.BanquetPreview(0, 31).Validate(60);
            throw new InvalidOperationException("Expected an oversized BANQUET preview to be rejected.");
        }
        catch (FormatException)
        {
            check(true, "BANQUET previews are bounded to protect CPU and memory");
        }

        if (Environment.GetEnvironmentVariable("PANDA_TEST_GUIDED_GUITAR_WORKER") != "1") return;
        var folder = Directory.CreateTempSubdirectory("panda-guided-guitars-");
        try
        {
            var path = Path.Combine(folder.FullName, "guitar stereo.wav");
            const int rate = 16000;
            using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(rate, 2)))
            {
                var block = new float[rate * 2];
                for (var second = 0; second < 6; second++)
                {
                    for (var frame = 0; frame < rate; frame++)
                    {
                        var a = second is < 2 or >= 4 ? 0.2f * MathF.Sin(2 * MathF.PI * 250 * frame / rate) : 0;
                        var b = second >= 2 ? 0.2f * MathF.Sin(2 * MathF.PI * 1750 * frame / rate) : 0;
                        block[frame * 2] = a + b * 0.4f;
                        block[frame * 2 + 1] = a * 0.4f + b;
                    }
                    writer.WriteSamples(block, 0, block.Length);
                }
            }

            var stems = await GuidedGuitarSeparation.SeparateAsync(path,
                new(new(0.25, 1.75), new(2.25, 3.75)), default,
                mask: new GuidedGuitarSeparation.MaskSettings(12, 0.4, 1.8));
            check(stems.Length == 2 && stems.All(stem => File.Exists(stem.WindowsPath)
                && StereoGuitarSeparation.IsCandidate(stem.Name) && stem.Name.Contains("12/0.4/1.8")) && !folder.EnumerateDirectories("*.tmp").Any(),
                "The real guided worker publishes two validated WAV candidates through the C# adapter");
            try
            {
                await GuidedGuitarSeparation.SeparateAsync(path, new(new(0.25, 0.75), new(1.25, 1.75)), default);
                throw new InvalidOperationException("Expected identical references to be rejected.");
            }
            catch (PetProcessExitException)
            {
                check(folder.GetDirectories().Length == 1,
                    "A failed worker removes staging and preserves existing guitar candidates");
            }

            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            try
            {
                await GuidedGuitarSeparation.SeparateAsync(path, references, canceled.Token);
                throw new InvalidOperationException("Expected canceled publication.");
            }
            catch (OperationCanceledException)
            {
                check(folder.GetDirectories().Length == 1, "Canceling guided separation publishes no additional candidates");
            }
        }
        finally { folder.Delete(recursive: true); }
    }

    private static void Reject(string payload)
    {
        using var result = JsonDocument.Parse(payload);
        try { GuidedGuitarSeparation.ParseSuggestion(result.RootElement, 6); }
        catch (FormatException) { return; }
        throw new InvalidOperationException("Expected invalid guitar reference ranges to be rejected.");
    }
}
