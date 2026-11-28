using System.IO;
using MaestriniDev.Models;

namespace MaestriniDev.Services;

public enum TaskNoteSaveState
{
    Unsaved,
    Saving,
    Saved,
    Failed
}

public sealed class TaskNoteConcurrencyException(string message) : IOException(message);

/// <summary>
/// Centralizes state, undo/redo history, dirty tracking, concurrency protection,
/// recovery snapshots and persistence for a single Task Note (.manote).
/// </summary>
public sealed class TaskNoteSession : IDisposable
{
    public const int MaxHistoryDepth = 100;

    private static readonly Lock RegistryLock = new();
    private static readonly Dictionary<Guid, TaskNoteSession> ActiveById = [];
    private static readonly Dictionary<string, TaskNoteSession> ActiveByPath = new(StringComparer.OrdinalIgnoreCase);

    private readonly TaskNoteStore _store;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly Lock _stateLock = new();
    private readonly List<TaskNoteDocument> _undoStack = [];
    private readonly List<TaskNoteDocument> _redoStack = [];
    private readonly HashSet<object> _attachedViews = [];

    private TaskNoteDocument _document;
    private TaskNoteDocument? _lastSavedDocument;
    private TaskNoteDocument? _diskBaselineDocument;
    private string? _filePath;
    private TaskNoteSaveState _saveState;
    private string? _lastSaveError;
    private bool _hasExternalConflict;
    private TaskNoteDocument? _pendingRecoveryDocument;
    private Task<bool>? _activeSaveTask;
    private bool _isShared;
    private bool _notifying;
    private bool _disposed;

    public TaskNoteStore Store => _store;

    public TaskNoteDocument Document
    {
        get { lock (_stateLock) return _document; }
    }

    public string? FilePath
    {
        get { lock (_stateLock) return _filePath; }
    }

    public TaskNoteSaveState SaveState
    {
        get { lock (_stateLock) return _saveState; }
    }

    public string SaveStateText => SaveState switch
    {
        TaskNoteSaveState.Saving => "Salvando",
        TaskNoteSaveState.Saved => "Salvo",
        TaskNoteSaveState.Failed => "Falha ao salvar",
        _ => "Alterações pendentes"
    };

    public string? LastSaveError
    {
        get { lock (_stateLock) return _lastSaveError; }
    }

    public bool HasExternalConflict
    {
        get { lock (_stateLock) return _hasExternalConflict; }
    }

    public bool HasPendingRecovery
    {
        get { lock (_stateLock) return _pendingRecoveryDocument != null; }
    }

    public TaskNoteDocument? PendingRecoveryDocument
    {
        get { lock (_stateLock) return _pendingRecoveryDocument; }
    }

    public bool IsDirty
    {
        get
        {
            lock (_stateLock)
            {
                return _lastSavedDocument == null || !_document.Equals(_lastSavedDocument);
            }
        }
    }

    public bool IsSaving
    {
        get { lock (_stateLock) return _saveState == TaskNoteSaveState.Saving; }
    }

    public bool CanUndo
    {
        get { lock (_stateLock) return _undoStack.Count > 0; }
    }

    public bool CanRedo
    {
        get { lock (_stateLock) return _redoStack.Count > 0; }
    }

    public int AttachedViewCount
    {
        get { lock (_stateLock) return _attachedViews.Count; }
    }

    public int CompletedChecklistCount => Document.CompletedChecklistCount;
    public int TotalChecklistCount => Document.TotalChecklistCount;
    public double ProgressRatio => Document.ProgressRatio;
    public string ProgressSummary => Document.ProgressText;

    public event EventHandler? Changed;

    public TaskNoteSession(
        TaskNoteStore? store = null,
        TaskNoteDocument? initialDocument = null,
        string? filePath = null,
        bool isAlreadySavedOnDisk = false)
    {
        _store = store ?? new TaskNoteStore();
        var doc = (initialDocument ?? TaskNoteDocument.Create()).DeepCopy();
        TaskNoteStore.Validate(doc);

        _document = doc;
        _filePath = string.IsNullOrWhiteSpace(filePath) ? null : TaskNoteStore.NormalizeDocumentPath(filePath);

        if (isAlreadySavedOnDisk)
        {
            _lastSavedDocument = doc.DeepCopy();
            _diskBaselineDocument = doc.DeepCopy();
            _saveState = TaskNoteSaveState.Saved;
        }
        else
        {
            _lastSavedDocument = null;
            _diskBaselineDocument = null;
            _saveState = TaskNoteSaveState.Unsaved;
        }

        CheckForExistingRecovery();
    }

