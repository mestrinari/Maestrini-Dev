using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace MaestriniDev.Services;

public sealed class ScreenshotsFolderWatcherService : IDisposable
{
    private static readonly Guid FolderIdScreenshots = new("B7BEDE81-DF94-4682-A7D8-57A52620B8F6");
    private readonly FileSystemWatcher? _watcher;
    private readonly CancellationTokenSource _cts = new();
    private bool _disposed;

    public string? WatchedFolderPath { get; }
    public event Action<string, byte[]>? ScreenshotFileCaptured;

    public ScreenshotsFolderWatcherService()
    {
        WatchedFolderPath = ResolveScreenshotsFolder();
        if (string.IsNullOrWhiteSpace(WatchedFolderPath) || !Directory.Exists(WatchedFolderPath))
            return;

        _watcher = new FileSystemWatcher(WatchedFolderPath, "*.png")
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.Size,
            EnableRaisingEvents = true
        };

        _watcher.Created += OnFileChanged;
        _watcher.Renamed += OnFileChanged;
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
        if (_watcher != null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Created -= OnFileChanged;
            _watcher.Renamed -= OnFileChanged;
            _watcher.Dispose();
        }
        _cts.Dispose();
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(
        [MarshalAs(UnmanagedType.LPStruct)] Guid rfid,
        uint dwFlags,
        IntPtr hToken,
        out IntPtr ppszPath);
}

