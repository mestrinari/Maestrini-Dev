using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace MaestriniDev.Services;

public sealed class GlobalScreenshotHotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkSnapshot = 0x2C;
    private const int ErrorHotkeyAlreadyRegistered = 1409;

    private const int HotkeyIdPrintScreen = 0x4D01;
    private const int HotkeyIdAltPrintScreen = 0x4D02;
    private const int HotkeyIdSecondaryRegion = 0x4D03;

    private readonly HwndSource _hwndSource;
    private bool _registeredPrintScreen;
    private bool _registeredAltPrintScreen;
    private bool _registeredSecondary;
    private bool _disposed;

    public bool PrintScreenHotkeyReservedBySystem { get; private set; }
    public event Action? RegionCaptureRequested;
    public event Action? FullscreenCaptureRequested;

    public GlobalScreenshotHotkeyService(bool enablePrintScreen, bool enableSecondaryRegion)
    {
        var parameters = new HwndSourceParameters("MaestriniDev.ScreenshotHotkeys")
        {
            ParentWindow = new IntPtr(-3) // HWND_MESSAGE
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);

        if (enablePrintScreen)
        {
            _registeredPrintScreen = RegisterHotKey(_hwndSource.Handle, HotkeyIdPrintScreen, ModNoRepeat, VkSnapshot);
            if (!_registeredPrintScreen && Marshal.GetLastWin32Error() == ErrorHotkeyAlreadyRegistered)
                PrintScreenHotkeyReservedBySystem = true;

            _registeredAltPrintScreen = RegisterHotKey(_hwndSource.Handle, HotkeyIdAltPrintScreen, ModAlt | ModNoRepeat, VkSnapshot);
        }

        if (enableSecondaryRegion)
        {
            _registeredSecondary = RegisterHotKey(_hwndSource.Handle, HotkeyIdSecondaryRegion, ModControl | ModShift | ModNoRepeat, VkSnapshot);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && !_disposed)
        {
            var id = wParam.ToInt32();
            if (id == HotkeyIdPrintScreen || id == HotkeyIdSecondaryRegion)
            {
                handled = true;
                RegionCaptureRequested?.Invoke();
            }
            else if (id == HotkeyIdAltPrintScreen)
            {
                handled = true;
                FullscreenCaptureRequested?.Invoke();
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        try
        {
            if (_registeredPrintScreen)
                UnregisterHotKey(_hwndSource.Handle, HotkeyIdPrintScreen);
            if (_registeredAltPrintScreen)
                UnregisterHotKey(_hwndSource.Handle, HotkeyIdAltPrintScreen);
            if (_registeredSecondary)
                UnregisterHotKey(_hwndSource.Handle, HotkeyIdSecondaryRegion);
        }
        catch
        {
        }

        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