    /// <summary>
    /// Creates a new unsaved session and registers it in the shared active session table.
    /// </summary>
    public static TaskNoteSession CreateNew(TaskNoteStore? store = null, string title = "Nova nota de tarefa", string description = "", string notes = "")
    {
        var actualStore = store ?? new TaskNoteStore();
        var doc = TaskNoteDocument.Create(title, description, notes);
        var session = new TaskNoteSession(actualStore, doc, filePath: null, isAlreadySavedOnDisk: false);
        RegisterShared(session);
        return session;
    }

    /// <summary>
    /// Creates a new TaskNoteSession from an existing plain text/code editor document,
    /// preserving 100% of the original content inside <see cref="TaskNoteDocument.Notes"/>.
    /// </summary>
    public static TaskNoteSession CreateFromTextDocument(TaskNoteStore? store, string? suggestedTitle, string originalText, string? notesRtf = null)
    {
        var actualStore = store ?? new TaskNoteStore();
        var doc = TaskNoteDocument.FromTextContent(suggestedTitle, originalText, notesRtf);
        var session = new TaskNoteSession(actualStore, doc, filePath: null, isAlreadySavedOnDisk: false);
        RegisterShared(session);
        return session;
    }

    /// <summary>
    /// Opens a .manote file or returns the already active shared session if the same note is already open in another window.
    /// </summary>
    public static TaskNoteSession OpenShared(string path, TaskNoteStore? store = null)
    {
        var actualStore = store ?? new TaskNoteStore();
        var fullPath = TaskNoteStore.NormalizeDocumentPath(path);

        lock (RegistryLock)
        {
            if (ActiveByPath.TryGetValue(fullPath, out var existingByPath) && !existingByPath._disposed)
                return existingByPath;
        }

        if (!File.Exists(fullPath))
        {
            var pathRecovery = actualStore.TryLoadRecoveryForPath(fullPath);
            if (pathRecovery != null)
            {
                lock (RegistryLock)
                {
                    if (ActiveById.TryGetValue(pathRecovery.NoteId, out var activeRecovered) && !activeRecovered._disposed)
                        return activeRecovered;

                    var recoveredSession = new TaskNoteSession(actualStore, pathRecovery.Document, fullPath, isAlreadySavedOnDisk: false);
                    recoveredSession._pendingRecoveryDocument = pathRecovery.Document.DeepCopy();
                    RegisterSharedLocked(recoveredSession);
                    return recoveredSession;
                }
            }
        }

        var loaded = actualStore.Load(fullPath);

        lock (RegistryLock)
        {
            if (ActiveById.TryGetValue(loaded.Id, out var existingById) && !existingById._disposed)
            {
                if (existingById.FilePath == null)
                {
                    existingById.UpdateFilePathRegistration(fullPath);
                }
                return existingById;
            }

            var session = new TaskNoteSession(actualStore, loaded, fullPath, isAlreadySavedOnDisk: true);
            RegisterSharedLocked(session);
            return session;
        }
    }

    /// <summary>
    /// Opens a note by Id from the store's default directory, or returns the active shared session if already open.
    /// </summary>
    public static TaskNoteSession OpenShared(Guid noteId, TaskNoteStore? store = null)
    {
        var actualStore = store ?? new TaskNoteStore();
        lock (RegistryLock)
        {
            if (ActiveById.TryGetValue(noteId, out var existing) && !existing._disposed)
                return existing;
        }

        var path = actualStore.GetPath(noteId);
        if (File.Exists(path))
            return OpenShared(path, actualStore);

        var recovery = actualStore.TryLoadRecovery(noteId);
        if (recovery != null)
        {
            var recoveredSession = new TaskNoteSession(actualStore, recovery.Document, recovery.TargetPath ?? path, isAlreadySavedOnDisk: false);
            RegisterShared(recoveredSession);
            return recoveredSession;
        }

        throw new FileNotFoundException("A nota solicitada não foi encontrada.", path);
    }

    /// <summary>
    /// Loads a .manote file into a new isolated session instance (useful for testing multi-session optimistic concurrency on the same file).
    /// </summary>
    public static TaskNoteSession LoadIsolated(string path, TaskNoteStore? store = null)
    {
        var actualStore = store ?? new TaskNoteStore();
        var fullPath = TaskNoteStore.NormalizeDocumentPath(path);
        if (!File.Exists(fullPath))
        {
            var pathRecovery = actualStore.TryLoadRecoveryForPath(fullPath);
            if (pathRecovery != null)
            {
                var recoveredSession = new TaskNoteSession(actualStore, pathRecovery.Document, fullPath, isAlreadySavedOnDisk: false);
                recoveredSession._pendingRecoveryDocument = pathRecovery.Document.DeepCopy();
                return recoveredSession;
            }
        }

        var loaded = actualStore.Load(fullPath);
        return new TaskNoteSession(actualStore, loaded, fullPath, isAlreadySavedOnDisk: true);
    }

    public static TaskNoteSession? TryGetActiveSession(Guid noteId)
    {
        lock (RegistryLock)
        {
            return ActiveById.TryGetValue(noteId, out var session) && !session._disposed ? session : null;
        }
    }

