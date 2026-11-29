using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaestriniDev.Models;

namespace MaestriniDev.Services;

public sealed class TaskNoteConcurrencyException(string message) : IOException(message);

public sealed record TaskNoteStoredEntry(string FilePath, TaskNoteDocument Document);
public sealed record TaskNoteUnreadableEntry(string FilePath, string ErrorMessage);
public sealed record TaskNoteRecoverySnapshot(Guid NoteId, string? TargetPath, DateTimeOffset SavedAt, TaskNoteDocument Document);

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

    public string RecoveryDirectoryPath => Path.Combine(DirectoryPath, "recovery");

    public string ImagesDirectoryPath => Path.Combine(DirectoryPath, "images");

    public string GetImageProjectPath(Guid imageId)
    {
        if (imageId == Guid.Empty) throw new ArgumentException("A imagem precisa de um identificador válido.", nameof(imageId));
        return Path.Combine(ImagesDirectoryPath, imageId.ToString("N") + ".maimage");
    }

    /// <summary>
    /// Optional writer hook used by tests to simulate I/O latency or write failures before replacing the target file.
    /// </summary>
    internal Action<string, ReadOnlyMemory<byte>>? WriteInterceptor { get; set; }
    internal Action<TaskNoteRecoverySnapshot>? RecoveryWriteInterceptor { get; set; }
    internal Action<TaskNoteStoredEntry>? ListReadInterceptor { get; set; }
    internal Action<TaskNoteDocument>? ReadInterceptor { get; set; }

    private static readonly ConcurrentDictionary<int, Func<JsonElement, JsonElement>> SchemaMigrators = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
        MaxDepth = 32,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<TaskNoteStatus>(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) }
    };

    /// <summary>
    /// Registers a step migrator from <paramref name="fromSchemaVersion"/> to <c>fromSchemaVersion + 1</c>.
    /// Migration occurs only in memory during loading and never overwrites the original file automatically.
    /// </summary>
    public static void RegisterSchemaMigrator(int fromSchemaVersion, Func<JsonElement, JsonElement> migrator)
    {
        if (fromSchemaVersion < 1) throw new ArgumentOutOfRangeException(nameof(fromSchemaVersion));
        ArgumentNullException.ThrowIfNull(migrator);
        SchemaMigrators[fromSchemaVersion] = migrator;
    }

    public static void UnregisterSchemaMigrator(int fromSchemaVersion) =>
        SchemaMigrators.TryRemove(fromSchemaVersion, out _);

    public string GetPath(Guid id)
    {
        if (id == Guid.Empty) throw new ArgumentException("A nota precisa de um identificador válido.", nameof(id));
        return Path.Combine(DirectoryPath, id.ToString("N") + FileExtension);
    }

    public bool Exists(Guid id) => id != Guid.Empty && File.Exists(GetPath(id));

    public TaskNoteDocument Load(Guid id)
    {
        var document = Load(GetPath(id));
        if (document.Id != id) throw new InvalidDataException("O identificador da nota não corresponde ao arquivo local.");
        return document;
    }

    public TaskNoteDocument Load(string path)
    {
        var fullPath = DocumentPath(path);
        using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length == 0 || stream.Length > MaximumFileBytes)
            throw new InvalidDataException("A nota está vazia ou excede o limite de 16 MiB.");
        var document = ParseAndValidate(stream);
        ReadInterceptor?.Invoke(document);
        return document;
    }

    public static string Serialize(TaskNoteDocument document)
    {
        Validate(document);
        var bytes = SerializeAndVerifyBytes(document);
        return Encoding.UTF8.GetString(bytes);
    }

    public static TaskNoteDocument Deserialize(string jsonText)
    {
        if (string.IsNullOrWhiteSpace(jsonText))
            throw new InvalidDataException("A nota está vazia ou excede o limite de 16 MiB.");
        var bytes = Encoding.UTF8.GetBytes(jsonText);
        if (bytes.LongLength == 0 || bytes.LongLength > MaximumFileBytes)
            throw new InvalidDataException("A nota está vazia ou excede o limite de 16 MiB.");
        using var stream = new MemoryStream(bytes, writable: false);
        return ParseAndValidate(stream);
    }

    private static TaskNoteDocument ParseAndValidate(Stream stream)
    {
        try
        {
            using var json = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 32 });
            if (json.RootElement.ValueKind != JsonValueKind.Object ||
                !json.RootElement.TryGetProperty("schemaVersion", out var version) ||
                version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out var schemaVersion))
                throw new InvalidDataException("A nota não informa uma versão de formato válida.");

            var element = MigrateToCurrentSchema(json.RootElement, schemaVersion);
            var document = element.Deserialize<TaskNoteDocument>(JsonOptions)
                ?? throw new InvalidDataException("O arquivo não contém uma nota.");
            Validate(document);
            return document.DeepCopy();
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("O arquivo .manote contém JSON inválido ou campos incompatíveis. O arquivo foi preservado.", error);
        }
    }

    private static JsonElement MigrateToCurrentSchema(JsonElement element, int schemaVersion)
    {
        if (schemaVersion == TaskNoteDocument.CurrentSchemaVersion)
            return element;

        if (schemaVersion < 1 || schemaVersion > TaskNoteDocument.CurrentSchemaVersion)
            throw new InvalidDataException($"Versão .manote não suportada: {schemaVersion}. Esperada: {TaskNoteDocument.CurrentSchemaVersion}. O arquivo não será convertido automaticamente.");

        var current = element;
        for (var v = schemaVersion; v < TaskNoteDocument.CurrentSchemaVersion; v++)
        {
            if (!SchemaMigrators.TryGetValue(v, out var migrator))
                throw new InvalidDataException($"Versão .manote não suportada: {schemaVersion}. Esperada: {TaskNoteDocument.CurrentSchemaVersion}. O arquivo não será convertido automaticamente.");
            current = migrator(current);
        }
        return current;
    }

    public string Save(TaskNoteDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var path = GetPath(document.Id);
        Save(path, document);
        return path;
    }

    public void Save(string path, TaskNoteDocument document) =>
        SaveIfUnchanged(path, document, expectedOnDisk: null, forceOverwrite: true);

    internal string SaveNew(TaskNoteDocument document, CancellationToken cancellationToken)
    {
        Validate(document);
        var path = GetPath(document.Id);
        var bytes = SerializeAndVerifyBytes(document);
        using var writeLock = AcquireWriteLock(path, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        WriteBytesAtomically(path, bytes, invokeInterceptor: true, overwrite: false, cancellationToken: cancellationToken);
        return path;
    }

    internal void SaveIfUnchanged(
        string path,
        TaskNoteDocument document,
        TaskNoteDocument? expectedOnDisk,
        bool forceOverwrite,
        CancellationToken cancellationToken = default)
    {
        Validate(document);
        var fullPath = DocumentPath(path);
        var bytes = SerializeAndVerifyBytes(document);

        using var writeLock = AcquireWriteLock(fullPath, cancellationToken);
        if (!forceOverwrite)
            EnsureDestinationUnchanged(fullPath, document, expectedOnDisk);

        cancellationToken.ThrowIfCancellationRequested();
        WriteBytesAtomically(fullPath, bytes, invokeInterceptor: true);
    }

    private void EnsureDestinationUnchanged(string path, TaskNoteDocument document, TaskNoteDocument? expectedOnDisk)
    {
        TaskNoteDocument? current;
        try
        {
            current = Load(path);
        }
        catch (FileNotFoundException)
        {
            current = null;
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException(
                "O arquivo de destino contém dados inválidos e não será sobrescrito automaticamente.", error);
        }

        if (expectedOnDisk != null)
        {
            if (!expectedOnDisk.Equals(current))
                throw new TaskNoteConcurrencyException(
                    "A nota foi alterada ou removida no disco. Recarregue o arquivo ou confirme a sobrescrita.");
        }
        else if (current != null && !current.Equals(document))
        {
            throw new TaskNoteConcurrencyException(
                "Já existe uma nota diferente no destino. Escolha outro arquivo ou confirme a sobrescrita.");
        }
    }

    private static FileStream AcquireWriteLock(string fullPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        // Keep the small lock file in place so every process locks the same file.
        // The operating system releases the handle even if a process terminates unexpectedly.
        var lockPath = fullPath + ".lock";
        var wait = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException error) when (IsLockContention(error))
            {
                if (wait.Elapsed >= TimeSpan.FromSeconds(5))
                    throw new IOException("Outra gravação da nota ainda está em andamento. Tente novamente.", error);

                cancellationToken.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(50));
            }
        }
    }

    private static bool IsLockContention(IOException error)
    {
        var code = error.HResult & 0xffff;
        return OperatingSystem.IsWindows()
            ? code is 32 or 33 // ERROR_SHARING_VIOLATION / ERROR_LOCK_VIOLATION
            : code is 11 or 35; // EAGAIN / EWOULDBLOCK on Unix
    }

    private static byte[] SerializeAndVerifyBytes(TaskNoteDocument document)
    {
        // Materialize and validate before touching the destination, including shared list contents.
        var bytes = JsonSerializer.SerializeToUtf8Bytes(document, JsonOptions);
        if (bytes.LongLength > MaximumFileBytes)
            throw new InvalidDataException("A nota excede o limite de 16 MiB.");
        var snapshot = JsonSerializer.Deserialize<TaskNoteDocument>(bytes, JsonOptions)
            ?? throw new InvalidDataException("Não foi possível preparar a nota para salvar.");
        Validate(snapshot);
        return bytes;
    }

    private void WriteBytesAtomically(
        string fullPath, byte[] bytes, bool invokeInterceptor, bool overwrite = true, CancellationToken cancellationToken = default)
    {
        var parent = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(parent);
        var temporary = Path.Combine(parent, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (invokeInterceptor)
                    WriteInterceptor?.Invoke(fullPath, bytes);
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            // The temporary file is on the same volume. The destination is never truncated first.
            cancellationToken.ThrowIfCancellationRequested();
            try { File.Move(temporary, fullPath, overwrite); }
            catch (IOException) when (!overwrite && File.Exists(fullPath))
            {
                throw new TaskNoteConcurrencyException("Já existe um arquivo no destino da nova tarefa.");
            }
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Enumerates all .manote files in <see cref="DirectoryPath"/>, returning valid documents and
    /// preserving any unreadable or invalid files without deleting or modifying them.
    /// </summary>
    public (IReadOnlyList<TaskNoteStoredEntry> Notes, IReadOnlyList<TaskNoteUnreadableEntry> Unreadable) LoadAll(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(DirectoryPath))
            return ([], []);

        var notes = new List<TaskNoteStoredEntry>();
        var unreadable = new List<TaskNoteUnreadableEntry>();

        foreach (var file in Directory.EnumerateFiles(DirectoryPath, "*" + FileExtension, SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fileName = Path.GetFileName(file);
            if (fileName.StartsWith('.')) continue;
            try
            {
                var doc = Load(file);
                var entry = new TaskNoteStoredEntry(Path.GetFullPath(file), doc);
                ListReadInterceptor?.Invoke(entry);
                notes.Add(entry);
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                unreadable.Add(new TaskNoteUnreadableEntry(Path.GetFullPath(file), error.Message));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return (notes.OrderByDescending(x => x.Document.UpdatedAt).ToArray(), unreadable);
    }

    public string GetRecoveryPath(Guid noteId)
    {
        if (noteId == Guid.Empty) throw new ArgumentException("A nota precisa de um identificador válido.", nameof(noteId));
        return Path.Combine(RecoveryDirectoryPath, $"{noteId:N}.recovery.json");
    }

    public void SaveRecovery(TaskNoteDocument document, string? targetPath = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!SaveRecovery(new TaskNoteRecoverySnapshot(document.Id, targetPath, DateTimeOffset.UtcNow, document.DeepCopy())))
            throw new IOException("Já existe um rascunho de recuperação mais recente.");
    }

    private bool SaveRecovery(TaskNoteRecoverySnapshot snapshot)
    {
        Validate(snapshot.Document);
        var targetPath = string.IsNullOrWhiteSpace(snapshot.TargetPath) ? null : DocumentPath(snapshot.TargetPath);
        var envelope = snapshot with { TargetPath = targetPath };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);
        if (bytes.LongLength > MaximumFileBytes)
            throw new InvalidDataException("O snapshot de recuperação excede o limite de 16 MiB.");
        var recoveryPath = GetRecoveryPath(snapshot.NoteId);
        using var writeLock = AcquireWriteLock(recoveryPath);

        // A delayed worker must not replace a draft captured later by another session.
        if (TryReadRecoveryFile(recoveryPath) is { } current && current.SavedAt > envelope.SavedAt)
            return current.Document.Equals(envelope.Document) &&
                string.Equals(current.TargetPath, envelope.TargetPath, StringComparison.OrdinalIgnoreCase);

        RecoveryWriteInterceptor?.Invoke(envelope);
        WriteBytesAtomically(recoveryPath, bytes, invokeInterceptor: false);
        return true;
    }

    public bool TrySaveRecovery(TaskNoteDocument document, string? targetPath = null)
    {
        try
        {
            SaveRecovery(document, targetPath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal bool TrySaveRecovery(TaskNoteRecoverySnapshot snapshot)
    {
        try
        {
            return SaveRecovery(snapshot);
        }
        catch
        {
            return false;
        }
    }

    public TaskNoteRecoverySnapshot? TryLoadRecovery(Guid noteId)
    {
        if (noteId == Guid.Empty) return null;
        return TryReadRecoveryFile(GetRecoveryPath(noteId));
    }

    public TaskNoteRecoverySnapshot? TryLoadRecoveryForPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var fullPath = DocumentPath(path);
        if (!Directory.Exists(RecoveryDirectoryPath)) return null;

        foreach (var file in Directory.EnumerateFiles(RecoveryDirectoryPath, "*.recovery.json", SearchOption.TopDirectoryOnly))
        {
            var snapshot = TryReadRecoveryFile(file);
            if (snapshot != null &&
                !string.IsNullOrWhiteSpace(snapshot.TargetPath) &&
                string.Equals(Path.GetFullPath(snapshot.TargetPath), fullPath, StringComparison.OrdinalIgnoreCase))
            {
                return snapshot;
            }
        }
        return null;
    }

    private static TaskNoteRecoverySnapshot? TryReadRecoveryFile(string recoveryFile)
    {
        if (!File.Exists(recoveryFile)) return null;
        try
        {
            using var stream = new FileStream(recoveryFile, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length == 0 || stream.Length > MaximumFileBytes) return null;
            var snapshot = JsonSerializer.Deserialize<TaskNoteRecoverySnapshot>(stream, JsonOptions);
            if (snapshot?.Document == null || snapshot.NoteId != snapshot.Document.Id) return null;
            Validate(snapshot.Document);
            return snapshot with { Document = snapshot.Document.DeepCopy() };
        }
        catch
        {
            return null;
        }
    }

    public void ClearRecovery(Guid noteId) => ClearRecovery(noteId, matches: null);

    internal void ClearMatchingRecovery(TaskNoteDocument document) =>
        ClearRecovery(document.Id, snapshot => snapshot.Document.Equals(document));

    internal void DiscardRecovery(TaskNoteRecoverySnapshot snapshot) =>
        ClearRecovery(snapshot.NoteId, current => current == snapshot);

    private void ClearRecovery(Guid noteId, Predicate<TaskNoteRecoverySnapshot>? matches)
    {
        if (noteId == Guid.Empty) return;
        var recoveryPath = GetRecoveryPath(noteId);
        try
        {
            if (!File.Exists(recoveryPath))
                return;

            using var writeLock = AcquireWriteLock(recoveryPath);
            if (matches == null || (TryReadRecoveryFile(recoveryPath) is { } current && matches(current)))
                File.Delete(recoveryPath);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static string ExportMarkdown(TaskNoteDocument document)
    {
        Validate(document);
        var sb = new StringBuilder();
        sb.Append("# ").AppendLine(document.Title.Trim());
        sb.AppendLine();

        var statusLabel = document.Status switch
        {
            TaskNoteStatus.Todo => "A fazer (todo)",
            TaskNoteStatus.InProgress => "Em andamento (in_progress)",
            TaskNoteStatus.Completed => "Concluída (completed)",
            _ => document.Status.ToString()
        };

        sb.Append("- **Status:** ").AppendLine(statusLabel);
        sb.Append("- **Progresso:** ").AppendLine(document.ProgressText);
        sb.Append("- **Criada em:** ").AppendLine(document.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz"));
        sb.Append("- **Atualizada em:** ").AppendLine(document.UpdatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz"));
        if (document.CompletedAt is { } completedAt)
            sb.Append("- **Concluída em:** ").AppendLine(completedAt.ToString("yyyy-MM-dd HH:mm:ss zzz"));

        if (!string.IsNullOrWhiteSpace(document.Description))
        {
            sb.AppendLine();
            sb.AppendLine("## Descrição");
            sb.AppendLine();
            sb.AppendLine(document.Description.TrimEnd());
        }

        sb.AppendLine();
        sb.AppendLine("## Checklist");
        sb.AppendLine();
        if (document.Checklist.Count == 0)
        {
            sb.AppendLine("_Nenhum item no checklist._");
        }
        else
        {
            foreach (var item in document.Checklist)
            {
                var checkbox = item.Done ? "- [x] " : "- [ ] ";
                sb.Append(checkbox).Append(item.Text);
                if (!string.IsNullOrWhiteSpace(item.Code))
                    sb.Append(" (").Append(item.Code).Append(')');
                if (!string.IsNullOrWhiteSpace(item.Description))
                    sb.Append(" — ").Append(item.Description);
                sb.AppendLine();
            }
        }

        sb.AppendLine();
        sb.AppendLine("## Anotações");
        sb.AppendLine();
        if (string.IsNullOrWhiteSpace(document.Notes))
            sb.AppendLine("_Sem anotações._");
        else
            sb.AppendLine(document.Notes.TrimEnd());

        if (document.Images is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("## Imagens Vinculadas");
            sb.AppendLine();
            foreach (var img in document.Images)
            {
                sb.Append("- **").Append(img.Title).Append("** (")
                  .Append(img.Width).Append('×').Append(img.Height).Append(" px, ")
                  .Append(img.LayerCount).Append(" camada(s)) — `")
                  .Append(img.FilePath).AppendLine("`");
            }
        }

        if (document.ExecutionLog.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Registros de Execução");
            sb.AppendLine();
            foreach (var entry in document.ExecutionLog)
            {
                sb.Append("- **[").Append(entry.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz")).Append("]** ")
                  .AppendLine(entry.Text);
            }
        }

        return sb.ToString();
    }

    public Task ExportMarkdownToFileAsync(string path, TaskNoteDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var fullPath = GetMarkdownExportPath(path);
        var snapshot = document.DeepCopy();
        return Task.Run(() => WriteMarkdownSnapshot(fullPath, snapshot));
    }

    public void ExportMarkdownToFile(string path, TaskNoteDocument document) =>
        WriteMarkdownSnapshot(GetMarkdownExportPath(path), document);

    private static string GetMarkdownExportPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var extension = Path.GetExtension(fullPath.TrimEnd(' ', '.'));
        if (string.Equals(extension, FileExtension, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(extension, ".maimage", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Escolha um arquivo Markdown fora dos formatos .manote e .maimage.", nameof(path));
        }

        return fullPath;
    }

    private void WriteMarkdownSnapshot(string fullPath, TaskNoteDocument document)
    {
        var markdown = ExportMarkdown(document);
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(markdown);
        WriteBytesAtomically(fullPath, bytes, invokeInterceptor: true);
    }

    public static void Validate(TaskNoteDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        CheckVersion(document.SchemaVersion);
        if (document.Id == Guid.Empty) throw new InvalidDataException("Identificador de nota inválido.");
        CheckText(document.Title, "Título", 500, required: true);
        CheckText(document.Description, "Descrição", 1_000_000);
        CheckText(document.Notes, "Anotações", 4_000_000);
        if (document.NotesRtf is { } rtf)
            CheckText(rtf, "Anotações formatadas", 8_000_000, required: true);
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
            CheckText(item.Code ?? "", "Código da etapa", 32, required: false);
            CheckText(item.Description ?? "", "Descrição da etapa", 20_000, required: false);
            CheckText(item.Color ?? "", "Cor da etapa", 32, required: false);
        }
        foreach (var entry in document.ExecutionLog)
        {
            if (entry == null || entry.Id == Guid.Empty || !ids.Add(entry.Id))
                throw new InvalidDataException("Registro de execução vazio ou com identificador duplicado/inválido.");
            CheckText(entry.Text, "Registro de execução", 1_000_000, required: true);
            if (entry.CreatedAt < document.CreatedAt || entry.CreatedAt > document.UpdatedAt)
                throw new InvalidDataException("Data do registro de execução fora do período da nota.");
        }
        if (document.Images == null || document.Images.Count > 1_000)
            throw new InvalidDataException("Lista de imagens vinculadas inválida (máximo de 1.000 imagens).");
        var imageIds = new HashSet<Guid>();
        foreach (var img in document.Images)
        {
            if (img == null || img.Id == Guid.Empty || !imageIds.Add(img.Id))
                throw new InvalidDataException("Imagem vinculada vazia ou com identificador duplicado/inválido.");
            CheckText(img.Title, "Título da imagem", 300, required: true);
            CheckText(img.FilePath, "Caminho da imagem", 2048, required: true);
            if (img.Width is < 1 or > 8192 || img.Height is < 1 or > 8192 || img.LayerCount < 0)
                throw new InvalidDataException("Dimensões ou quantidade de camadas da imagem vinculada inválidas.");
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

    public static string NormalizeDocumentPath(string path) => DocumentPath(path);

    private static string DocumentPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        if (!Path.GetExtension(fullPath).Equals(FileExtension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("O arquivo deve usar a extensão .manote.", nameof(path));
        return fullPath;
    }
}
