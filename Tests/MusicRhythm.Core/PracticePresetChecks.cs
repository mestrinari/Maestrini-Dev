using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class PracticePresetChecks
{
    internal static async Task RunAsync(string root, Action<bool, string> check)
    {
        var path = Path.Combine(root, "practice-preset-tone.wav");
        var copy = Path.Combine(root, "practice-preset-copy.wav");
        await File.WriteAllTextAsync(path, "sample-one");
        File.Copy(path, copy);

        var directory = Path.Combine(root, "practice-presets");
        var store = new PracticePresetStore(directory);
        var preset = new PracticePreset(1, 1.5, 2.5, true, 75, 40);
        check(await store.LoadAsync(path, CancellationToken.None) is null, "An audio file without a preset returns no saved setting");

        await store.SaveAsync(path, preset, CancellationToken.None);
        check(await new PracticePresetStore(directory).LoadAsync(copy, CancellationToken.None) == preset,
            "The saved preset survives reopening and follows identical audio content across paths");

        await File.WriteAllTextAsync(copy, "sample-two");
        check(await store.LoadAsync(copy, CancellationToken.None) is null
            && await store.LoadAsync(path, CancellationToken.None) == preset,
            "Replacing the WAV content does not restore a preset belonging to the previous audio");

        foreach (var invalid in new[] { preset with { SpeedPercent = 95 }, preset with { ClickVolumePercent = 101 },
            preset with { EndSeconds = 1.55 }, preset with { SchemaVersion = 2 } })
        {
            try
            {
                await store.SaveAsync(path, invalid, CancellationToken.None);
                throw new InvalidOperationException("Invalid practice preset accepted.");
            }
            catch (InvalidDataException) { }
        }
        check(await store.LoadAsync(path, CancellationToken.None) == preset, "Invalid settings preserve the previous valid preset");

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        try
        {
            await store.SaveAsync(path, preset with { SpeedPercent = 60 }, cancellation.Token);
            throw new InvalidOperationException("Canceled practice preset was published.");
        }
        catch (OperationCanceledException) { }
        check(await store.LoadAsync(path, CancellationToken.None) == preset
            && !Directory.EnumerateFiles(directory, "*.tmp").Any(),
            "Canceling a practice save preserves the existing preset");

        var replacement = preset with { StartSeconds = 0.2, EndSeconds = 0.3, SpeedPercent = 60 };
        using var priorVersion = new FileStream(Directory.GetFiles(directory).Single(), FileMode.Open,
            FileAccess.Read, FileShare.Read | FileShare.Delete);
        await store.SaveAsync(path, replacement, CancellationToken.None);
        using var previous = new StreamReader(priorVersion);
        using var previousJson = System.Text.Json.JsonDocument.Parse(await previous.ReadToEndAsync());
        check(previousJson.RootElement.GetProperty("speedPercent").GetInt32() == 75,
            "An open reader keeps the prior complete preset during replacement");
        check(await store.LoadAsync(path, CancellationToken.None) == replacement
            && Directory.GetFiles(directory).Length == 1, "Saving again replaces the same audio preset atomically");
    }
}
