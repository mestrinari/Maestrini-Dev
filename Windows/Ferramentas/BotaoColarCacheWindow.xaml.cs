using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MaestriniDev.Services;

namespace MaestriniDev.Windows;

public partial class BotaoColarCacheWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private readonly Brush _defaultBackground;
    private readonly string _textoParaColar;

    private Point? _dragStartScreen;
    private Point _windowStart;
    private bool _wasDragged;
    private bool _isMovementLocked;
    private bool _isExecuting;

    public BotaoColarCacheWindow(string textoParaColar, string? rotulo = null)
    {
        InitializeComponent();

        _textoParaColar = textoParaColar ?? string.Empty;
        _defaultBackground = ActionButton.Background;

        var label = string.IsNullOrWhiteSpace(rotulo)
            ? CriarRotuloCurto(_textoParaColar)
            : rotulo.Trim();

        ActionLabelText.Text = label;
        ActionButton.ToolTip = _textoParaColar;

        ShowActivated = false;
        Topmost = true;
    }

    public static void CriarEmTela(string texto, string? rotulo = null, int? offsetIndice = null)
    {
        var existentes = Application.Current.Windows.OfType<BotaoColarCacheWindow>().Count();
        var indice = offsetIndice ?? existentes;

        var botao = new BotaoColarCacheWindow(texto, rotulo);
        var area = SystemParameters.WorkArea;
        var coluna = indice % 4;
        var linha = indice / 4;

        botao.Left = area.Left + (area.Width - botao.Width) / 2 + (coluna * 144) - 210;
        botao.Top = area.Top + (area.Height - botao.Height) / 2 + (linha * 66);
        botao.Show();
    }

    private static string CriarRotuloCurto(string texto)
    {
        var limpo = texto
            .Replace("\r\n", " ")
            .Replace("\n", " ")
            .Replace("\t", " ")
            .Trim();

        if (string.IsNullOrEmpty(limpo))
            return "Colar";

        return limpo.Length <= 18 ? limpo : limpo[..18] + "…";
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var handle = new WindowInteropHelper(this).Handle;
        var exStyle = GetWindowLongPtr(handle, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(handle, GWL_EXSTYLE, new IntPtr(exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW));

        var source = HwndSource.FromHwnd(handle);
        source?.AddHook(WndProc);
    }

    private static IntPtr WndProc(
        IntPtr hwnd,
        int msg,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(MA_NOACTIVATE);
        }

        return IntPtr.Zero;
    }

    private void Window_PreviewMouseRightButtonDown(
        object sender,
        MouseButtonEventArgs e)
    {
        if (IsCloseButton(e.OriginalSource as DependencyObject))
            return;

        _isMovementLocked = !_isMovementLocked;
        _dragStartScreen = null;
        _wasDragged = false;
        LockIndicator.Visibility = _isMovementLocked ? Visibility.Visible : Visibility.Collapsed;
        e.Handled = true;
    }

    private void Window_PreviewMouseLeftButtonDown(
        object sender,
        MouseButtonEventArgs e)
    {
        _wasDragged = false;

        if (_isMovementLocked || IsCloseButton(e.OriginalSource as DependencyObject))
        {
            _dragStartScreen = null;
            return;
        }

        _dragStartScreen = PointToScreen(e.GetPosition(this));
        _windowStart = new Point(Left, Top);
    }

    private void Window_PreviewMouseMove(
        object sender,
        MouseEventArgs e)
    {
        if (_isMovementLocked ||
            _dragStartScreen is not Point start ||
            e.LeftButton != MouseButtonState.Pressed)
            return;

        var current = PointToScreen(e.GetPosition(this));
        var deltaPixels = current - start;

        var source = PresentationSource.FromVisual(this);
        var delta = source?.CompositionTarget?
            .TransformFromDevice.Transform(deltaPixels)
            ?? deltaPixels;

        if (!_wasDragged &&
            Math.Abs(delta.X) <= 4 &&
            Math.Abs(delta.Y) <= 4)
            return;

        _wasDragged = true;

        Left = _windowStart.X + delta.X;
        Top = _windowStart.Y + delta.Y;
    }

    private void Window_PreviewMouseLeftButtonUp(
        object sender,
        MouseButtonEventArgs e)
    {
        _dragStartScreen = null;
    }

    private bool IsCloseButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, CloseButton))
                return true;

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (_wasDragged || _isExecuting)
            return;

        _isExecuting = true;
        try
        {
            var copiou = ClipboardCacheService.Instance.DefinirTextoNoClipboardSemCapturar(_textoParaColar);
            if (!copiou)
            {
                await FlashFeedbackAsync(false);
                return;
            }

            await Task.Delay(30);
            var ok = await SendCtrlVAsync();
            await FlashFeedbackAsync(ok);
        }
        finally
        {
            _isExecuting = false;
        }
    }

    private async Task FlashFeedbackAsync(bool success)
    {
        ActionButton.Background = new SolidColorBrush(
            success ? Color.FromRgb(22, 101, 52) : Color.FromRgb(153, 27, 27));
        await Task.Delay(220);
        ActionButton.Background = _defaultBackground;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    public static async Task<bool> SendCtrlVAsync()
    {
        var down = new[]
        {
            CreateKey(TeclasVirtuais.TECLA_CTRL, false),
            CreateKey(TeclasVirtuais.TECLA_V, false)
        };

        var up = new[]
        {
            CreateKey(TeclasVirtuais.TECLA_V, true),
            CreateKey(TeclasVirtuais.TECLA_CTRL, true)
        };

        var size = Marshal.SizeOf<INPUT>();
        var sentDown = SendInput((uint)down.Length, down, size);
        await Task.Delay(20);
        var sentUp = SendInput((uint)up.Length, up, size);

        return sentDown == (uint)down.Length && sentUp == (uint)up.Length;
    }

    private static INPUT CreateKey(ushort key, bool release)
    {
        return new INPUT
        {
            Type = INPUT_KEYBOARD,
            Data = new INPUTUNION
            {
                Keyboard = new KEYBDINPUT
                {
                    VirtualKey = key,
                    ScanCode = (ushort)MapVirtualKey(key, 0),
                    Flags = release ? KEYEVENTF_KEYUP : 0u
                }
            }
        };
    }

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
        => IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        => IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, INPUT[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint Type;
        public INPUTUNION Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)]
        public KEYBDINPUT Keyboard;

        [FieldOffset(0)]
        public MOUSEINPUT Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }
}

