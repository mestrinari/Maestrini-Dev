
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace MaestriniDev.Services;

public sealed class MousePrintGestureService : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_XBUTTONDOWN = 0x020B;

    private readonly Dispatcher _dispatcher;
    private readonly HookProc _callback;

    private IntPtr _hook;
    private IntPtr _monitor;
    private RECT _bounds;

    private int _startCorner = -1;
    private int _lastCorner = -1;
    private int _transitions;

    private long _startedAt;
    private long _lastCaptureAt;

    public int CornerSize { get; set; } = 80;
    public int MaxDurationMs { get; set; } = 3000;
    public int CooldownMs { get; set; } = 2000;

    public event Action? GestureTriggered;

    public MousePrintGestureService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _callback = MouseCallback;

        _hook = SetWindowsHookEx(
            WH_MOUSE_LL,
            _callback,
            GetModuleHandle(null),
            0
        );

        if (_hook == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private IntPtr MouseCallback(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            int msg = message.ToInt32();

            if (msg == WM_MOUSEMOVE)
            {
                var mouse = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(data);
                ProcessMovement(mouse.Point);
            }
            else if (
                msg == WM_LBUTTONDOWN ||
                msg == WM_RBUTTONDOWN ||
                msg == WM_MBUTTONDOWN ||
                msg == WM_XBUTTONDOWN
            )
            {
                ResetGesture();
            }
        }

        return CallNextHookEx(_hook, code, message, data);
    }

    private void ProcessMovement(POINT point)
    {
        if (_monitor == IntPtr.Zero || !Contains(_bounds, point))
        {
            IntPtr monitor = MonitorFromPoint(point, 2);

            if (monitor == IntPtr.Zero)
            {
                ResetGesture(true);
                return;
            }

            if (monitor != _monitor)
            {
                var info = new MONITORINFO
                {
                    cbSize = Marshal.SizeOf<MONITORINFO>()
                };

                if (!GetMonitorInfo(monitor, ref info))
                {
                    ResetGesture(true);
                    return;
                }

                _monitor = monitor;
                _bounds = info.rcMonitor;

                ResetGesture(true);
            }
        }

        int corner = GetCorner(point);

        if (corner == -1)
        {
            _lastCorner = -1;
            return;
        }

        if (corner == _lastCorner)
            return;

        _lastCorner = corner;

        long now = Environment.TickCount64;

        if (_lastCaptureAt != 0 &&
            now - _lastCaptureAt < CooldownMs)
            return;

        if (_startCorner == -1 ||
            now - _startedAt > MaxDurationMs)
        {
            StartGesture(corner, now);
            return;
        }

        int expected = (_startCorner + _transitions + 1) % 4;

        if (corner != expected)
        {
            StartGesture(corner, now);
            return;
        }

        _transitions++;

        if (_transitions == 4)
        {
            _lastCaptureAt = now;
            ResetGesture();

            _dispatcher.BeginInvoke(
                new Action(() =>
                {
                    if (GestureTriggered != null)
                        GestureTriggered.Invoke();
                    else
                        TakeScreenshot();
                }),
                DispatcherPriority.Background
            );
        }
    }

    private void StartGesture(int corner, long time)
    {
        _startCorner = corner;
        _transitions = 0;
        _startedAt = time;
    }

    private int GetCorner(POINT point)
    {
        bool left = point.X < _bounds.Left + CornerSize;
        bool right = point.X >= _bounds.Right - CornerSize;
        bool top = point.Y < _bounds.Top + CornerSize;
        bool bottom = point.Y >= _bounds.Bottom - CornerSize;

        if (left && top) return 0;
        if (right && top) return 1;
        if (right && bottom) return 2;
        if (left && bottom) return 3;

        return -1;
    }

    private void ResetGesture(bool resetCorner = false)
    {
        _startCorner = -1;
        _transitions = 0;
        _startedAt = 0;

        if (resetCorner)
            _lastCorner = -1;
    }

    private static bool Contains(RECT rect, POINT point)
    {
        return point.X >= rect.Left &&
               point.X < rect.Right &&
               point.Y >= rect.Top &&
               point.Y < rect.Bottom;
    }

    private static void TakeScreenshot()
    {
        INPUT[] inputs =
        [
            Key(0x5B, false),
            Key(0x2C, false),
            Key(0x2C, true),
            Key(0x5B, true)
        ];

        _ = SendInput(
            (uint)inputs.Length,
            inputs,
            Marshal.SizeOf<INPUT>()
        );
    }

    private static INPUT Key(ushort key, bool release)
    {
        return new INPUT
        {
            Type = 1,
            Data = new INPUTUNION
            {
                Keyboard = new KEYBDINPUT
                {
                    VirtualKey = key,
                    Flags = release ? 2u : 0u
                }
            }
        };
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }

    private delegate IntPtr HookProc(
        int code,
        IntPtr message,
        IntPtr data
    );

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)]
        public MOUSEINPUT Mouse;

        [FieldOffset(0)]
        public KEYBDINPUT Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint Type;
        public INPUTUNION Data;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(
        int hook,
        HookProc callback,
        IntPtr module,
        uint threadId
    );

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(
        IntPtr hook,
        int code,
        IntPtr message,
        IntPtr data
    );

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(
        POINT point,
        uint flags
    );

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(
        IntPtr monitor,
        ref MONITORINFO info
    );

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? module);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(
        uint count,
        INPUT[] inputs,
        int size
    );
}
