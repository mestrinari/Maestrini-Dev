using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace MaestriniDev.Services;

public sealed class ScreenshotsFolderWatcherService : IDisposable
{
    private static readonly Guid FolderIdScreenshots = new("B7BEDE81-DF94-4682-A7D8-57A52620B8F6");
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly CancellationTokenSource _cts = new();
    private bool _disposed;

    public string? WatchedFolderPath { get; }
    public event Action<string, byte[]>? ScreenshotFileCaptured;

    public ScreenshotsFolderWatcherService()
    {
        WatchedFolderPath = ResolveScreenshotsFolder();
        foreach (var folder in EnumerateCandidateFolders(WatchedFolderPath))
        {
            if (!Directory.Exists(folder))
                continue;

            try
            {
                var watcher = new FileSystemWatcher(folder, "*.png")
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.Size,
                    EnableRaisingEvents = true
                };

                watcher.Created += OnFileChanged;
                watcher.Renamed += OnFileChanged;
                _watchers.Add(watcher);
            }
            catch
            {
            }
        }
    }

    public static string ResolveScreenshotsFolder()
    {
        if (SHGetKnownFolderPath(FolderIdScreenshots, 0, IntPtr.Zero, out var ptr) == 0 && ptr != IntPtr.Zero)
        {
            try
            {
                var path = Marshal.PtrToStringUni(ptr);
                if (!string.IsNullOrWhiteSpace(path))
                    return path;
            }
            finally
            {
                Marshal.FreeCoTaskMem(ptr);
            }
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            "Screenshots");
    }

    private static IReadOnlyList<string> EnumerateCandidateFolders(string primaryFolder)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();

        void Add(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                return;
            try
            {
                var full = Path.GetFullPath(candidate);
                if (seen.Add(full))
                    list.Add(full);
            }
            catch
            {
            }
        }

        Add(primaryFolder);

        var myPictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (!string.IsNullOrWhiteSpace(myPictures))
        {
            Add(Path.Combine(myPictures, "Screenshots"));
            Add(Path.Combine(myPictures, "Capturas de tela"));
        }

        var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        if (!string.IsNullOrWhiteSpace(oneDrive))
        {
            Add(Path.Combine(oneDrive, "Pictures", "Screenshots"));
            Add(Path.Combine(oneDrive, "Imagens", "Capturas de tela"));
            Add(Path.Combine(oneDrive, "Imagens", "Screenshots"));
        }

        return list;
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        if (_disposed || string.IsNullOrWhiteSpace(e.FullPath))
            return;

        _ = Task.Run(() => TryReadWithRetryAsync(e.FullPath, _cts.Token));
    }

    private async Task TryReadWithRetryAsync(string filePath, CancellationToken token)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (token.IsCancellationRequested)
                return;

            try
            {
                await Task.Delay(80, token).ConfigureAwait(false);
                if (!File.Exists(filePath))
                    continue;

                await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length == 0)
                    continue;

                var bytes = new byte[stream.Length];
                var read = await stream.ReadAsync(bytes, token).ConfigureAwait(false);
                if (read <= 0)
                    continue;

                if (read < bytes.Length)
                    Array.Resize(ref bytes, read);

                ScreenshotFileCaptured?.Invoke(filePath, bytes);
                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException)
            {
            }
            catch
            {
                return;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _cts.Cancel();
        foreach (var watcher in _watchers)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Created -= OnFileChanged;
                watcher.Renamed -= OnFileChanged;
                watcher.Dispose();
            }
            catch
            {
            }
        }
        _watchers.Clear();
        _cts.Dispose();
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(
        [MarshalAs(UnmanagedType.LPStruct)] Guid rfid,
        uint dwFlags,
        IntPtr hToken,
        out IntPtr ppszPath);
}
