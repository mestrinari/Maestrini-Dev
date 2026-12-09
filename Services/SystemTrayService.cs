using System;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace MaestriniDev.Services;

public sealed class SystemTrayService : IDisposable
{
    private const int WmUser = 0x0400;
    private const int WmTrayIcon = WmUser + 1;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;

    private const uint NimAdd = 0x00000000;
    private const uint NimDelete = 0x00000002;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;

    private readonly HwndSource _hwndSource;
    private readonly ContextMenu _contextMenu;
    private readonly Action _onShowPet;
    private readonly IntPtr _iconHandle;
    private readonly bool _ownsIconHandle;
    private bool _iconAdded;
    private bool _disposed;

    public SystemTrayService(
        Action onOpenTextEditor,
        Action onOpenImageEditor,
        Action onCaptureRegion,
        Action onShowPet,
        Action onOpenSettings,
        Action onExit)
    {
        _onShowPet = onShowPet ?? throw new ArgumentNullException(nameof(onShowPet));

        var parameters = new HwndSourceParameters("MaestriniDev.SystemTray")
        {
            ParentWindow = new IntPtr(-3) // HWND_MESSAGE
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);

        _contextMenu = new ContextMenu();
        _contextMenu.Items.Add(CreateItem("📝 Abrir Editor de Texto", onOpenTextEditor));
        _contextMenu.Items.Add(CreateItem("🖼️ Abrir Editor de Imagem", onOpenImageEditor));
        _contextMenu.Items.Add(CreateItem("📷 Capturar Região da Tela", onCaptureRegion));
        _contextMenu.Items.Add(CreateItem("🐼 Mostrar Pet", onShowPet));
        _contextMenu.Items.Add(CreateItem("🪟 Integração com o Windows…", onOpenSettings));
        _contextMenu.Items.Add(new Separator());
        _contextMenu.Items.Add(CreateItem("Sair", onExit));

        (_iconHandle, _ownsIconHandle) = LoadTrayIcon();

        var data = CreateNotifyIconData();
        _iconAdded = Shell_NotifyIconW(NimAdd, ref data);
    }

    private static MenuItem CreateItem(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action?.Invoke();
        return item;
    }

    private static (IntPtr Handle, bool OwnsHandle) LoadTrayIcon()
    {
        var exePath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            ushort iconIndex = 0;
            var hIcon = ExtractAssociatedIconW(IntPtr.Zero, exePath, ref iconIndex);
            if (hIcon != IntPtr.Zero)
                return (hIcon, true);
        }

        return (LoadIconW(IntPtr.Zero, new IntPtr(32512)), false);
    }

    private NOTIFYICONDATAW CreateNotifyIconData()
    {
        return new NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwndSource.Handle,
            uID = 1,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = WmTrayIcon,
            hIcon = _iconHandle,
            szTip = "Maestrini Dev"
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmTrayIcon && !_disposed)
        {
            var eventId = lParam.ToInt32() & 0xFFFF;
            if (eventId == WmRButtonUp || eventId == WmContextMenu)
            {
                handled = true;
                SetForegroundWindow(_hwndSource.Handle);
                _contextMenu.Placement = PlacementMode.MousePoint;
                _contextMenu.IsOpen = true;
            }
            else if (eventId == WmLButtonDblClk)
            {
                handled = true;
                _onShowPet();
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_iconAdded)
        {
            var data = CreateNotifyIconData();
            Shell_NotifyIconW(NimDelete, ref data);
            _iconAdded = false;
        }

        if (_ownsIconHandle && _iconHandle != IntPtr.Zero)
            DestroyIcon(_iconHandle);

        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ExtractAssociatedIconW(IntPtr hInst, string lpIconPath, ref ushort lpiIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}

