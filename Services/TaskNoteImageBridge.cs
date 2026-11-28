using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MaestriniDev.Models;
using MaestriniDev.Windows;

namespace MaestriniDev.Services;

/// <summary>
/// Coordinates bidirectional 1:1 real-time synchronization between a <see cref="TaskNoteSession"/>
/// (checklist items / steps + linked .maimage projects) and <see cref="ImageEditorSession"/>
/// hosted by <see cref="Page1Window"/> or <see cref="FloatingCanvasWindow"/>.
/// </summary>
public static class TaskNoteImageBridge
{
    public const string ImageProjectExtension = ".maimage";

    private static readonly string[] DefaultStepColors =
    [
        "#0EA5E9", "#22C55E", "#F59E0B", "#A855F7",
        "#EF4444", "#06B6D4", "#EC4899", "#84CC16"
    ];

    private static readonly Lock BindingsLock = new();
    private static readonly Dictionary<(Guid NoteId, Guid ImageId), TaskNoteImageBinding> ActiveBindings = [];

    public static string NormalizeStepCode(string? code, int index, ISet<string>? usedCodes = null)
    {
        var baseCode = string.IsNullOrWhiteSpace(code)
            ? $"PASSO-{index + 1:00}"
            : code.Trim();

        if (baseCode.Length > 32)
            baseCode = baseCode[..32].TrimEnd();
        if (string.IsNullOrWhiteSpace(baseCode))
            baseCode = $"PASSO-{index + 1:00}";

        if (usedCodes == null)
            return baseCode;

        var candidate = baseCode;
        var suffix = 2;
        while (usedCodes.Contains(candidate))
        {
            var suffixText = $"-{suffix++}";
            var maxPrefixLen = Math.Max(1, 32 - suffixText.Length);
            var prefix = baseCode.Length > maxPrefixLen ? baseCode[..maxPrefixLen].TrimEnd() : baseCode;
            candidate = prefix + suffixText;
        }

        usedCodes.Add(candidate);
        return candidate;
    }