    public void AttachView(object view)
    {
        ArgumentNullException.ThrowIfNull(view);
        lock (_stateLock)
        {
            _attachedViews.Add(view);
        }
        if (_isShared)
        {
            RegisterShared(this);
        }
    }

    public void DetachView(object view)
    {
        ArgumentNullException.ThrowIfNull(view);
        bool hasRemainingViews;
        lock (_stateLock)
        {
            _attachedViews.Remove(view);
            hasRemainingViews = _attachedViews.Count > 0;
        }
        if (_isShared && !hasRemainingViews)
        {
            UnregisterShared(this);
        }
    }

    private static void RegisterShared(TaskNoteSession session)
    {
        lock (RegistryLock)
        {
            RegisterSharedLocked(session);
        }
    }

    private static void RegisterSharedLocked(TaskNoteSession session)
    {
        session._isShared = true;
        ActiveById[session.Document.Id] = session;
        if (!string.IsNullOrWhiteSpace(session.FilePath))
            ActiveByPath[session.FilePath] = session;
    }

    private static void UnregisterShared(TaskNoteSession session)
    {
        lock (RegistryLock)
        {
            if (ActiveById.TryGetValue(session.Document.Id, out var current) && ReferenceEquals(current, session))
                ActiveById.Remove(session.Document.Id);

            if (!string.IsNullOrWhiteSpace(session.FilePath) &&
                ActiveByPath.TryGetValue(session.FilePath, out var currentByPath) &&
                ReferenceEquals(currentByPath, session))
            {
                ActiveByPath.Remove(session.FilePath);
            }
        }
    }

    private void UpdateFilePathRegistration(string newFullPath)
    {
        if (!_isShared)
        {
            lock (_stateLock)
            {
                _filePath = newFullPath;
            }
            return;
        }

        lock (RegistryLock)
        {
            if (!string.IsNullOrWhiteSpace(_filePath) &&
                ActiveByPath.TryGetValue(_filePath, out var oldSession) &&
                ReferenceEquals(oldSession, this))
            {
                ActiveByPath.Remove(_filePath);
            }
            lock (_stateLock)
            {
                _filePath = newFullPath;
            }
            ActiveByPath[newFullPath] = this;
        }
    }

    private void CheckForExistingRecovery()
    {
        lock (_stateLock)
        {
            var recovery = _store.TryLoadRecovery(_document.Id)
                ?? (_filePath != null ? _store.TryLoadRecoveryForPath(_filePath) : null);

            if (recovery != null && !recovery.Document.Equals(_document))
            {
                _pendingRecoveryDocument = recovery.Document.DeepCopy();
            }
            else
            {
                _pendingRecoveryDocument = null;
            }
        }
    }

    /// <summary>
    /// Restores pending changes found in the recovery snapshot into the active session.
    /// Can be undone via <see cref="Undo"/>.
    /// </summary>
    public bool RecoverPendingChanges(object? source = null)
    {
        lock (_stateLock)
        {
            if (_pendingRecoveryDocument == null) return false;
            var recovered = _pendingRecoveryDocument.DeepCopy();
            _pendingRecoveryDocument = null;
            PushUndoLocked(_document);
            _redoStack.Clear();
            _document = recovered;
            UpdateDirtyStateAfterEditLocked();
        }
        NotifyChanged(source);
        return true;
    }

    public void DiscardPendingRecovery(object? source = null)
    {
        Guid noteId;
        lock (_stateLock)
        {
            _pendingRecoveryDocument = null;
            noteId = _document.Id;
        }
        _store.ClearRecovery(noteId);
        NotifyChanged(source);
    }

    #region Mutations (Centralized State & History)

    public void SetTitle(string title, object? source = null)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("O título da nota não pode ficar em branco.", nameof(title));
        var normalized = title.Trim();
        if (normalized.Length > 500)
            throw new InvalidDataException("Título inválido: limite de 500 caracteres.");

