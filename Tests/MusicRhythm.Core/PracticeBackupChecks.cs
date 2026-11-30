using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class PracticeBackupChecks
{
    internal static async Task RunAsync(string root, Action<bool, string> check)
    {
        var audio = Path.Combine(root, "backup-source.wav");
        var copy = Path.Combine(root, "backup-copy.wav");
        var other = Path.Combine(root, "backup-other.wav");
        await File.WriteAllTextAsync(audio, "recording-a");
        File.Copy(audio, copy);
        await File.WriteAllTextAsync(other, "recording-b");

        var originPath = Path.Combine(root, "backup-origin");
        var origin = new PracticePresetStore(originPath);
        var restored = new PracticePresetStore(Path.Combine(root, "backup-restored"));
        var backup = Path.Combine(root, "panda-ajustes.json");
        var verse = new PracticePreset(1, 0.5, 2, true, 75, 40) { CountIn = true };
        var originalSolo = verse with { SpeedPercent = 60 };
        var localSolo = verse with { SpeedPercent = 85, CountIn = false };
        await origin.SaveAsync(audio, verse, CancellationToken.None, "Verso");
        await origin.SaveAsync(audio, originalSolo, CancellationToken.None, "Solo");
        check(await origin.ExportBackupAsync(audio, backup, CancellationToken.None) == 2,
            "Backup exports the two named presets from the same audio");

        await restored.SaveAsync(copy, localSolo, CancellationToken.None, "SOLO");
        var result = await restored.ImportBackupAsync(copy, backup, CancellationToken.None);
        check(result is { Added: 1, Skipped: 1 } && result.Entries.Length == 2
            && await restored.LoadAsync(copy, CancellationToken.None, "solo") == localSolo
            && await restored.LoadAsync(copy, CancellationToken.None, "Verso") == verse,
            "Import accepts identical content at a different path and preserves local name conflicts");

        check((await restored.LoadAsync(copy, CancellationToken.None, "Verso"))?.CountIn == true
            && (await restored.LoadAsync(copy, CancellationToken.None, "Solo"))?.CountIn == false,
            "Backup import restores count-in and preserves the local value on name conflicts");

        var repeated = await restored.ImportBackupAsync(copy, backup, CancellationToken.None);
        check(repeated is { Added: 0, Skipped: 2 } && repeated.Entries.SequenceEqual(result.Entries),
            "Importing the backup again does not duplicate any presets");

        await ExpectFailureAsync<InvalidDataException>(() => restored.ImportBackupAsync(other, backup, CancellationToken.None));
        check((await restored.ListAsync(other, CancellationToken.None)).Length == 0,
            "A backup for another audio does not modify its catalog");

        var broken = Path.Combine(root, "broken-backup.json");
        await File.WriteAllTextAsync(broken, "{broken");
        await ExpectFailureAsync<InvalidDataException>(() => restored.ImportBackupAsync(copy, broken, CancellationToken.None));
        check((await restored.ListAsync(copy, CancellationToken.None)).SequenceEqual(result.Entries),
            "Invalid backup JSON preserves the existing catalog");

        await ExpectFailureAsync<IOException>(() => origin.ExportBackupAsync(audio, audio, CancellationToken.None));
        var internalFile = Directory.GetFiles(originPath, "*.json").Single();
        await ExpectFailureAsync<IOException>(() => origin.ExportBackupAsync(audio, internalFile, CancellationToken.None));
        check(await File.ReadAllTextAsync(audio) == "recording-a"
            && await origin.LoadAsync(audio, CancellationToken.None, "Solo") == originalSolo,
            "Export cannot overwrite the source audio or the internal catalog");

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var before = await File.ReadAllBytesAsync(backup);
        await ExpectFailureAsync<OperationCanceledException>(() => origin.ExportBackupAsync(audio, backup, canceled.Token));
        var after = await File.ReadAllBytesAsync(backup);
        check(before.SequenceEqual(after)
            && !Directory.EnumerateFiles(root, "*.tmp").Any(),
            "Canceling export leaves the previous backup intact");

        for (var index = 0; index < 62; index++)
            await restored.SaveAsync(copy, verse, CancellationToken.None, $"Ajuste {index}");
        var full = await restored.ListAsync(copy, CancellationToken.None);
        await origin.SaveAsync(audio, verse, CancellationToken.None, "Mais um");
        await origin.ExportBackupAsync(audio, backup, CancellationToken.None);
        await ExpectFailureAsync<InvalidDataException>(() => restored.ImportBackupAsync(copy, backup, CancellationToken.None));
        check((await restored.ListAsync(copy, CancellationToken.None)).SequenceEqual(full),
            "A backup that exceeds the catalog limit does not publish a partial import");
    }

    private static async Task ExpectFailureAsync<T>(Func<Task> task) where T : Exception
    {
        try { await task(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
