using System.IO;
using System.Text.Json;
using System.Windows;

namespace MaestriniDev.Services;

public sealed record TaskNoteWindowPreferences
{
    public Guid NoteId { get; init; }
    public double Left { get; init; } = double.NaN;
    public double Top { get; init; } = double.NaN;
    public double Width { get; init; } = 520;
    public double Height { get; init; } = 680;
    public double ExpandedWidth { get; init; } = 520;
    public double ExpandedHeight { get; init; } = 680;
    public double CompactWidth { get; init; } = 400;
    public double CompactHeight { get; init; } = 370;
    public double Opacity { get; init; } = 1.0;
    public bool IsTopmost { get; init; } = true;
    public bool IsCompact { get; init; }

    public static TaskNoteWindowPreferences CreateDefault(Guid noteId) => new()
    {
        NoteId = noteId,
        Left = double.NaN,
        Top = double.NaN,
        Width = 520,
        Height = 680,
        ExpandedWidth = 520,
        ExpandedHeight = 680,
        CompactWidth = 400,
        CompactHeight = 370,
        Opacity = 1.0,
        IsTopmost = true,
        IsCompact = false
    };
}

/// <summary>
/// Persists local visual preferences (position, size, opacity, topmost, compact/expanded state)
/// associated with each note ID, completely separate from the .manote document format.
/// </summary>
public sealed class TaskNotePreferencesStore(string? filePath = null)
{
    public const double MinWindowWidth = 320;
    public const double MinWindowHeight = 220;
    public const double MinOpacity = 0.35;
    public const double MaxOpacity = 1.0;

