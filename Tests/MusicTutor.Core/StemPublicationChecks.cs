using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;
using NAudio.Wave;

internal static class StemPublicationChecks
{
    internal static StemSeparationResult WriteStems(string folder, string model)
    {
        var names = model == "htdemucs_6s"
            ? new[] { "bass", "drums", "guitar", "other", "piano", "vocals" }
            : ["bass", "drums", "other", "vocals"];
        var stems = names.Select(name =>
        {
            var path = Path.Combine(folder, name + ".wav");
            using var file = new WaveFileWriter(path, new WaveFormat(44100, 16, 2));
            file.Write(new byte[1764], 0, 1764);
            return new StemFileInfo(name, path, path);
        }).ToArray();
        return new StemSeparationResult("1.0", model, 1, folder, stems, []);
    }

    internal static async Task RunAsync(Action<bool, string> check)
    {
        var temp = Directory.CreateTempSubdirectory("panda-stems-");
        try
        {
            var output = Path.Combine(temp.FullName, "output");
            var store = new StageArtifactStore(Path.Combine(temp.FullName, "cache"));
            var firstInput = Path.Combine(temp.FullName, "same.wav");
            var otherDir = Directory.CreateDirectory(Path.Combine(temp.FullName, "other"));
            var otherInput = Path.Combine(otherDir.FullName, "same.wav");
            await File.WriteAllTextAsync(firstInput, "first");
            await File.WriteAllTextAsync(otherInput, "second");

            var runs = 0;
            Task<StemSeparationResult> Produce(string input, string staging, string model, MusicWslConfiguration config, CancellationToken token)
            {
                Interlocked.Increment(ref runs);
                return Task.FromResult(WriteStems(staging, model));
            }

            Task<StemSeparationResult> Separate(string input, int shifts = 1, CancellationToken token = default) =>
                WslStemSeparationService.SeparateCachedAsync(input, output, store, "htdemucs",
                    producer: Produce, demucsParameters: new(Shifts: shifts), cancellationToken: token);

            await RejectAsync<FormatException>(() => WslStemSeparationService.SeparateCachedAsync(firstInput, output, store,
                "htdemucs", producer: Produce, demucsParameters: new(SegmentSeconds: 8)));
            check(runs == 0 && !Directory.Exists(output), "An incompatible segment is rejected before starting the Demucs worker");

            var concurrent = await Task.WhenAll(Separate(firstInput), Separate(firstInput));
            check(runs == 1 && concurrent[0].OutputDirectory == concurrent[1].OutputDirectory,
                "Concurrent identical requests reuse one validated stem separation");
            var original = concurrent[0];
            var byProfile = await Separate(firstInput, shifts: 2);
            var byContent = await Separate(otherInput);
            check(runs == 3 && new[] { original.OutputDirectory, byProfile.OutputDirectory, byContent.OutputDirectory }.Distinct().Count() == 3
                && original.Stems.All(stem => File.Exists(stem.WindowsPath)),
                "Profiles and files sharing a basename publish to distinct directories");

            await RejectAsync<InvalidDataException>(() => WslStemSeparationService.SeparateCachedAsync(firstInput, output, store,
                "htdemucs", demucsParameters: new(Shifts: 3),
                producer: (_, staging, model, _, _) =>
                {
                    var partial = WriteStems(staging, model);
                    return Task.FromResult(partial with { Stems = partial.Stems.Take(1).ToArray() });
                }));
            using var cancel = new CancellationTokenSource();
            await RejectAsync<OperationCanceledException>(() => WslStemSeparationService.SeparateCachedAsync(firstInput, output, store,
                "htdemucs", demucsParameters: new(Shifts: 4), cancellationToken: cancel.Token,
                producer: (_, staging, model, _, _) =>
                {
                    var result = WriteStems(staging, model);
                    cancel.Cancel();
                    return Task.FromResult(result);
                }));
            check(Directory.GetDirectories(output).Length == 3 && original.Stems.All(stem => File.Exists(stem.WindowsPath)),
                "Incomplete and canceled separations leave previous publications intact and clean staging");

            await RejectAsync<InvalidDataException>(() => WslStemSeparationService.SeparateCachedAsync(firstInput, output, store,
                "htdemucs", demucsParameters: new(Shifts: 5),
                producer: (_, staging, model, _, _) =>
                {
                    var malformed = WriteStems(staging, model);
                    using var writer = new WaveFileWriter(malformed.Stems[0].WindowsPath, new WaveFormat(44100, 16, 2));
                    writer.Write(new byte[200], 0, 200);
                    return Task.FromResult(malformed);
                }));
            check(Directory.GetDirectories(output).Length == 3, "Stem WAVs with mismatched lengths are rejected before publication");

            var beforeCorruptRuns = runs;
            var corruptTarget = await Separate(firstInput, shifts: 6);
            foreach (var manifestPath in Directory.GetFiles(Path.Combine(temp.FullName, "cache"), "manifest.json", SearchOption.AllDirectories))
            {
                var artifactPath = Path.Combine(Path.GetDirectoryName(manifestPath)!, "artifact");
                var payloadText = "{corrupt-json";
                await File.WriteAllTextAsync(artifactPath, payloadText);
                var manifestJson = await File.ReadAllTextAsync(manifestPath);
                using var doc = JsonDocument.Parse(manifestJson);
                var key = doc.RootElement.GetProperty("Key").GetString()!;
                var newHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payloadText)));
                await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(new { Key = key, Sha256 = newHash }));
            }
            var regenerated = await Separate(firstInput, shifts: 6);
            check(runs == beforeCorruptRuns + 2 && regenerated.OutputDirectory != corruptTarget.OutputDirectory
                && regenerated.Stems.All(stem => File.Exists(stem.WindowsPath)),
                "Corrupted stem cache payload is treated as a cache miss and regenerated safely");
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static async Task RejectAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
