using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MaestriniDev.Services;

public sealed class ClipboardScreenshotWatcherService : IDisposable
{
    private const int WmClipboardUpdate = 0x031D;

    private readonly Dispatcher _dispatcher;
    private readonly HwndSource _hwndSource;
    private readonly bool _listening;
    private readonly CancellationTokenSource _cts = new();
    private bool _disposed;

    public event Action<BitmapSource, string>? ScreenshotCaptured;

    public ClipboardScreenshotWatcherService()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;

        var parameters = new HwndSourceParameters("MaestriniDev.ClipboardScreenshotWatcher")
        {
            ParentWindow = new IntPtr(-3) // HWND_MESSAGE
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
        _listening = AddClipboardFormatListener(_hwndSource.Handle);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmClipboardUpdate && !_disposed)
        {
            if (!IsOwnedByCurrentProcess())
            {
                _ = TryReadClipboardImageWithRetryAsync(_cts.Token);
            }
        }

        return IntPtr.Zero;
    }

    private async Task TryReadClipboardImageWithRetryAsync(CancellationToken token)
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            if (token.IsCancellationRequested || _disposed)
                return;

            if (attempt > 0)
            {
                try
                {
                    await Task.Delay(60, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            var outcome = await _dispatcher.InvokeAsync(() =>
            {
                if (_disposed || IsOwnedByCurrentProcess())
                    return (Done: true, Image: (BitmapSource?)null);

                try
                {
                    var image = TryExtractClipboardImage();
                    return (Done: true, Image: image);
                }
                catch (COMException)
                {
                    return (Done: false, Image: (BitmapSource?)null);
                }
                catch
                {
                    return (Done: true, Image: (BitmapSource?)null);
                }
            });

            if (outcome.Image != null)
            {
                ScreenshotCaptured?.Invoke(outcome.Image, "Captura (Área de Transferência)");
                return;
            }

            if (outcome.Done)
                return;
        }
    }

    private static BitmapSource? TryExtractClipboardImage()
    {
        if (Clipboard.ContainsData("PNG") && Clipboard.GetData("PNG") is MemoryStream pngStream)
        {
            pngStream.Position = 0;
            var decoder = new PngBitmapDecoder(pngStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count > 0)
            {
                var frame = decoder.Frames[0];
                if (frame.CanFreeze && !frame.IsFrozen)
                    frame.Freeze();
                return frame;
            }
        }

        if (Clipboard.ContainsImage())
        {
            var image = Clipboard.GetImage();
            if (image != null)
            {
                if (image.CanFreeze && !image.IsFrozen)
                    image.Freeze();
                return image;
            }
        }

        return null;
    }

    private static bool IsOwnedByCurrentProcess()
    {
        var owner = GetClipboardOwner();
        if (owner == IntPtr.Zero)
            return false;

        _ = GetWindowThreadProcessId(owner, out var pid);
        return pid != 0 && pid == (uint)Environment.ProcessId;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _cts.Cancel();

        if (_listening)
            RemoveClipboardFormatListener(_hwndSource.Handle);

        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
        _cts.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetClipboardOwner();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