    public static string NormalizeStepName(string? text, int index)
    {
        var trimmed = (text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return $"Etapa {index + 1}";

        if (trimmed.Length <= 80)
            return trimmed;

        var truncated = trimmed[..80].TrimEnd();
        return string.IsNullOrWhiteSpace(truncated) ? $"Etapa {index + 1}" : truncated;
    }

    public static string NormalizeStepDescription(string? description, string? fullText = null)
    {
        var desc = (description ?? "").Trim();
        if (string.IsNullOrWhiteSpace(desc) && !string.IsNullOrWhiteSpace(fullText))
        {
            var full = fullText.Trim();
            if (full.Length > 80)
                desc = full;
        }

        return desc.Length > 240 ? desc[..240] : desc;
    }

    public static string NormalizeStepColor(string? color, int index = 0)
    {
        if (!string.IsNullOrWhiteSpace(color))
        {
            var candidate = color.Trim();
            try
            {
                _ = ImageRenderer.Brush(candidate);
                return candidate;
            }
            catch
            {
                // Fallback to deterministic palette color if invalid.
            }
        }

        return DefaultStepColors[Math.Abs(index) % DefaultStepColors.Length];
    }

    internal static bool SyncChecklistToImageDocument(TaskNoteDocument noteDoc, ImageDocument imageDoc)
    {
        ArgumentNullException.ThrowIfNull(noteDoc);
        ArgumentNullException.ThrowIfNull(imageDoc);

        var usedCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var projected = new List<ImageStep>(noteDoc.Checklist.Count);

        for (var i = 0; i < noteDoc.Checklist.Count; i++)
        {
            var item = noteDoc.Checklist[i];
            projected.Add(new ImageStep
            {
                Id = item.Id.ToString("N"),
                Code = NormalizeStepCode(item.Code, i, usedCodes),
                Name = NormalizeStepName(item.Text, i),
                Description = NormalizeStepDescription(item.Description, item.Text),
                Color = NormalizeStepColor(item.Color, i)
            });
        }

        var stepsChanged = projected.Count != imageDoc.Steps.Count;
        if (!stepsChanged)
        {
            for (var i = 0; i < projected.Count; i++)
            {
                var a = projected[i];
                var b = imageDoc.Steps[i];
                if (!string.Equals(a.Id, b.Id, StringComparison.Ordinal) ||
                    !string.Equals(a.Code, b.Code, StringComparison.Ordinal) ||
                    !string.Equals(a.Name, b.Name, StringComparison.Ordinal) ||
                    !string.Equals(a.Description, b.Description, StringComparison.Ordinal) ||
                    !string.Equals(a.Color, b.Color, StringComparison.OrdinalIgnoreCase))
                {
                    stepsChanged = true;
                    break;
                }
            }
        }

        var stepMap = projected.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var itemsChanged = false;
        foreach (var imgItem in imageDoc.Items)
        {
            if (imgItem.StepId == null) continue;
            if (!stepMap.TryGetValue(imgItem.StepId, out var matchedStep))
            {
                imgItem.StepId = null;
                itemsChanged = true;
                continue;
            }

            if (imgItem.Kind is not ("Eraser" or "Image") &&
                !string.Equals(imgItem.Color, matchedStep.Color, StringComparison.OrdinalIgnoreCase))
            {
                imgItem.Color = matchedStep.Color;
                if (imgItem.Kind == "Text")
                    imgItem.TextColor = matchedStep.Color;
                if (!imgItem.Fill.Equals("transparent", StringComparison.OrdinalIgnoreCase))
                    imgItem.Fill = matchedStep.Color;
                itemsChanged = true;
            }
        }

        if (stepsChanged)
        {
            imageDoc.Steps = projected;
        }

        return stepsChanged || itemsChanged;
    }

    internal static void SyncImageStepsToNoteSession(ImageDocument imageDoc, TaskNoteSession noteSession, object? source = null)
    {
        ArgumentNullException.ThrowIfNull(imageDoc);
        ArgumentNullException.ThrowIfNull(noteSession);

        noteSession.ApplyImageProjection(ProjectImageSteps(imageDoc, noteSession.Document), link: null, source);
    }

    private static IReadOnlyList<TaskNoteChecklistItem> ProjectImageSteps(ImageDocument imageDoc, TaskNoteDocument note)
    {
        NormalizeImageStepIds(imageDoc, note);
        var existingItems = note.Checklist.ToDictionary(item => item.Id);
        var projected = new List<TaskNoteChecklistItem>(imageDoc.Steps.Count);
        for (var i = 0; i < imageDoc.Steps.Count; i++)
        {
            var step = imageDoc.Steps[i];
            var stepGuid = Guid.Parse(step.Id);
            var stepName = string.IsNullOrWhiteSpace(step.Name) ? $"Etapa {i + 1}" : step.Name.Trim();
            var stepCode = (step.Code ?? "").Trim();
            if (stepCode.Length > 32) stepCode = stepCode[..32].TrimEnd();
            var stepDesc = (step.Description ?? "").Trim();

            if (existingItems.TryGetValue(stepGuid, out var existing))
            {
                if (existing.Text.Length > 80 && existing.Text.StartsWith(stepName, StringComparison.Ordinal))
                    stepName = existing.Text;
                if (existing.Description.Length > 240 && existing.Description.Trim().StartsWith(stepDesc, StringComparison.Ordinal))
                    stepDesc = existing.Description;
            }

            projected.Add(new TaskNoteChecklistItem
            {
                Id = stepGuid,
                Text = stepName,
                Code = stepCode,
                Description = stepDesc,
                Color = NormalizeStepColor(step.Color, i)
            });
        }
        return projected;
    }

    private static void NormalizeImageStepIds(ImageDocument imageDoc, TaskNoteDocument note)
    {
        var reserved = note.ExecutionLog.Select(entry => entry.Id).ToHashSet();
        reserved.Add(note.Id);
        foreach (var step in imageDoc.Steps)
        {
            if (Guid.TryParse(step.Id, out var id) && id != Guid.Empty && !reserved.Contains(id))
                continue;

            var oldStepId = step.Id;
            step.Id = Guid.NewGuid().ToString("N");
            foreach (var item in imageDoc.Items.Where(x => string.Equals(x.StepId, oldStepId, StringComparison.Ordinal)))
                item.StepId = step.Id;
        }
    }

    internal static ImageEditorSession OpenOrCreateImageSession(
        TaskNoteSession noteSession,
        Guid? imageId = null,
        string? title = null,
        Guid? focusedStepId = null)
    {
        return OpenOrCreateBinding(noteSession, imageId, title, focusedStepId).ImageSession;
    }

    private static TaskNoteImageBinding OpenOrCreateBinding(
        TaskNoteSession noteSession,
        Guid? imageId,
        string? title,
        Guid? focusedStepId)
    {
        ArgumentNullException.ThrowIfNull(noteSession);

        TaskNoteImageLink? existingLink = null;
        Guid actualImageId;
        if (imageId is { } requestedId && requestedId != Guid.Empty)
        {
            actualImageId = requestedId;
            existingLink = noteSession.Document.Images.FirstOrDefault(x => x.Id == actualImageId);
        }
        else
        {
            actualImageId = Guid.NewGuid();
        }

        lock (BindingsLock)
        {
            if (ActiveBindings.TryGetValue((noteSession.Document.Id, actualImageId), out var existingBinding) &&
                !existingBinding.IsDisposed)
            {
                if (focusedStepId.HasValue)
                {
                    existingBinding.ImageSession.ActiveStepId = focusedStepId.Value.ToString("N");
                    existingBinding.ImageSession.NotifyChanged(existingBinding);
                }
                return existingBinding;
            }
        }

        var filePath = ResolveImageFilePath(noteSession, actualImageId, existingLink);
        ImageDocument imageDoc;
        var loadedExisting = false;

        if (File.Exists(filePath))
        {
            imageDoc = ImageFiles.Load(filePath);
            loadedExisting = true;
            if (!Guid.TryParseExact(imageDoc.Id, "N", out var parsedDocId) || parsedDocId != actualImageId)
            {
                imageDoc.Id = actualImageId.ToString("N");
            }
        }
        else if (existingLink != null)
        {
            throw new FileNotFoundException($"Arquivo de imagem vinculado não encontrado: {filePath}", filePath);
        }
        else
        {
            imageDoc = new ImageDocument { Id = actualImageId.ToString("N") };
        }

        if (loadedExisting && imageDoc.Steps.Count > 0)
        {
            SyncImageStepsToNoteSession(imageDoc, noteSession);
        }

        var changedFromNote = SyncChecklistToImageDocument(noteSession.Document, imageDoc);
        if (!loadedExisting || changedFromNote)
        {
            ImageFiles.Save(filePath, imageDoc);
        }

        var imageSession = new ImageEditorSession
        {
            Document = imageDoc,
            Path = filePath,
            SavedRevision = imageDoc.Revision,
            ActiveStepId = focusedStepId?.ToString("N")
        };
        imageSession.History.Reset(imageDoc);

        var resolvedTitle = !string.IsNullOrWhiteSpace(title)
            ? title.Trim()
            : existingLink?.Title ?? $"Imagem {noteSession.Document.Images.Count + 1}";

        var link = new TaskNoteImageLink
        {
            Id = actualImageId,
            Title = resolvedTitle,
            FilePath = filePath,
            FocusedStepId = focusedStepId ?? existingLink?.FocusedStepId,
            Width = imageDoc.Width,
            Height = imageDoc.Height,
            LayerCount = imageDoc.Items.Count,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        noteSession.AddOrUpdateImageLink(link);

        lock (BindingsLock)
        {
            if (ActiveBindings.TryGetValue((noteSession.Document.Id, actualImageId), out var raceBinding) &&
                !raceBinding.IsDisposed)
            {
                return raceBinding;
            }

            var binding = new TaskNoteImageBinding(noteSession, imageSession, actualImageId, filePath);
            ActiveBindings[(noteSession.Document.Id, actualImageId)] = binding;
            return binding;
        }
    }

    private static string ResolveImageFilePath(TaskNoteSession noteSession, Guid imageId, TaskNoteImageLink? existingLink)
    {
        if (existingLink != null && !string.IsNullOrWhiteSpace(existingLink.FilePath))
        {
            var full = Path.GetFullPath(existingLink.FilePath);
            if (File.Exists(full))
                return full;

            var fallback = noteSession.Store.GetImageProjectPath(imageId);
            if (File.Exists(fallback))
                return fallback;

            return full;
        }

        return noteSession.Store.GetImageProjectPath(imageId);
    }

    public static TaskNoteImageLink LinkExistingImageFile(
        TaskNoteSession noteSession,
        string maimagePath,
        string? customTitle = null)
    {
        ArgumentNullException.ThrowIfNull(noteSession);
        ArgumentException.ThrowIfNullOrWhiteSpace(maimagePath);

        var fullPath = Path.GetFullPath(maimagePath);
        if (!Path.GetExtension(fullPath).Equals(ImageProjectExtension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("O arquivo vinculado deve usar a extensão .maimage.", nameof(maimagePath));

        var imageDoc = ImageFiles.Load(fullPath);
        var imageId = Guid.TryParse(imageDoc.Id, out var parsed) && parsed != Guid.Empty
            ? parsed
            : Guid.NewGuid();

        if (!string.Equals(imageDoc.Id, imageId.ToString("N"), StringComparison.Ordinal))
            imageDoc.Id = imageId.ToString("N");

        if (imageDoc.Steps.Count > 0)
            SyncImageStepsToNoteSession(imageDoc, noteSession);

        if (SyncChecklistToImageDocument(noteSession.Document, imageDoc))
            ImageFiles.Save(fullPath, imageDoc);

        var title = !string.IsNullOrWhiteSpace(customTitle)
            ? customTitle.Trim()
            : Path.GetFileNameWithoutExtension(fullPath);
        if (string.IsNullOrWhiteSpace(title))
            title = "Imagem vinculada";

        var link = new TaskNoteImageLink
        {
            Id = imageId,
            Title = title,
            FilePath = fullPath,
            FocusedStepId = null,
            Width = imageDoc.Width,
            Height = imageDoc.Height,
            LayerCount = imageDoc.Items.Count,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        return noteSession.AddOrUpdateImageLink(link);
    }

    public static Page1Window OpenInImageEditor(
        TaskNoteSession noteSession,
        Guid? imageId = null,
        string? title = null,
        Guid? focusedStepId = null)
    {
        var binding = OpenOrCreateBinding(noteSession, imageId, title, focusedStepId);
        var imageSession = binding.ImageSession;

        var existingWindow = Application.Current?.Windows
            .OfType<Page1Window>()
            .FirstOrDefault(w => ReferenceEquals(w.Session, imageSession));

        if (existingWindow != null)
        {
            if (existingWindow.WindowState == WindowState.Minimized)
                existingWindow.WindowState = WindowState.Normal;
            existingWindow.Activate();
            return existingWindow;
        }

        var window = new Page1Window();
        window.AttachSession(imageSession);
        var linkTitle = noteSession.Document.Images.FirstOrDefault(x => x.Id == binding.ImageId)?.Title ?? "Imagem";
        window.Title = $"{noteSession.Document.Title} — {linkTitle} — Editor de imagem";
        binding.AttachWindow(window);
        window.Show();
        window.Activate();
        return window;
    }

    public static FloatingCanvasWindow OpenInFloatingCanvas(
        TaskNoteSession noteSession,
        Guid? imageId = null,
        string? title = null,
        Guid? focusedStepId = null)
    {
        var binding = OpenOrCreateBinding(noteSession, imageId, title, focusedStepId);
        var imageSession = binding.ImageSession;

        var existingWindow = Application.Current?.Windows
            .OfType<FloatingCanvasWindow>()
            .FirstOrDefault(w => ReferenceEquals(w.Session, imageSession));

        if (existingWindow != null)
        {
            if (existingWindow.WindowState == WindowState.Minimized)
                existingWindow.WindowState = WindowState.Normal;
            existingWindow.Activate();
            return existingWindow;
        }

        var window = new FloatingCanvasWindow();
        window.AttachSession(imageSession);
        var linkTitle = noteSession.Document.Images.FirstOrDefault(x => x.Id == binding.ImageId)?.Title ?? "Canvas";
        window.Title = $"{noteSession.Document.Title} — {linkTitle} — Canvas Flutuante";
        binding.AttachWindow(window);
        window.Show();
        window.Activate();
        return window;
    }

    public static BitmapSource? RenderThumbnail(TaskNoteImageLink link, double maxWidth = 360, double maxHeight = 220)
    {
        if (link == null || string.IsNullOrWhiteSpace(link.FilePath) || !File.Exists(link.FilePath))
            return null;

        try
        {
            var doc = ImageFiles.Load(link.FilePath);
            var scale = Math.Clamp(Math.Min(maxWidth / doc.Width, maxHeight / doc.Height), 0.05, 1.0);
            var cache = new Dictionary<string, BitmapSource>(StringComparer.Ordinal);

            BitmapSource ResolveBitmap(string key)
            {
                if (!cache.TryGetValue(key, out var bmp))
                {
                    bmp = ImageFiles.Decode(doc.Assets[key]);
                    cache[key] = bmp;
                }
                return bmp;
            }

            return ImageRenderer.Render(doc, ResolveBitmap, doc.IncludeOverlay, scale);
        }
        catch
        {
            return null;
        }
    }

    internal static void RemoveBinding((Guid NoteId, Guid ImageId) key, TaskNoteImageBinding binding)
    {
        lock (BindingsLock)
        {
            if (ActiveBindings.TryGetValue(key, out var current) && ReferenceEquals(current, binding))
                ActiveBindings.Remove(key);
        }
    }

    internal sealed class TaskNoteImageBinding : IDisposable
    {
        private readonly HashSet<Window> _windows = [];
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private string _lastSyncedRevision;
        private IReadOnlyList<TaskNoteChecklistItem> _projectedChecklist;
        private IReadOnlyList<TaskNoteChecklistItem>? _checklistBeforeImageEdit;
        private string? _pendingNoteRevision;
        private bool _syncing;

        public TaskNoteSession NoteSession { get; }
        public ImageEditorSession ImageSession { get; }
        public Guid ImageId { get; }
        public string FilePath { get; private set; }
        public bool IsDisposed { get; private set; }

        public TaskNoteImageBinding(
            TaskNoteSession noteSession,
            ImageEditorSession imageSession,
            Guid imageId,
            string filePath)
        {
            NoteSession = noteSession;
            ImageSession = imageSession;
            ImageId = imageId;
            FilePath = filePath;
            _lastSyncedRevision = imageSession.Document.Revision;
            _projectedChecklist = noteSession.Document.Checklist;

            NoteSession.Changed += OnNoteSessionChanged;
            ImageSession.Changed += OnImageSessionChanged;
        }

        public void AttachWindow(Window window)
        {
            ArgumentNullException.ThrowIfNull(window);
            if (IsDisposed) return;

            bool added;
            lock (_windows)
            {
                added = _windows.Add(window);
            }

            if (added)
                window.Closed += OnWindowClosed;
        }

        private void OnWindowClosed(object? sender, EventArgs e)
        {
            if (sender is not Window window) return;
            window.Closed -= OnWindowClosed;

            bool empty;
            lock (_windows)
            {
                _windows.Remove(window);
                empty = _windows.Count == 0;
            }

            if (empty)
                Dispose();
        }

        private void OnNoteSessionChanged(object? sender, EventArgs e)
        {
            if (ReferenceEquals(sender, this))
                return;

            if (!_dispatcher.CheckAccess())
            {
                _dispatcher.BeginInvoke(() => OnNoteSessionChanged(sender, e));
                return;
            }

            Synchronize(imageChanged: false);
        }

        private void OnImageSessionChanged(object? sender, EventArgs e)
        {
            if (!ReferenceEquals(sender, this))
                Synchronize(imageChanged: true);
        }

        private void Synchronize(bool imageChanged)
        {
            if (IsDisposed || _syncing || ImageSession.HasPendingGesture)
                return;

            var note = NoteSession.Document;
            var link = note.Images.FirstOrDefault(item => item.Id == ImageId);
            if (link == null)
                return;

            _syncing = true;
            var previousStatus = ImageSession.LinkedSyncWarning;
            var projected = false;
            try
            {
                var image = ImageSession.Document;
                var revisionChanged = !string.Equals(_lastSyncedRevision, image.Revision, StringComparison.Ordinal);
                if (imageChanged && revisionChanged && _checklistBeforeImageEdit == null &&
                    !string.Equals(_pendingNoteRevision, image.Revision, StringComparison.Ordinal))
                {
                    _checklistBeforeImageEdit = _projectedChecklist;
                }

                if (_checklistBeforeImageEdit != null)
                {
                    if (!ChecklistMatches(_checklistBeforeImageEdit, note.Checklist))
                    {
                        ImageSession.LinkedSyncWarning = "O checklist também mudou. As edições foram mantidas. Alinhe o checklist antes de sincronizar novamente.";
                        return;
                    }

                    if (!string.IsNullOrWhiteSpace(ImageSession.Path) &&
                        Path.GetExtension(ImageSession.Path).Equals(ImageProjectExtension, StringComparison.OrdinalIgnoreCase))
                    {
                        FilePath = Path.GetFullPath(ImageSession.Path);
                    }

                    var steps = ProjectImageSteps(image, note);
                    ImageFiles.Save(FilePath, image);
                    ImageSession.SavedRevision = image.Revision;

                    // Publish changes to the note only after its linked image is on disk.
                    var focusedGuid = Guid.TryParse(ImageSession.ActiveStepId, out var parsedFocus) && parsedFocus != Guid.Empty
                        ? parsedFocus
                        : link.FocusedStepId;
                    NoteSession.ApplyImageProjection(steps, link with
                    {
                        FilePath = FilePath,
                        FocusedStepId = focusedGuid,
                        Width = image.Width,
                        Height = image.Height,
                        LayerCount = image.Items.Count,
                        UpdatedAt = DateTimeOffset.UtcNow
                    }, source: this);

                    _projectedChecklist = NoteSession.Document.Checklist;
                    _checklistBeforeImageEdit = null;
                }
                else
                {
                    if (!imageChanged)
                    {
                        if (SyncChecklistToImageDocument(note, image))
                        {
                            ImageSession.Commit();
                            projected = true;
                            _pendingNoteRevision = image.Revision;
                        }

                        _projectedChecklist = note.Checklist;
                    }

                    if (_pendingNoteRevision == null)
                        return;

                    ImageFiles.Save(FilePath, image);
                    ImageSession.SavedRevision = image.Revision;
                }

                _pendingNoteRevision = null;
                _lastSyncedRevision = image.Revision;
                ImageSession.LinkedSyncWarning = null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException)
            {
                ImageSession.LinkedSyncWarning = "Sincronização pendente. Verifique o arquivo vinculado e tente salvar novamente.";
            }
            finally
            {
                // Keep origin filtering active during notifications so a redraw cannot start a new sync.
                try
                {
                    if (projected || previousStatus != ImageSession.LinkedSyncWarning)
                        ImageSession.NotifyChanged(this);
                }
                finally
                {
                    _syncing = false;
                }
            }
        }

        private static bool ChecklistMatches(
            IReadOnlyList<TaskNoteChecklistItem> first, IReadOnlyList<TaskNoteChecklistItem> second) =>
            first.Select(item => (item.Id, item.Text, item.Code, item.Description, item.Color))
                .SequenceEqual(second.Select(item => (item.Id, item.Text, item.Code, item.Description, item.Color)));

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            NoteSession.Changed -= OnNoteSessionChanged;
            ImageSession.Changed -= OnImageSessionChanged;
            lock (_windows)
            {
                foreach (var w in _windows)
                    w.Closed -= OnWindowClosed;
                _windows.Clear();
            }
            RemoveBinding((NoteSession.Document.Id, ImageId), this);
        }
    }
}
