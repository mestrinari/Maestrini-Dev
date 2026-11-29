namespace MaestriniDev.Windows;

internal sealed class ImageHistory(long maximumBytes = 256L * 1024 * 1024)
{
    private const int MaximumStates = 50;
    private readonly List<Snapshot> _states = [];
    private readonly Dictionary<byte[], int> _assetReferences = new(ReferenceEqualityComparer.Instance);
    private long _estimatedBytes;
    private int _index;

    public bool CanUndo => _index > 0;
    public bool CanRedo => _index < _states.Count - 1;

    public void Reset(ImageDocument document)
    {
        _states.Clear();
        _assetReferences.Clear();
        _estimatedBytes = 0;
        AddSnapshot(document);
        _index = 0;
    }

    public void Push(ImageDocument document)
    {
        while (CanRedo)
            RemoveSnapshotAt(_states.Count - 1);

        AddSnapshot(document);
        // Keep the current state even when that state alone exceeds the estimate.
        while (_states.Count > 1 && (_states.Count > MaximumStates || _estimatedBytes > maximumBytes))
            RemoveSnapshotAt(0);

        _index = _states.Count - 1;
    }

    private void AddSnapshot(ImageDocument document)
    {
        var copy = document.Clone();
        var snapshot = new Snapshot(copy, EstimateDocumentBytes(copy));
        _states.Add(snapshot);
        _estimatedBytes += snapshot.DocumentBytes;

        // Document clones share immutable encoded bitmap buffers by reference.
        foreach (var bytes in copy.Assets.Values)
        {
            if (_assetReferences.TryGetValue(bytes, out int references))
                _assetReferences[bytes] = references + 1;
            else
            {
                _assetReferences.Add(bytes, 1);
                _estimatedBytes += bytes.Length;
            }
        }
    }

    private void RemoveSnapshotAt(int index)
    {
        var snapshot = _states[index];
        _states.RemoveAt(index);
        _estimatedBytes -= snapshot.DocumentBytes;
        foreach (var bytes in snapshot.Document.Assets.Values)
        {
            if (_assetReferences[bytes] == 1)
            {
                _assetReferences.Remove(bytes);
                _estimatedBytes -= bytes.Length;
            }
            else
            {
                _assetReferences[bytes]--;
            }
        }
    }

    private static long EstimateDocumentBytes(ImageDocument document) =>
        256L + 48L * document.Assets.Count +
        document.Items.Sum(item => 256L + 16L * item.Points.Count + 2L * item.Text.Length +
                                   2L * (item.Name?.Length ?? 0)) +
        document.Steps.Sum(step => 128L + 2L * step.Code.Length + 2L * step.Name.Length + 2L * step.Description.Length);

    public ImageDocument? Undo() => CanUndo ? _states[--_index].Document.Clone() : null;
    public ImageDocument? Redo() => CanRedo ? _states[++_index].Document.Clone() : null;

    private sealed record Snapshot(ImageDocument Document, long DocumentBytes);
}
