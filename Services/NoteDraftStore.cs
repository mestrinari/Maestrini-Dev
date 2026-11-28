using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services;

public sealed record NoteDraft(Guid Id, string Title, string Text, string Language, int IndentSize, DateTimeOffset UpdatedAt, string? Rtf = null)
{
    public string Detail => $"{Language} · {UpdatedAt.ToLocalTime():dd/MM HH:mm}";
}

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
                var draft = JsonSerializer.Deserialize<NoteDraft>(File.ReadAllText(file));
                if (draft == null || draft.Text == null || string.IsNullOrWhiteSpace(draft.Title)
                    || !Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id) || draft.Id != id)
                    throw new JsonException("Rascunho inválido.");
                drafts.Add(draft);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { unreadable++; }
        }
        return (drafts.OrderByDescending(x => x.UpdatedAt).ToArray(), unreadable);
    }

    public NoteDraft Save(Guid? id, string text, string language, int indent, string? rtf = null)
    {
        var title = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim() ?? "Nota sem título";
        if (title.Length > 60) title = title[..60] + "…";
        var draft = new NoteDraft(id ?? Guid.NewGuid(), title, text, language, indent, DateTimeOffset.Now, rtf);
        Directory.CreateDirectory(DirectoryPath);
        var temporary = Path.Combine(DirectoryPath, $".{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(draft));
            File.Move(temporary, FilePath(draft.Id), overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return draft;
    }

    public void Delete(Guid id) => File.Delete(FilePath(id));
}
