using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace MaestriniDev.Services;

public sealed class ClipboardScreenshotWatcherService : IDisposable
{
    private const int WmClipboardUpdate = 0x031D;

    private readonly HwndSource _hwndSource;
    private readonly bool _listening;
    private bool _disposed;

    public event Action<BitmapSource, string>? ScreenshotCaptured;

    public ClipboardScreenshotWatcherService()
    {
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
            try
            {
                var ownerProcess = GetClipboardOwnerProcessName();
                if (IsWindowsSnippingProcess(ownerProcess) && Clipboard.ContainsImage())
                {
                    var image = Clipboard.GetImage();
                    if (image != null)
                    {
                        if (image.CanFreeze && !image.IsFrozen)
                            image.Freeze();

                        ScreenshotCaptured?.Invoke(image, "Captura do Windows");
                    }
                }
            }
            catch
            {
            }
        }

        return IntPtr.Zero;
    }

    private static bool IsWindowsSnippingProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return false;

        return processName.Equals("ScreenClippingHost", StringComparison.OrdinalIgnoreCase) ||
               processName.Equals("SnippingTool", StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetClipboardOwnerProcessName()
    {
        var owner = GetClipboardOwner();
        if (owner == IntPtr.Zero)
            return null;

        _ = GetWindowThreadProcessId(owner, out var pid);
        if (pid == 0)
            return null;

        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_listening)
            RemoveClipboardFormatListener(_hwndSource.Handle);

        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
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

