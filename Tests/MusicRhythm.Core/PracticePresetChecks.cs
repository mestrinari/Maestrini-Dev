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
        var presetPath = Directory.GetFiles(directory, "*.json").Single();
        Task pendingSave;
        using (var lease = await StageArtifactStore.AcquireAsync(presetPath + ".lock", CancellationToken.None))
        using (var input = new FileStream(presetPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            using var waitCancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
            try
            {
                await store.SaveAsync(path, replacement, waitCancellation.Token);
                throw new InvalidOperationException("A save published while another reader held the preset lock.");
            }
            catch (OperationCanceledException) when (waitCancellation.IsCancellationRequested) { }

            pendingSave = store.SaveAsync(path, replacement, CancellationToken.None);
            using var previous = await System.Text.Json.JsonDocument.ParseAsync(input);
            check(previous.RootElement.GetProperty("speedPercent").GetInt32() == 75 && !pendingSave.IsCompleted,
                "A save waits for the preset reader and a canceled wait preserves the old setting");
        }

        await pendingSave.WaitAsync(TimeSpan.FromSeconds(5));
        check(await store.LoadAsync(path, CancellationToken.None) == replacement
            && Directory.GetFiles(directory, "*.json").Length == 1, "Saving after the reader releases the lock replaces the preset atomically");
    }
}
