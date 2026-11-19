namespace MaestriniDev.Windows;

internal sealed class ImageHistory
{
    private readonly List<ImageDocument> _states = [];
    private int _index;
    public bool CanUndo => _index > 0;
    public bool CanRedo => _index < _states.Count - 1;
    public void Reset(ImageDocument document) { _states.Clear(); _states.Add(document.Clone()); _index = 0; }
    public void Push(ImageDocument document)
    {
        _states.RemoveRange(_index + 1, _states.Count - _index - 1); _states.Add(document.Clone());
        if (_states.Count > 50) _states.RemoveAt(0);
        // Bitmap bytes are immutable and shared across snapshots.
        while (_states.Count > 2 && EstimatedBytes() > 256L * 1024 * 1024) _states.RemoveAt(0);
        _index = _states.Count - 1;
    }
    private long EstimatedBytes() => _states.SelectMany(s => s.Assets.Values).Distinct().Sum(b => (long)b.Length) + _states.Sum(s => s.Items.Sum(i => 256L + i.Points.Count * 16L));
    public ImageDocument? Undo() => CanUndo ? _states[--_index].Clone() : null;
    public ImageDocument? Redo() => CanRedo ? _states[++_index].Clone() : null;
}
