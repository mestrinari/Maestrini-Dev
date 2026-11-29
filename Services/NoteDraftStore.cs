using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services;

public sealed record NoteDraft(Guid Id, string Title, string Text, string Language, int IndentSize, DateTimeOffset UpdatedAt, string? Rtf = null)
{
    public Guid Revision { get; init; }
    public string Detail => $"{Language} · {UpdatedAt.ToLocalTime():dd/MM HH:mm}";
}

public sealed class NoteDraftConflictException(string message, Exception? innerException = null)
    : IOException(message, innerException);

public sealed class NoteDraftStore(string? directory = null)
{
    public string DirectoryPath { get; } = directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "note-drafts");
    private string FilePath(Guid id) => Path.Combine(DirectoryPath, id.ToString("N") + ".json");

    public (NoteDraft[] Drafts, int Unreadable) Load()
    {
        if (!Directory.Exists(DirectoryPath)) return ([], 0);
        var drafts = new List<NoteDraft>();
        int unreadable = 0;
        foreach (var file in Directory.EnumerateFiles(DirectoryPath, "*.json"))
        {
            try
            {
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id))
                    throw new JsonException("Rascunho inválido.");
                var draft = Read(file, id);
                drafts.Add(draft);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { unreadable++; }
        }
        return (drafts.OrderByDescending(x => x.UpdatedAt).ToArray(), unreadable);
    }

    public NoteDraft Save(NoteDraft? expected, string text, string language, int indent, string? rtf = null)
    {
        var title = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim() ?? "Nota sem título";
        if (title.Length > 60) title = title[..60] + "…";
        var draft = new NoteDraft(expected?.Id ?? Guid.NewGuid(), title, text, language, indent, DateTimeOffset.Now, rtf)
        {
            Revision = Guid.NewGuid()
        };
        using var lease = AcquireWriteLock();
        var destination = FilePath(draft.Id);
        if (expected is not null) VerifyExpected(destination, expected);
        var temporary = Path.Combine(DirectoryPath, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, draft);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination, overwrite: expected is not null);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return draft;
    }

    public void Delete(NoteDraft expected)
    {
        using var lease = AcquireWriteLock();
        var path = FilePath(expected.Id);
        VerifyExpected(path, expected);
        File.Delete(path);
    }

    private FileStream AcquireWriteLock() => RecoveryJournalFile.AcquireLock(Path.Combine(DirectoryPath, "drafts"),
        "Outra janela está gravando rascunhos. Tente novamente.");

    private static NoteDraft Read(string path, Guid id)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var draft = JsonSerializer.Deserialize<NoteDraft>(stream);
        if (draft is null || draft.Text is null || string.IsNullOrWhiteSpace(draft.Title) || draft.Id != id)
            throw new JsonException("Rascunho inválido.");
        return draft;
    }

    private static void VerifyExpected(string path, NoteDraft expected)
    {
        NoteDraft current;
        try { current = Read(path, expected.Id); }
        catch (Exception error) when (error is FileNotFoundException or JsonException)
        {
            throw new NoteDraftConflictException("O rascunho foi removido ou já não pode ser lido.", error);
        }
        if (current != expected)
            throw new NoteDraftConflictException("O rascunho mudou desde que foi aberto nesta janela.");
    }
}
