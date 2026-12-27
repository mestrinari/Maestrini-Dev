using MaestriniDev.Services;

internal static class NoteDraftBaseline
{
    public static void Run(string directory)
    {
        var store = new NoteDraftStore(directory);
        const string originalText = "\r\nTítulo α\r\n  segunda linha\r\n";
        const string richData = "cmVwcmVzZW50YWNhby1ydGY=";
        var draft = store.Save(null, originalText, "Markdown", 4, richData);
        var stored = new NoteDraftStore(directory).Load().Drafts.Single();
        Check(stored == draft && stored.Title == "Título α" && stored.Text == originalText
            && stored.Language == "Markdown" && stored.IndentSize == 4 && stored.Rtf == richData,
            "Notes draft preserves text, language, indentation and rich payload after reopening");

        var updated = store.Save(stored, "Revisão", "TXT", 2);
        Check(updated.Id == draft.Id && updated.Revision != draft.Revision && store.Load().Drafts.Single() == updated && updated.Rtf is null,
            "Updating a draft keeps its identity and clears rich data when saved as plain text");

        var invalidPath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json");
        var mismatchedPath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(invalidPath, "{incomplete");
        File.WriteAllText(mismatchedPath, System.Text.Json.JsonSerializer.Serialize(updated));
        var scan = store.Load();
        Check(scan.Unreadable == 2 && scan.Drafts.Single().Id == draft.Id
            && File.ReadAllText(invalidPath) == "{incomplete" && File.Exists(mismatchedPath),
            "Invalid JSON and filename identity mismatches are reported and preserved");

        var other = store.Save(null, "Outra nota", "TXT", 2);
        store.Delete(updated);
        Check(store.Load().Drafts.Single().Id == other.Id && File.Exists(invalidPath) && File.Exists(mismatchedPath),
            "Deleting one draft preserves other drafts and unreadable files");

        // Use the unversioned JSON shape written by earlier versions.
        var legacyId = Guid.NewGuid();
        var legacyPath = Path.Combine(directory, legacyId.ToString("N") + ".json");
        File.WriteAllText(legacyPath, System.Text.Json.JsonSerializer.Serialize(new
        {
            Id = legacyId, Title = "Legado", Text = "Legado", Language = "TXT",
            IndentSize = 2, UpdatedAt = DateTimeOffset.UtcNow
        }));

        var second = new NoteDraftStore(directory);
        var olderView = second.Load().Drafts.Single(item => item.Id == legacyId);
        var latest = store.Save(olderView, "Gravação mais nova", "TXT", 4);
        Check(olderView.Revision == Guid.Empty && latest.Revision != Guid.Empty && latest.Id == legacyId,
            "Legacy drafts are upgraded on save without changing their identities");

        var snapshot = File.ReadAllBytes(legacyPath);
        ExpectConflict(() => second.Save(olderView, "Edição de uma janela antiga", "TXT", 2));
        ExpectConflict(() => second.Delete(olderView));
        Check(File.ReadAllBytes(legacyPath).SequenceEqual(snapshot),
            "Stale save and delete leave the latest draft byte-for-byte intact");

        var copy = second.Save(null, "Edição de uma janela antiga", "TXT", 2);
        Check(copy.Id != legacyId && store.Load().Drafts.Any(item => item == copy)
            && File.ReadAllBytes(legacyPath).SequenceEqual(snapshot), "Saving a copy preserves both edits");

        store.Delete(latest);
        ExpectConflict(() => second.Save(latest, "Não deve reaparecer", "TXT", 2));
        Check(!File.Exists(legacyPath), "A stale save cannot resurrect a deleted draft");

        var otherPath = Path.Combine(directory, other.Id.ToString("N") + ".json");
        File.WriteAllText(otherPath, "{broken");
        ExpectConflict(() => store.Save(other, "Não deve sobrescrever", "TXT", 2));
        Check(File.ReadAllText(otherPath) == "{broken" && !Directory.EnumerateFiles(directory, "*.tmp").Any(),
            "A corrupted replacement is preserved and conflicts leave no staged files");

        var concurrent = store.Save(null, "Base concorrente", "TXT", 2);
        var writes = 0;
        var rejected = 0;
        Parallel.For(0, 2, index =>
        {
            try
            {
                new NoteDraftStore(directory).Save(concurrent, $"Edição {index}", "TXT", 2);
                Interlocked.Increment(ref writes);
            }
            catch (IOException error) when (error is NoteDraftConflictException || error.InnerException is IOException)
            {
                Interlocked.Increment(ref rejected);
            }
        });
        Check(writes == 1 && rejected == 1 && store.Load().Drafts.Single(item => item.Id == concurrent.Id).Revision != concurrent.Revision,
            "Concurrent updates from one revision allow exactly one writer");

    }

    private static void ExpectConflict(Action operation)
    {
        try { operation(); }
        catch (NoteDraftConflictException) { return; }
        throw new InvalidOperationException("Expected a draft conflict.");
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        Console.WriteLine($"PASS: {description}");
    }
}
