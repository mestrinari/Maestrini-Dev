using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Services;

namespace MaestriniDev.Windows;

public partial class MacroConfiguravelWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private readonly Brush _defaultBackground;
    private MacroTecladoConfig _config;

    private Point? _dragStartScreen;
    private Point _windowStart;
    private bool _wasDragged;
    private bool _isMovementLocked;
    private bool _isExecuting;

    public MacroConfiguravelWindow() : this(MacroTecladoConfig.CarregarPadrao())
    {
    }

    public MacroConfiguravelWindow(MacroTecladoConfig config)
    {
        InitializeComponent();

        _defaultBackground = ActionButton.Background;
        _config = config?.Clonar() ?? new MacroTecladoConfig();

        ShowActivated = false;
        Topmost = true;

        AtualizarVisualBotao();
    }

    public MacroTecladoConfig ConfigAtual => _config.Clonar();

    public void AplicarConfiguracao(MacroTecladoConfig novaConfig, bool salvarPadrao = true)
    {
        _config = novaConfig?.Clonar() ?? new MacroTecladoConfig();
        AtualizarVisualBotao();

        if (salvarPadrao)
            MacroTecladoConfig.SalvarNoRepositorio(_config);
    }

    private void AtualizarVisualBotao()
    {
        Width = Math.Clamp(_config.LarguraBotao > 0 ? _config.LarguraBotao : 116, 60, 600);
        Height = Math.Clamp(_config.AlturaBotao > 0 ? _config.AlturaBotao : 58, 36, 300);
        ActionButton.Content = _config.ObterRotuloBotao();
        ActionButton.ToolTip = _config.ObterResumoCompleto();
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
        var source = e.OriginalSource as DependencyObject;
        if (IsControl(source, CloseButton) || IsControl(source, ConfigButton))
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

        var source = e.OriginalSource as DependencyObject;
        if (_isMovementLocked ||
            IsControl(source, CloseButton) ||
            IsControl(source, ConfigButton))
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

    private static bool IsControl(DependencyObject? source, DependencyObject target)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, target))
                return true;

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private void Config_Click(object sender, RoutedEventArgs e)
    {
        AbrirModalConfiguracao();
    }

    private void AbrirModalConfiguracao()
    {
        var modal = new MacroConfigModalWindow(_config);
        if (modal.ShowDialog() == true)
            AplicarConfiguracao(modal.ResultadoConfig);
    }

    private async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (_wasDragged || _isExecuting)
            return;

        if (_config.Passos.Count == 0)
        {
            AbrirModalConfiguracao();
            return;
        }

        _isExecuting = true;
        try
        {
            await Task.Delay(25);
            var ok = await ExecutarSequenciaAsync(_config.Passos);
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

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private static async Task<bool> ExecutarSequenciaAsync(IReadOnlyList<PassoMacroTeclado> passos)
    {
        var size = Marshal.SizeOf<INPUT>();
        var sucessoGeral = true;

        for (var i = 0; i < passos.Count; i++)
        {
            var passo = passos[i];
            if (passo.Teclas.Count == 0)
                continue;

            var down = new INPUT[passo.Teclas.Count];
            for (var k = 0; k < passo.Teclas.Count; k++)
                down[k] = CreateKey(passo.Teclas[k], release: false);

            var up = new INPUT[passo.Teclas.Count];
            for (var k = 0; k < passo.Teclas.Count; k++)
                up[k] = CreateKey(passo.Teclas[passo.Teclas.Count - 1 - k], release: true);

            var sentDown = SendInput((uint)down.Length, down, size);
            await Task.Delay(20);
            var sentUp = SendInput((uint)up.Length, up, size);

            if (sentDown != (uint)down.Length || sentUp != (uint)up.Length)
                sucessoGeral = false;

            if (i < passos.Count - 1 && passo.AtrasoMs > 0)
                await Task.Delay(passo.AtrasoMs);
        }

        return sucessoGeral;
    }

    private static INPUT CreateKey(ushort key, bool release)
    {
        var flags = release ? KEYEVENTF_KEYUP : 0u;
        if (CatalogoTeclasVirtuais.EhTeclaEstendida(key))
            flags |= KEYEVENTF_EXTENDEDKEY;

        return new INPUT
        {
            Type = INPUT_KEYBOARD,
            Data = new INPUTUNION
            {
                Keyboard = new KEYBDINPUT
                {
                    VirtualKey = key,
                    ScanCode = (ushort)MapVirtualKey(key, 0),
                    Flags = flags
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
    private static extern uint SendInput(
        uint inputCount,
        INPUT[] inputs,
        int size
    );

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

