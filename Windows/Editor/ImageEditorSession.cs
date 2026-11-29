using System;

namespace MaestriniDev.Windows;

// Document state is shared; zoom, mouse capture and crop previews belong to each view.
internal sealed class ImageEditorSession
{
    internal sealed class ViewChanged : EventArgs
    {
        public static readonly ViewChanged Instance = new();
        private ViewChanged() { }
    }

    public ImageDocument Document { get; set; } = new();
    public ImageHistory History { get; } = new();
    public ImagePngExport PngExport { get; } = new();
    public ImageDraftStore Drafts { get; } = new();
    public string? SelectedId { get; set; }
    public string? ActiveStepId { get; set; }
    public string FontFamily { get; set; } = "Segoe UI";
    public double EraserWidth { get; set; } = 20;
    public double EraserDensity { get; set; } = 1;
    public string Tool { get; set; } = "Select";
    public string? Path { get; set; }
    public string? SavedRevision { get; set; }
    public string? LinkedSyncWarning { get; set; }
    public bool Dirty => Document.Revision != SavedRevision;
    public event EventHandler? Changed;
    private bool _notifying;
    private object? _gestureOwner;
    private Action? _cancelGesture;
    public bool HasPendingGesture => _gestureOwner != null;

    public void BeginGesture(object owner, Action cancel)
    {
        if (!ReferenceEquals(_gestureOwner, owner)) CancelPendingGesture();
        _gestureOwner = owner;
        _cancelGesture = cancel;
    }

    public void EndGesture(object owner)
    {
        if (!ReferenceEquals(_gestureOwner, owner)) return;
        _gestureOwner = null;
        _cancelGesture = null;
    }

    public void CancelPendingGesture()
    {
        var cancel = _cancelGesture;
        _gestureOwner = null;
        _cancelGesture = null;
        cancel?.Invoke();
    }

    public ImageEditorSession()
    {
        History.Reset(Document);
        SavedRevision = Document.Revision;
    }

    public void Commit()
    {
        ImageFiles.PruneAssets(Document);
        if (ActiveStepId != null && !Document.Steps.Any(s => s.Id == ActiveStepId))
            ActiveStepId = null;
        Document.Revision = Guid.NewGuid().ToString("N");
        History.Push(Document);
    }

    public void NotifyChanged(object source, bool redrawContent = true)
    {
        if (_notifying) return;
        _notifying = true;
        try { Changed?.Invoke(source, redrawContent ? EventArgs.Empty : ViewChanged.Instance); }
        finally { _notifying = false; }
    }
}
