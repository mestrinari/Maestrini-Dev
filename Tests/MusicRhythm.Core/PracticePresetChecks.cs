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

        await store.SaveAsync(path, preset with { CountIn = true }, CancellationToken.None, "Contagem");
        var reopened = new PracticePresetStore(directory);
        check((await reopened.LoadAsync(copy, CancellationToken.None, "Contagem"))?.CountIn == true,
            "An enabled count-in survives saving and reopening a named preset");
        check((await reopened.LoadAsync(copy, CancellationToken.None))?.CountIn == false,
            "Presets without the count-in field load with count-in disabled");
        await store.DeleteAsync(path, "Contagem", CancellationToken.None);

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
            check(previous.RootElement.GetProperty("presets")[0].GetProperty("preset").GetProperty("speedPercent").GetInt32() == 75 && !pendingSave.IsCompleted,
                "A save waits for the preset reader and a canceled wait preserves the old setting");
        }

        await pendingSave.WaitAsync(TimeSpan.FromSeconds(5));
        check(await store.LoadAsync(path, CancellationToken.None) == replacement
            && Directory.GetFiles(directory, "*.json").Length == 1, "Saving after the reader releases the lock replaces the preset atomically");

        await File.WriteAllTextAsync(presetPath, System.Text.Json.JsonSerializer.Serialize(preset,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
        check((await store.ListAsync(path, CancellationToken.None)).SequenceEqual([new("Padrão", preset)]),
            "A legacy single-preset file remains readable as Padrão");

        var verse = preset with { SpeedPercent = 85 };
        var solo = preset with { SpeedPercent = 60 };
        await Task.WhenAll(store.SaveAsync(path, verse, CancellationToken.None, "Verso"),
            new PracticePresetStore(directory).SaveAsync(path, solo, CancellationToken.None, "Solo"));
        var entries = await store.ListAsync(path, CancellationToken.None);
        check(entries.Select(entry => entry.Name).SequenceEqual(["Padrão", "Solo", "Verso"])
            && await store.LoadAsync(path, CancellationToken.None) == preset
            && await store.LoadAsync(path, CancellationToken.None, "solo") == solo,
            "Concurrent named saves preserve the legacy default and both newly saved settings");

        await store.SaveAsync(path, replacement, CancellationToken.None, " SOLO ");
        check((await store.ListAsync(path, CancellationToken.None)).Length == 3
            && await store.LoadAsync(path, CancellationToken.None, "solo") == replacement
            && await store.LoadAsync(path, CancellationToken.None, "Verso") == verse,
            "Updating a name is case-insensitive and preserves other named presets");

        try
        {
            await store.SaveAsync(path, preset, CancellationToken.None, new string('a', 49));
            throw new InvalidOperationException("Invalid preset name accepted.");
        }
        catch (InvalidDataException)
        {
            check((await store.ListAsync(path, CancellationToken.None)).Length == 3,
                "An invalid name leaves the saved catalog intact");
        }

        var renamed = await store.RenameAsync(path, "solo", "Refrão", CancellationToken.None);
        check(renamed.Select(entry => entry.Name).SequenceEqual(["Padrão", "Refrão", "Verso"])
            && await store.LoadAsync(path, CancellationToken.None, "Refrão") == replacement
            && await store.LoadAsync(path, CancellationToken.None, "solo") is null,
            "Renaming retains the adjusted values and removes the previous name");
        try
        {
            await store.RenameAsync(path, "Refrão", "VERSO", CancellationToken.None);
            throw new InvalidOperationException("An existing preset name was overwritten by rename.");
        }
        catch (InvalidDataException)
        {
            check((await store.ListAsync(path, CancellationToken.None)).SequenceEqual(renamed),
                "A conflicting rename leaves the catalog unchanged");
        }

        var recased = await store.RenameAsync(path, "Refrão", "REFRÃO", CancellationToken.None);
        check(recased.Any(entry => entry.Name == "REFRÃO" && entry.Preset == replacement),
            "Renaming can change only the display casing");
        var remaining = await store.DeleteAsync(path, "refrão", CancellationToken.None);
        check(remaining.Select(entry => entry.Name).SequenceEqual(["Padrão", "Verso"])
            && await store.LoadAsync(path, CancellationToken.None) == preset,
            "Deletion removes only the named preset and preserves the default");
        await store.DeleteAsync(path, "Verso", CancellationToken.None);
        await store.DeleteAsync(path, "Padrão", CancellationToken.None);
        check((await store.ListAsync(path, CancellationToken.None)).Length == 0
            && await File.ReadAllTextAsync(path) == "sample-one",
            "Removing the last preset leaves no settings and keeps the original audio");
    }
}
