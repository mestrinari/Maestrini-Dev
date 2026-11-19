using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaestriniDev.Models;

namespace MaestriniDev.Services;

/// <summary>
/// Reads and writes versioned .manote documents. No autosave, UI or window preferences.
/// Callers own timestamps and status transitions; saving preserves the supplied document.
/// </summary>
public sealed class TaskNoteStore(string? directory = null)
{
    public const string FileExtension = ".manote";
    public const long MaximumFileBytes = 16L * 1024 * 1024;
    public string DirectoryPath { get; } = Path.GetFullPath(directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev", "task-notes"));

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
        MaxDepth = 32,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<TaskNoteStatus>(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) }
    };

    public string GetPath(Guid id)
    {
        if (id == Guid.Empty) throw new ArgumentException("A nota precisa de um identificador válido.", nameof(id));
        return Path.Combine(DirectoryPath, id.ToString("N") + FileExtension);
    }

    public TaskNoteDocument Load(Guid id)
    {
        var document = Load(GetPath(id));
        if (document.Id != id) throw new InvalidDataException("O identificador da nota não corresponde ao arquivo local.");
        return document;
    }

    public TaskNoteDocument Load(string path)
    {
        var fullPath = DocumentPath(path);
        using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length == 0 || stream.Length > MaximumFileBytes)
            throw new InvalidDataException("A nota está vazia ou excede o limite de 16 MiB.");
        try
        {
            using var json = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 32 });
            if (json.RootElement.ValueKind != JsonValueKind.Object ||
                !json.RootElement.TryGetProperty("schemaVersion", out var version) ||
                version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out var schemaVersion))
                throw new InvalidDataException("A nota não informa uma versão de formato válida.");
            CheckVersion(schemaVersion);
            var document = json.RootElement.Deserialize<TaskNoteDocument>(JsonOptions)
                ?? throw new InvalidDataException("O arquivo não contém uma nota.");
            Validate(document);
            return document;
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("O arquivo .manote contém JSON inválido ou campos incompatíveis. O arquivo foi preservado.", error);
        }
    }

    public string Save(TaskNoteDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var path = GetPath(document.Id);
        Save(path, document);
        return path;
    }

    public void Save(string path, TaskNoteDocument document)
    {
        Validate(document);
        var fullPath = DocumentPath(path);
        // Materialize and validate before touching the destination, including shared list contents.
        var bytes = JsonSerializer.SerializeToUtf8Bytes(document, JsonOptions);
        if (bytes.LongLength > MaximumFileBytes)
            throw new InvalidDataException("A nota excede o limite de 16 MiB.");
        var snapshot = JsonSerializer.Deserialize<TaskNoteDocument>(bytes, JsonOptions)
            ?? throw new InvalidDataException("Não foi possível preparar a nota para salvar.");
        Validate(snapshot);
        var parent = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(parent);
        var temporary = Path.Combine(parent, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            // The temporary file is on the same volume. The destination is never truncated first.
            File.Move(temporary, fullPath, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static void Validate(TaskNoteDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        CheckVersion(document.SchemaVersion);
        if (document.Id == Guid.Empty) throw new InvalidDataException("Identificador de nota inválido.");
        CheckText(document.Title, "Título", 500, required: true);
        CheckText(document.Description, "Descrição", 1_000_000);
        CheckText(document.Notes, "Anotações", 4_000_000);
        if (!Enum.IsDefined(document.Status)) throw new InvalidDataException("Status de nota inválido.");
        if (document.CreatedAt == default || document.UpdatedAt == default || document.UpdatedAt < document.CreatedAt)
            throw new InvalidDataException("Datas de criação e atualização inválidas.");
        if (document.Status == TaskNoteStatus.Completed)
        {
            if (document.CompletedAt is not { } completed || completed < document.CreatedAt || completed > document.UpdatedAt)
                throw new InvalidDataException("Uma nota concluída precisa de uma data de conclusão válida.");
        }
        else if (document.CompletedAt != null)
            throw new InvalidDataException("Uma nota não concluída não pode ter data de conclusão.");
        if (document.Checklist == null || document.Checklist.Count > 10_000 ||
            document.ExecutionLog == null || document.ExecutionLog.Count > 10_000)
            throw new InvalidDataException("Checklist ou registros de execução inválidos (máximo de 10 mil entradas por lista).");
        var ids = new HashSet<Guid> { document.Id };
        foreach (var item in document.Checklist)
        {
            if (item == null || item.Id == Guid.Empty || !ids.Add(item.Id))
                throw new InvalidDataException("Item de checklist vazio ou com identificador duplicado/inválido.");
            CheckText(item.Text, "Texto da tarefa", 20_000, required: true);
        }
        foreach (var entry in document.ExecutionLog)
        {
            if (entry == null || entry.Id == Guid.Empty || !ids.Add(entry.Id))
                throw new InvalidDataException("Registro de execução vazio ou com identificador duplicado/inválido.");
            CheckText(entry.Text, "Registro de execução", 1_000_000, required: true);
            if (entry.CreatedAt < document.CreatedAt || entry.CreatedAt > document.UpdatedAt)
                throw new InvalidDataException("Data do registro de execução fora do período da nota.");
        }
    }

    private static void CheckVersion(int version)
    {
        if (version != TaskNoteDocument.CurrentSchemaVersion)
            throw new InvalidDataException($"Versão .manote não suportada: {version}. Esperada: {TaskNoteDocument.CurrentSchemaVersion}. O arquivo não será convertido automaticamente.");
    }

    private static void CheckText(string? value, string field, int maximumLength, bool required = false)
    {
        if (value == null || value.Length > maximumLength || (required && string.IsNullOrWhiteSpace(value)))
            throw new InvalidDataException($"{field} inválido: limite de {maximumLength:N0} caracteres.");
    }

    private static string DocumentPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        if (!Path.GetExtension(fullPath).Equals(FileExtension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("O arquivo deve usar a extensão .manote.", nameof(path));
        return fullPath;
    }
}