        ApplyMutation(doc =>
        {
            if (string.Equals(doc.Title, normalized, StringComparison.Ordinal)) return doc;
            return doc with
            {
                Title = normalized,
                UpdatedAt = NextTimestamp(doc)
            };
        }, source);
    }

    public void SetDescription(string description, object? source = null)
    {
        ArgumentNullException.ThrowIfNull(description);
        if (description.Length > 1_000_000)
            throw new InvalidDataException("Descrição inválida: limite de 1.000.000 caracteres.");

        ApplyMutation(doc =>
        {
            if (string.Equals(doc.Description, description, StringComparison.Ordinal)) return doc;
            return doc with
            {
                Description = description,
                UpdatedAt = NextTimestamp(doc)
            };
        }, source);
    }

    public void SetNotes(string notes, object? source = null) => SetNotesContent(notes, null, source);

    public void SetNotesContent(string notes, string? rtf, object? source = null)
    {
        ArgumentNullException.ThrowIfNull(notes);
        if (notes.Length > 4_000_000)
            throw new InvalidDataException("Anotações inválidas: limite de 4.000.000 caracteres.");
        if (rtf is { Length: > 8_000_000 })
            throw new InvalidDataException("Anotações formatadas inválidas: limite de 8.000.000 caracteres.");

        ApplyMutation(doc =>
        {
            if (string.Equals(doc.Notes, notes, StringComparison.Ordinal) &&
                string.Equals(doc.NotesRtf, rtf, StringComparison.Ordinal)) return doc;
            return doc with
            {
                Notes = notes,
                NotesRtf = rtf,
                UpdatedAt = NextTimestamp(doc)
            };
        }, source);
    }

    /// <summary>
    /// Explicitly updates the note status. This is the only mechanism that can mark a note as Completed.
    /// Completing all checklist items never calls this automatically.
    /// </summary>
    public void SetStatus(TaskNoteStatus status, object? source = null)
    {
        if (!Enum.IsDefined(status))
            throw new ArgumentOutOfRangeException(nameof(status), "Status de nota inválido.");

        ApplyMutation(doc =>
        {
            if (doc.Status == status) return doc;
            var now = NextTimestamp(doc);
            DateTimeOffset? completedAt = status == TaskNoteStatus.Completed
                ? (doc.CompletedAt ?? now)
                : null;
            return doc with
            {
                Status = status,
                UpdatedAt = now,
                CompletedAt = completedAt
            };
        }, source);
    }

    public void CompleteNote(object? source = null) => SetStatus(TaskNoteStatus.Completed, source);

    public TaskNoteChecklistItem AddChecklistItem(string text, object? source = null) =>
        AddChecklistItem(text, code: "", description: "", color: "#0EA5E9", explicitId: null, source: source);

    public TaskNoteChecklistItem AddChecklistItem(
        string text,
        string code,
        string description,
        string color = "#0EA5E9",
        Guid? explicitId = null,
        object? source = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("O texto do item do checklist não pode ficar vazio.", nameof(text));
        var normalizedText = text.Trim();
        if (normalizedText.Length > 20_000)
            throw new InvalidDataException("Texto da tarefa inválido: limite de 20.000 caracteres.");

        var normalizedCode = (code ?? "").Trim();
        if (normalizedCode.Length > 32)
            throw new InvalidDataException("Código da etapa inválido: limite de 32 caracteres.");

        var normalizedDescription = description ?? "";
        if (normalizedDescription.Length > 20_000)
            throw new InvalidDataException("Descrição da etapa inválida: limite de 20.000 caracteres.");

        var normalizedColor = string.IsNullOrWhiteSpace(color) ? "#0EA5E9" : color.Trim();
        if (normalizedColor.Length > 32)
            throw new InvalidDataException("Cor da etapa inválida: limite de 32 caracteres.");

        if (explicitId is { } id && id == Guid.Empty)
            throw new ArgumentException("Identificador da etapa inválido.", nameof(explicitId));

        var newItem = new TaskNoteChecklistItem
        {
            Id = explicitId ?? Guid.NewGuid(),
            Text = normalizedText,
            Done = false,
            Code = normalizedCode,
            Description = normalizedDescription,
            Color = normalizedColor
        };

        ApplyMutation(doc =>
        {
            if (doc.Checklist.Count >= 10_000)
                throw new InvalidDataException("Checklist atingiu o limite máximo de 10.000 itens.");
            var list = doc.Checklist.ToList();
            list.Add(newItem);
            return doc with
            {
                Checklist = list.ToArray(),
                UpdatedAt = NextTimestamp(doc)
            };
        }, source);

        return newItem;
    }

    public bool UpdateChecklistItemText(Guid itemId, string newText, object? source = null)
    {
        if (string.IsNullOrWhiteSpace(newText))
            throw new ArgumentException("O texto do item do checklist não pode ficar vazio.", nameof(newText));
        var normalized = newText.Trim();
        if (normalized.Length > 20_000)
            throw new InvalidDataException("Texto da tarefa inválido: limite de 20.000 caracteres.");

        var updated = false;
        ApplyMutation(doc =>
        {
            var list = doc.Checklist.ToList();
            var index = list.FindIndex(x => x.Id == itemId);
            if (index < 0 || string.Equals(list[index].Text, normalized, StringComparison.Ordinal))
                return doc;

            list[index] = list[index] with { Text = normalized };
            updated = true;
            return doc with
            {
                Checklist = list.ToArray(),
                UpdatedAt = NextTimestamp(doc)
            };
        }, source);

        return updated;
    }

    public bool UpdateChecklistItemDetails(
        Guid itemId,
        string text,
        string code,
        string description,
        string color,
        object? source = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("O texto do item do checklist não pode ficar vazio.", nameof(text));
        var normalizedText = text.Trim();
        if (normalizedText.Length > 20_000)
            throw new InvalidDataException("Texto da tarefa inválido: limite de 20.000 caracteres.");

        var normalizedCode = (code ?? "").Trim();
        if (normalizedCode.Length > 32)
            throw new InvalidDataException("Código da etapa inválido: limite de 32 caracteres.");

        var normalizedDescription = description ?? "";
        if (normalizedDescription.Length > 20_000)
            throw new InvalidDataException("Descrição da etapa inválida: limite de 20.000 caracteres.");

        var normalizedColor = string.IsNullOrWhiteSpace(color) ? "#0EA5E9" : color.Trim();
        if (normalizedColor.Length > 32)
            throw new InvalidDataException("Cor da etapa inválida: limite de 32 caracteres.");

        var updated = false;
        ApplyMutation(doc =>
        {
            var list = doc.Checklist.ToList();
            var index = list.FindIndex(x => x.Id == itemId);
            if (index < 0)
                return doc;

            var current = list[index];
            if (string.Equals(current.Text, normalizedText, StringComparison.Ordinal) &&
                string.Equals(current.Code ?? "", normalizedCode, StringComparison.Ordinal) &&
                string.Equals(current.Description ?? "", normalizedDescription, StringComparison.Ordinal) &&
                string.Equals(current.Color ?? "#0EA5E9", normalizedColor, StringComparison.Ordinal))
            {
                return doc;
            }

            list[index] = current with
            {
                Text = normalizedText,
                Code = normalizedCode,
                Description = normalizedDescription,
                Color = normalizedColor
            };
            updated = true;
            return doc with
            {
                Checklist = list.ToArray(),
                UpdatedAt = NextTimestamp(doc)
            };
        }, source);

        return updated;
    }

    public TaskNoteImageLink AddOrUpdateImageLink(TaskNoteImageLink link, object? source = null)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (link.Id == Guid.Empty)
            throw new ArgumentException("A imagem vinculada precisa de um identificador válido.", nameof(link));

        var normalizedTitle = link.Title?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(normalizedTitle) || normalizedTitle.Length > 300)
            throw new InvalidDataException("Título da imagem inválido: limite de 300 caracteres.");

        var normalizedPath = link.FilePath?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(normalizedPath) || normalizedPath.Length > 2048)
            throw new InvalidDataException("Caminho da imagem inválido: limite de 2.048 caracteres.");

        if (link.Width is < 1 or > 8192 || link.Height is < 1 or > 8192 || link.LayerCount < 0)
            throw new InvalidDataException("Dimensões ou quantidade de camadas da imagem vinculada inválidas.");

        var normalizedLink = link with
        {
            Title = normalizedTitle,
            FilePath = normalizedPath,
            UpdatedAt = link.UpdatedAt == default ? DateTimeOffset.UtcNow : link.UpdatedAt
        };

        ApplyMutation(doc =>
        {
            var list = (doc.Images ?? []).ToList();
            var index = list.FindIndex(x => x.Id == normalizedLink.Id);
            if (index >= 0)
            {
                if (list[index].Equals(normalizedLink))
                    return doc;
                list[index] = normalizedLink;
            }
            else
            {
                if (list.Count >= 1_000)
                    throw new InvalidDataException("Lista de imagens vinculadas atingiu o limite máximo de 1.000 imagens.");
                list.Add(normalizedLink);
            }

            return doc with
            {
                Images = list.ToArray(),
                UpdatedAt = NextTimestamp(doc)
            };
        }, source);

        return normalizedLink;
    }

    public bool RemoveImageLink(Guid imageId, object? source = null)
    {
        if (imageId == Guid.Empty) return false;

        var removed = false;
        ApplyMutation(doc =>
        {
            var list = (doc.Images ?? []).ToList();
            var index = list.FindIndex(x => x.Id == imageId);
            if (index < 0) return doc;

            list.RemoveAt(index);
            removed = true;
            return doc with
            {
                Images = list.ToArray(),
                UpdatedAt = NextTimestamp(doc)
            };
        }, source);

        return removed;
    }

    /// <summary>
    /// Marks or unmarks a checklist item.
    /// IMPORTANT: Marking all items as done does NOT automatically complete the note.
    /// </summary>
    public bool SetChecklistItemDone(Guid itemId, bool done, object? source = null)
    {
        var updated = false;
        ApplyMutation(doc =>
        {
            var list = doc.Checklist.ToList();
            var index = list.FindIndex(x => x.Id == itemId);
            if (index < 0 || list[index].Done == done)
                return doc;

            list[index] = list[index] with { Done = done };
            updated = true;
            return doc with
            {
                Checklist = list.ToArray(),
                UpdatedAt = NextTimestamp(doc)
            };
        }, source);

        return updated;
    }

    public bool ToggleChecklistItem(Guid itemId, object? source = null)
    {
        var toggled = false;
        ApplyMutation(doc =>
        {
            var list = doc.Checklist.ToList();
            var index = list.FindIndex(x => x.Id == itemId);
            if (index < 0) return doc;

            list[index] = list[index] with { Done = !list[index].Done };
            toggled = true;
            return doc with
            {
                Checklist = list.ToArray(),
                UpdatedAt = NextTimestamp(doc)
            };
        }, source);

        return toggled;
    }

    public bool RemoveChecklistItem(Guid itemId, object? source = null)
    {
        var removed = false;
        ApplyMutation(doc =>
        {
            var list = doc.Checklist.ToList();
            var index = list.FindIndex(x => x.Id == itemId);
            if (index < 0) return doc;

            list.RemoveAt(index);
            removed = true;
            return doc with
            {
                Checklist = list.ToArray(),
                UpdatedAt = NextTimestamp(doc)
            };
        }, source);

        return removed;
    }

    public bool MoveChecklistItem(Guid itemId, int targetIndex, object? source = null)
    {
        var moved = false;
        ApplyMutation(doc =>
        {
            var list = doc.Checklist.ToList();
            var currentIndex = list.FindIndex(x => x.Id == itemId);
            if (currentIndex < 0 || list.Count <= 1) return doc;

            var clampedTarget = Math.Clamp(targetIndex, 0, list.Count - 1);
            if (currentIndex == clampedTarget) return doc;

            var item = list[currentIndex];
            list.RemoveAt(currentIndex);
            list.Insert(clampedTarget, item);
            moved = true;
            return doc with
            {
                Checklist = list.ToArray(),
                UpdatedAt = NextTimestamp(doc)
            };
        }, source);

        return moved;
    }

    public bool MoveChecklistItemUp(Guid itemId, object? source = null)
    {
        int currentIndex;
        lock (_stateLock)
        {
            currentIndex = _document.Checklist.ToList().FindIndex(x => x.Id == itemId);
        }
        return currentIndex > 0 && MoveChecklistItem(itemId, currentIndex - 1, source);
    }

    public bool MoveChecklistItemDown(Guid itemId, object? source = null)
    {
        int currentIndex;
        int count;
        lock (_stateLock)
        {
            var list = _document.Checklist;
            count = list.Count;
            currentIndex = list.ToList().FindIndex(x => x.Id == itemId);
        }
        return currentIndex >= 0 && currentIndex < count - 1 && MoveChecklistItem(itemId, currentIndex + 1, source);
    }

    public TaskNoteExecutionEntry AddExecutionLogEntry(string text, DateTimeOffset? timestamp = null, object? source = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("A descrição do registro de execução não pode ficar vazia.", nameof(text));
        var normalized = text.Trim();
        if (normalized.Length > 1_000_000)
            throw new InvalidDataException("Registro de execução inválido: limite de 1.000.000 caracteres.");

        TaskNoteExecutionEntry? created = null;
        ApplyMutation(doc =>
        {
            if (doc.ExecutionLog.Count >= 10_000)
                throw new InvalidDataException("Registros de execução atingiram o limite máximo de 10.000 entradas.");

            var now = NextTimestamp(doc);
            var entryTime = timestamp ?? now;
            if (entryTime < doc.CreatedAt) entryTime = doc.CreatedAt;
            var updatedAt = now >= entryTime ? now : entryTime;

            created = new TaskNoteExecutionEntry
            {
                Id = Guid.NewGuid(),
                CreatedAt = entryTime,
                Text = normalized
            };

            var log = doc.ExecutionLog.ToList();
            log.Add(created);
            return doc with
            {
                ExecutionLog = log.ToArray(),
                UpdatedAt = updatedAt
            };
        }, source);

        return created!;
    }

    public bool Undo(object? source = null)
    {
        TaskNoteDocument? snapshotToRecover = null;
        string? targetPath = null;
        lock (_stateLock)
        {
            if (_undoStack.Count == 0) return false;
            var previous = _undoStack[^1];
            _undoStack.RemoveAt(_undoStack.Count - 1);
            _redoStack.Add(_document.DeepCopy());
            _document = previous.DeepCopy();
            UpdateDirtyStateAfterEditLocked();
            if (_lastSavedDocument == null || !_document.Equals(_lastSavedDocument))
            {
                snapshotToRecover = _document.DeepCopy();
                targetPath = _filePath;
            }
        }

        if (snapshotToRecover != null)
            _store.TrySaveRecovery(snapshotToRecover, targetPath);
        else
            _store.ClearRecovery(Document.Id);

        NotifyChanged(source);
        return true;
    }

    public bool Redo(object? source = null)
    {
        TaskNoteDocument? snapshotToRecover = null;
        string? targetPath = null;
        lock (_stateLock)
        {
            if (_redoStack.Count == 0) return false;
            var next = _redoStack[^1];
            _redoStack.RemoveAt(_redoStack.Count - 1);
            PushUndoLocked(_document);
            _document = next.DeepCopy();
            UpdateDirtyStateAfterEditLocked();
            if (_lastSavedDocument == null || !_document.Equals(_lastSavedDocument))
            {
                snapshotToRecover = _document.DeepCopy();
                targetPath = _filePath;
            }
        }

        if (snapshotToRecover != null)
            _store.TrySaveRecovery(snapshotToRecover, targetPath);
        else
            _store.ClearRecovery(Document.Id);

        NotifyChanged(source);
        return true;
    }

    private void ApplyMutation(Func<TaskNoteDocument, TaskNoteDocument> mutator, object? source)
    {
        TaskNoteDocument snapshotForRecovery;
        string? targetPath;
        lock (_stateLock)
        {
            var current = _document;
            var updated = mutator(current);
            if (ReferenceEquals(updated, current) || updated.Equals(current))
                return;

            TaskNoteStore.Validate(updated);
            PushUndoLocked(current);
            _redoStack.Clear();
            _document = updated.DeepCopy();
            UpdateDirtyStateAfterEditLocked();
            snapshotForRecovery = _document.DeepCopy();
            targetPath = _filePath;
        }

        // Persist a recovery snapshot on every uncommitted edit so crashes or unexpected closures never lose data.
        _store.TrySaveRecovery(snapshotForRecovery, targetPath);
        NotifyChanged(source);
    }

    private void PushUndoLocked(TaskNoteDocument snapshot)
    {
        _undoStack.Add(snapshot.DeepCopy());
        if (_undoStack.Count > MaxHistoryDepth)
            _undoStack.RemoveAt(0);
    }

    private void UpdateDirtyStateAfterEditLocked()
    {
        var isClean = _lastSavedDocument != null && _document.Equals(_lastSavedDocument) && !_hasExternalConflict;
        if (_saveState != TaskNoteSaveState.Saving)
        {
            _saveState = isClean ? TaskNoteSaveState.Saved : TaskNoteSaveState.Unsaved;
        }
        if (isClean)
        {
            _lastSaveError = null;
        }
    }

    private static DateTimeOffset NextTimestamp(TaskNoteDocument doc)
    {
        var now = DateTimeOffset.UtcNow;
        var floor = doc.UpdatedAt > doc.CreatedAt ? doc.UpdatedAt : doc.CreatedAt;
        if (doc.CompletedAt is { } completed && completed > floor) floor = completed;
        foreach (var entry in doc.ExecutionLog)
            if (entry.CreatedAt > floor) floor = entry.CreatedAt;

        return now > floor ? now : floor.AddMilliseconds(1);
    }

    #endregion

    #region Persistence, Concurrency Protection & Recovery

    public string ResolveTargetPath(string? requestedPath = null)
    {
        if (!string.IsNullOrWhiteSpace(requestedPath))
            return TaskNoteStore.NormalizeDocumentPath(requestedPath);

        lock (_stateLock)
        {
            return _filePath ?? _store.GetPath(_document.Id);
        }
    }

    /// <summary>
    /// Saves the document synchronously. Serialized with any in-flight save operation.
    /// Throws on I/O or concurrency failure after updating <see cref="SaveState"/> to <see cref="TaskNoteSaveState.Failed"/>
    /// and preserving pending changes in recovery storage.
    /// </summary>
    public string Save(string? path = null, bool forceOverwrite = false, object? source = null)
    {
        var targetPath = ResolveTargetPath(path);
        _saveGate.Wait();
        try
        {
            return ExecuteSaveCore(targetPath, forceOverwrite, source);
        }
        finally
        {
            _saveGate.Release();
        }
    }

    public bool TrySave(out string? errorMessage, string? path = null, bool forceOverwrite = false, object? source = null)
    {
        try
        {
            Save(path, forceOverwrite, source);
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Saves the document asynchronously without allowing concurrent writes.
    /// </summary>
    public Task<bool> SaveAsync(string? path = null, bool forceOverwrite = false, object? source = null, CancellationToken cancellationToken = default)
    {
        var targetPath = ResolveTargetPath(path);
        var task = Task.Run(async () =>
        {
            await _saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ExecuteSaveCore(targetPath, forceOverwrite, source);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                _saveGate.Release();
            }
        }, CancellationToken.None);

        lock (_stateLock)
        {
            _activeSaveTask = task;
        }

        _ = task.ContinueWith(t =>
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_activeSaveTask, t))
                    _activeSaveTask = null;
            }
        }, TaskScheduler.Default);

        return task;
    }

    private string ExecuteSaveCore(string targetPath, bool forceOverwrite, object? source)
    {
        TaskNoteDocument snapshotToSave;
        TaskNoteDocument? baseline;
        string? previousPath;

        lock (_stateLock)
        {
            snapshotToSave = _document.DeepCopy();
            baseline = _diskBaselineDocument;
            previousPath = _filePath;
            _saveState = TaskNoteSaveState.Saving;
            _lastSaveError = null;
        }
        NotifyChanged(source);

        try
        {
            var sameTargetAsCurrent = previousPath != null &&
                string.Equals(previousPath, targetPath, StringComparison.OrdinalIgnoreCase);

            // Prevent silent overwrite when another session/window modified the file on disk since our last load/save.
            if (!forceOverwrite && File.Exists(targetPath))
            {
                TaskNoteDocument? currentOnDisk = null;
                try
                {
                    currentOnDisk = _store.Load(targetPath);
                }
                catch (InvalidDataException)
                {
                    // Never overwrite an invalid/corrupted .manote file automatically.
                    throw new InvalidDataException("O arquivo de destino contém dados inválidos e não será sobrescrito automaticamente.");
                }

                if (sameTargetAsCurrent && baseline != null && !currentOnDisk.Equals(baseline))
                {
                    lock (_stateLock)
                    {
                        _hasExternalConflict = true;
                    }
                    throw new TaskNoteConcurrencyException(
                        "A nota foi modificada em outra janela ou sessão. Recarregue o arquivo ou confirme a sobrescrita.");
                }

                if (!sameTargetAsCurrent && baseline == null && !currentOnDisk.Equals(snapshotToSave))
                {
                    lock (_stateLock)
                    {
                        _hasExternalConflict = true;
                    }
                    throw new TaskNoteConcurrencyException(
                        "Já existe uma versão diferente desta nota no disco. Confirme a sobrescrita ou recarregue o arquivo.");
                }
            }

            _store.Save(targetPath, snapshotToSave);

            // Only confirm Saved state AFTER disk write succeeds.
            UpdateFilePathRegistration(targetPath);
            lock (_stateLock)
            {
                _lastSavedDocument = snapshotToSave.DeepCopy();
                _diskBaselineDocument = snapshotToSave.DeepCopy();
                _hasExternalConflict = false;
                _lastSaveError = null;
                _pendingRecoveryDocument = null;

                // If the user edited the document while the save was running, remain Unsaved for the newer changes.
                _saveState = _document.Equals(_lastSavedDocument)
                    ? TaskNoteSaveState.Saved
                    : TaskNoteSaveState.Unsaved;
            }

            if (!IsDirty)
                _store.ClearRecovery(snapshotToSave.Id);
            else
                _store.TrySaveRecovery(Document, targetPath);

            NotifyChanged(source);
            return targetPath;
        }
        catch (Exception error)
        {
            lock (_stateLock)
            {
                _saveState = TaskNoteSaveState.Failed;
                _lastSaveError = error.Message;
            }
            // Ensure pending edits are safely stored in recovery when the primary save fails.
            _store.TrySaveRecovery(Document, targetPath);
            NotifyChanged(source);
            throw;
        }
    }

    /// <summary>
    /// Reloads the document from disk (e.g. to resolve an external concurrency conflict),
    /// preserving the previous in-memory version in the undo stack so nothing is lost.
    /// </summary>
    public void ReloadFromDisk(object? source = null)
    {
        var path = FilePath ?? _store.GetPath(Document.Id);
        var diskDoc = _store.Load(path);

        lock (_stateLock)
        {
            if (!_document.Equals(diskDoc))
            {
                PushUndoLocked(_document);
                _redoStack.Clear();
            }
            _document = diskDoc.DeepCopy();
            _lastSavedDocument = diskDoc.DeepCopy();
            _diskBaselineDocument = diskDoc.DeepCopy();
            _hasExternalConflict = false;
            _lastSaveError = null;
            _saveState = TaskNoteSaveState.Saved;
        }
        _store.ClearRecovery(diskDoc.Id);
        NotifyChanged(source);
    }

    /// <summary>
    /// Waits for any in-flight save to finish and flushes pending changes (or writes a recovery snapshot if save fails)
    /// when a window is closing.
    /// </summary>
    public bool FlushOnClose(object? source = null)
    {
        Task<bool>? runningTask;
        lock (_stateLock)
        {
            runningTask = _activeSaveTask;
        }

        if (runningTask != null)
        {
            try { runningTask.GetAwaiter().GetResult(); }
            catch { }
        }

        if (!IsDirty) return true;

        try
        {
            Save(source: source);
            return true;
        }
        catch
        {
            _store.TrySaveRecovery(Document, ResolveTargetPath());
            return false;
        }
    }

    public void NotifyChanged(object? source = null)
    {
        if (_notifying) return;
        _notifying = true;
        try
        {
            Changed?.Invoke(source ?? this, EventArgs.Empty);
        }
        finally
        {
            _notifying = false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterShared(this);
        _saveGate.Dispose();
    }

    #endregion
}
