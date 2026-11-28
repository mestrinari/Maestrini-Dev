using System.IO;
using System.Windows.Media.Imaging;
using MaestriniDev.Windows;

namespace MaestriniDev.Services;

internal static class TaskNoteThumbnailCache
{
    private const int MaxEntries = 32;
    private const long MaxPixelsPerEntry = 256 * 1024;
    private static readonly Lock Gate = new();
    private static readonly Dictionary<CacheKey, CacheEntry> Entries = new();
    private static long _accessSequence;
    private static long _generation;

    static TaskNoteThumbnailCache() => ImageFiles.ProjectSaved += Invalidate;

    public static BitmapSource? Get(string? path, double maxWidth, double maxHeight)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
                return null;

            var key = new CacheKey(NormalizePath(file.FullName), maxWidth, maxHeight);
            var stamp = (file.LastWriteTimeUtc, file.Length);
            long generation;
            lock (Gate)
            {
                generation = _generation;
                if (Entries.TryGetValue(key, out var cached) && cached.Stamp == stamp)
                {
                    cached.LastAccess = ++_accessSequence;
                    return cached.Bitmap;
                }
            }

            var bitmap = Render(file.FullName, maxWidth, maxHeight);
            file.Refresh();
            if (file.Exists && stamp == (file.LastWriteTimeUtc, file.Length) &&
                (long)bitmap.PixelWidth * bitmap.PixelHeight <= MaxPixelsPerEntry)
            {
                lock (Gate)
                {
                    if (generation == _generation)
                    {
                        Entries[key] = new CacheEntry(stamp, bitmap, ++_accessSequence);
                        if (Entries.Count > MaxEntries)
                            Entries.Remove(Entries.MinBy(entry => entry.Value.LastAccess).Key);
                    }
                }
            }

            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource Render(string path, double maxWidth, double maxHeight)
    {
        var document = ImageFiles.Load(path);
        var scale = Math.Clamp(Math.Min(maxWidth / document.Width, maxHeight / document.Height), 0.05, 1.0);
        var bitmaps = new Dictionary<string, BitmapSource>(StringComparer.Ordinal);

        BitmapSource Resolve(string key)
        {
            if (!bitmaps.TryGetValue(key, out var bitmap))
            {
                bitmap = ImageFiles.Decode(document.Assets[key]);
                bitmaps[key] = bitmap;
            }
            return bitmap;
        }

        return ImageRenderer.Render(document, Resolve, document.IncludeOverlay, scale);
    }

    private static void Invalidate(string path)
    {
        var normalized = NormalizePath(path);
        lock (Gate)
        {
            _generation++;
            foreach (var key in Entries.Keys.Where(key => key.Path == normalized).ToArray())
                Entries.Remove(key);
        }
    }

    private static string NormalizePath(string path) => OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path;

    private readonly record struct CacheKey(string Path, double MaxWidth, double MaxHeight);

    private sealed class CacheEntry((DateTime LastWriteUtc, long Length) stamp, BitmapSource bitmap, long access)
    {
        public (DateTime LastWriteUtc, long Length) Stamp { get; } = stamp;
        public BitmapSource Bitmap { get; } = bitmap;
        public long LastAccess { get; set; } = access;
    }
}
