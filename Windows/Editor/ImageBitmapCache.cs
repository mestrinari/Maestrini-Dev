using System;
using System.Collections.Generic;
using System.Windows.Media.Imaging;

namespace MaestriniDev.Windows;

internal sealed class ImageBitmapCache(long maximumBytes = 128L * 1024 * 1024, int maximumEntries = 32)
{
    private readonly Dictionary<string, LinkedListNode<Entry>> _byKey = new(StringComparer.Ordinal);
    private readonly LinkedList<Entry> _recent = new();
    private long _estimatedBytes;

    public BitmapSource Get(string key, byte[] encoded)
    {
        if (_byKey.TryGetValue(key, out var entry))
        {
            if (ReferenceEquals(entry.Value.Encoded, encoded))
            {
                _recent.Remove(entry);
                _recent.AddFirst(entry);
                return entry.Value.Bitmap;
            }

            Remove(entry);
        }

        var bitmap = ImageFiles.Decode(encoded);
        int bytesPerPixel = Math.Max(4, (bitmap.Format.BitsPerPixel + 7) / 8);
        long estimate = (long)bitmap.PixelWidth * bitmap.PixelHeight * bytesPerPixel;
        if (estimate > maximumBytes || maximumEntries <= 0)
            return bitmap;

        while (_recent.Last is { } oldest &&
               (_byKey.Count >= maximumEntries || _estimatedBytes > maximumBytes - estimate))
            Remove(oldest);

        _byKey.Add(key, _recent.AddFirst(new Entry(key, encoded, bitmap, estimate)));
        _estimatedBytes += estimate;
        return bitmap;
    }

    public void RetainAssets(IReadOnlyDictionary<string, byte[]> assets)
    {
        var entry = _recent.First;
        while (entry != null)
        {
            var next = entry.Next;
            if (!assets.TryGetValue(entry.Value.Key, out var encoded) || !ReferenceEquals(entry.Value.Encoded, encoded))
                Remove(entry);
            entry = next;
        }
    }

    public void Clear()
    {
        _byKey.Clear();
        _recent.Clear();
        _estimatedBytes = 0;
    }

    private void Remove(LinkedListNode<Entry> entry)
    {
        _byKey.Remove(entry.Value.Key);
        _recent.Remove(entry);
        _estimatedBytes -= entry.Value.EstimatedBytes;
    }

    private sealed record Entry(string Key, byte[] Encoded, BitmapSource Bitmap, long EstimatedBytes);
}