    public string FilePath { get; } = Path.GetFullPath(filePath ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev", "task-note-preferences.json"));

    private readonly Lock _fileLock = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public TaskNoteWindowPreferences Load(Guid noteId)
    {
        if (noteId == Guid.Empty)
            return TaskNoteWindowPreferences.CreateDefault(Guid.Empty);

        lock (_fileLock)
        {
            var all = ReadAllLocked();
            if (all.TryGetValue(noteId, out var found))
            {
                return Sanitize(found with { NoteId = noteId });
            }
            return TaskNoteWindowPreferences.CreateDefault(noteId);
        }
    }

    public void Save(TaskNoteWindowPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (preferences.NoteId == Guid.Empty) return;

        var sanitized = Sanitize(preferences);
        lock (_fileLock)
        {
            var all = ReadAllLocked();
            all[sanitized.NoteId] = sanitized;
            WriteAllLocked(all);
        }
    }

    public static TaskNoteWindowPreferences Sanitize(TaskNoteWindowPreferences prefs)
    {
        var expandedW = double.IsFinite(prefs.ExpandedWidth) && prefs.ExpandedWidth >= MinWindowWidth ? prefs.ExpandedWidth : 520;
        var expandedH = double.IsFinite(prefs.ExpandedHeight) && prefs.ExpandedHeight >= MinWindowHeight ? prefs.ExpandedHeight : 680;
        var compactW = double.IsFinite(prefs.CompactWidth) && prefs.CompactWidth >= MinWindowWidth ? prefs.CompactWidth : 400;
        var compactH = double.IsFinite(prefs.CompactHeight) && prefs.CompactHeight >= MinWindowHeight ? prefs.CompactHeight : 370;

        var width = prefs.IsCompact ? compactW : expandedW;
        var height = prefs.IsCompact ? compactH : expandedH;

        if (double.IsFinite(prefs.Width) && prefs.Width >= MinWindowWidth)
            width = prefs.Width;
        if (double.IsFinite(prefs.Height) && prefs.Height >= MinWindowHeight)
            height = prefs.Height;

        var opacity = double.IsFinite(prefs.Opacity)
            ? Math.Clamp(prefs.Opacity, MinOpacity, MaxOpacity)
            : 1.0;

        return prefs with
        {
            Width = width,
            Height = height,
            ExpandedWidth = expandedW,
            ExpandedHeight = expandedH,
            CompactWidth = compactW,
            CompactHeight = compactH,
            Opacity = opacity
        };
    }

    /// <summary>
    /// Restores window bounds inside the currently visible monitor area, handling resolution changes,
    /// disconnected monitors, and previously invalid coordinates.
    /// </summary>
    public static Rect RestoreBoundsWithinScreen(
        TaskNoteWindowPreferences preferences,
        Rect? virtualScreenOverride = null,
        Rect? workAreaOverride = null)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        var sanitized = Sanitize(preferences);

        var virtualScreen = virtualScreenOverride ?? GetSystemVirtualScreen();
        var workArea = workAreaOverride ?? GetSystemWorkArea();

        if (virtualScreen.Width <= 0 || virtualScreen.Height <= 0)
            virtualScreen = new Rect(0, 0, 1920, 1080);
        if (workArea.Width <= 0 || workArea.Height <= 0)
            workArea = virtualScreen;

        var targetWidth = sanitized.IsCompact ? sanitized.CompactWidth : sanitized.ExpandedWidth;
        var targetHeight = sanitized.IsCompact ? sanitized.CompactHeight : sanitized.ExpandedHeight;

        var maxAllowedWidth = Math.Max(MinWindowWidth, virtualScreen.Width);
        var maxAllowedHeight = Math.Max(MinWindowHeight, virtualScreen.Height);

        var width = Math.Clamp(targetWidth, MinWindowWidth, maxAllowedWidth);
        var height = Math.Clamp(targetHeight, MinWindowHeight, maxAllowedHeight);

        double left = sanitized.Left;
        double top = sanitized.Top;

        if (!double.IsFinite(left) || !double.IsFinite(top))
        {
            left = workArea.Left + Math.Max(0, (workArea.Width - width) / 2);
            top = workArea.Top + Math.Max(0, (workArea.Height - height) / 2);
        }

        var maxLeft = Math.Max(virtualScreen.Left, virtualScreen.Right - width);
        var maxTop = Math.Max(virtualScreen.Top, virtualScreen.Bottom - height);

        left = Math.Clamp(left, virtualScreen.Left, maxLeft);
        top = Math.Clamp(top, virtualScreen.Top, maxTop);

        return new Rect(left, top, width, height);
    }

    private static Rect GetSystemVirtualScreen() => new(
        SystemParameters.VirtualScreenLeft,
        SystemParameters.VirtualScreenTop,
        Math.Max(MinWindowWidth, SystemParameters.VirtualScreenWidth),
        Math.Max(MinWindowHeight, SystemParameters.VirtualScreenHeight));

    private static Rect GetSystemWorkArea()
    {
        var area = SystemParameters.WorkArea;
        return new Rect(
            area.Left,
            area.Top,
            Math.Max(MinWindowWidth, area.Width),
            Math.Max(MinWindowHeight, area.Height));
    }

    private Dictionary<Guid, TaskNoteWindowPreferences> ReadAllLocked()
    {
        if (!File.Exists(FilePath))
            return [];

        try
        {
            var json = File.ReadAllText(FilePath);
            var list = JsonSerializer.Deserialize<List<TaskNoteWindowPreferences>>(json, JsonOptions);
            if (list == null) return [];

            var result = new Dictionary<Guid, TaskNoteWindowPreferences>();
            foreach (var item in list)
            {
                if (item != null && item.NoteId != Guid.Empty)
                    result[item.NoteId] = Sanitize(item);
            }
            return result;
        }
        catch
        {
            return [];
        }
    }

    private void WriteAllLocked(Dictionary<Guid, TaskNoteWindowPreferences> items)
    {
        var parent = Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(parent);
        var temporary = Path.Combine(parent, $".{Path.GetFileName(FilePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(items.Values.OrderBy(x => x.NoteId).ToList(), JsonOptions);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

