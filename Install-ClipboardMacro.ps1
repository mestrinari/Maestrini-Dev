#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$ProjectRoot = $PSScriptRoot
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($ProjectRoot)) {
    $ProjectRoot = (Get-Location).Path
}

# Validação de segurança: garante que estamos na pasta do projeto MaestriniDev
$csproj = Get-ChildItem -Path $ProjectRoot -Filter "*.csproj" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $csproj) {
    throw "Nenhum arquivo .csproj encontrado em '$ProjectRoot'. Execute o script na raiz do projeto MaestriniDev ou passe -ProjectRoot 'C:\Caminho\Do\Projeto'."
}

Write-Host "Instalando pacote Clipboard Macro em: $ProjectRoot ($($csproj.Name))" -ForegroundColor Cyan

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Write-IdempotentFile {
    param(
        [Parameter(Mandatory = $true)][string]$RelativePath,
        [Parameter(Mandatory = $true)][string]$Content
    )

    $fullPath = Join-Path $ProjectRoot $RelativePath
    $directory = Split-Path -Path $fullPath -Parent

    if (-not (Test-Path -LiteralPath $directory)) {
        New-Item -ItemType Directory -Path $directory -Force | Out-Null
        Write-Host "  [DIR]  Criado: $directory" -ForegroundColor DarkGray
    }

    # Normaliza para CRLF padrão Windows/Visual Studio
    $normalizedContent = ($Content.TrimStart("`r", "`n") -replace "`r?`n", "`r`n") + "`r`n"

    if (Test-Path -LiteralPath $fullPath) {
        $existingContent = [System.IO.File]::ReadAllText($fullPath, $utf8NoBom)
        if ($existingContent -ceq $normalizedContent) {
            Write-Host "  [SKIP] Sem alterações: $RelativePath" -ForegroundColor DarkYellow
            return
        }
        [System.IO.File]::WriteAllText($fullPath, $normalizedContent, $utf8NoBom)
        Write-Host "  [UPD]  Atualizado:     $RelativePath" -ForegroundColor Green
    }
    else {
        [System.IO.File]::WriteAllText($fullPath, $normalizedContent, $utf8NoBom)
        Write-Host "  [NEW]  Criado:         $RelativePath" -ForegroundColor Green
    }
}

# 1. Services\WindowPositionStore.cs
Write-IdempotentFile -RelativePath "Services\WindowPositionStore.cs" -Content @'
using System;
using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services
{
    public sealed class FloatingClipConfig
    {
        public double Left { get; set; } = double.NaN;
        public double Top { get; set; } = double.NaN;
        public int MaxCacheItems { get; set; } = 20;
    }

    public static class WindowPositionStore
    {
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaestriniDev",
            "floating-clip-config.json");

        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public static FloatingClipConfig Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                    return new FloatingClipConfig();

                string json = File.ReadAllText(FilePath);
                return JsonSerializer.Deserialize<FloatingClipConfig>(json) ?? new FloatingClipConfig();
            }
            catch
            {
                return new FloatingClipConfig();
            }
        }

        public static void Save(FloatingClipConfig config)
        {
            try
            {
                string? directory = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                string json = JsonSerializer.Serialize(config, JsonOptions);

                if (File.Exists(FilePath) && File.ReadAllText(FilePath) == json)
                    return;

                File.WriteAllText(FilePath, json);
            }
            catch
            {
                // Falha silenciosa em caso de lock temporário
            }
        }
    }
}
'@

# 2. Services\ClipboardHistoryService.cs
Write-IdempotentFile -RelativePath "Services\ClipboardHistoryService.cs" -Content @'
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Windows;

namespace MaestriniDev.Services
{
    public sealed class ClipboardItem
    {
        public Guid Id { get; init; } = Guid.NewGuid();
        public string Title { get; set; } = string.Empty;
        public string Content { get; init; } = string.Empty;
        public DateTime CapturedAt { get; init; } = DateTime.Now;

        public string TimeFormatted => CapturedAt.ToString("HH:mm:ss");

        public string Preview
        {
            get
            {
                string singleLine = Content.Replace("\r", "").Replace("\n", " ").Trim();
                return singleLine.Length > 90 ? singleLine[..90] + "..." : singleLine;
            }
        }
    }

    public sealed class ClipboardHistoryService : INotifyPropertyChanged
    {
        private int _maxItems;
        private bool _isInternalCopy;

        public event PropertyChangedEventHandler? PropertyChanged;

        public ObservableCollection<ClipboardItem> Items { get; } = new();

        public ClipboardHistoryService()
        {
            FloatingClipConfig cfg = WindowPositionStore.Load();
            _maxItems = Math.Clamp(cfg.MaxCacheItems, 1, 200);
        }

        public int MaxItems
        {
            get => _maxItems;
            set
            {
                int clamped = Math.Clamp(value, 1, 200);
                if (_maxItems == clamped)
                    return;

                _maxItems = clamped;
                TrimExcess();
                OnPropertyChanged();

                FloatingClipConfig cfg = WindowPositionStore.Load();
                cfg.MaxCacheItems = _maxItems;
                WindowPositionStore.Save(cfg);
            }
        }

        public void CaptureFromSystemClipboard()
        {
            if (_isInternalCopy)
                return;

            try
            {
                if (!Clipboard.ContainsText())
                    return;

                string text = Clipboard.GetText();
                if (string.IsNullOrWhiteSpace(text))
                    return;

                ClipboardItem? existing = Items.FirstOrDefault(x => x.Content == text);
                if (existing is not null)
                {
                    int currentIndex = Items.IndexOf(existing);
                    if (currentIndex > 0)
                        Items.Move(currentIndex, 0);
                    return;
                }

                string firstLine = text.Trim().Split('\n')[0].Trim();
                string autoTitle = firstLine.Length > 36 ? firstLine[..36] + "..." : firstLine;

                Items.Insert(0, new ClipboardItem
                {
                    Title = autoTitle,
                    Content = text
                });

                TrimExcess();
            }
            catch (ExternalException)
            {
                // Ignora quando outro processo bloqueia momentaneamente o clipboard
            }
        }

        public void CopyItemToClipboard(ClipboardItem item)
        {
            _isInternalCopy = true;
            try
            {
                if (SetSystemClipboardSafe(item.Content))
                {
                    int index = Items.IndexOf(item);
                    if (index > 0)
                        Items.Move(index, 0);
                }
            }
            finally
            {
                _isInternalCopy = false;
            }
        }

        public void RemoveItem(ClipboardItem item)
        {
            Items.Remove(item);
        }

        public void ClearAll()
        {
            Items.Clear();
            GC.Collect(0, GCCollectionMode.Optimized);
        }

        public string SaveAsShortcutFile(ClipboardItem item, string filePath)
        {
            string json = JsonSerializer.Serialize(item, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(filePath, json);
            return filePath;
        }

        public static bool RestoreFromShortcutFile(string filePath)
        {
            if (!File.Exists(filePath))
                return false;

            string json = File.ReadAllText(filePath);
            ClipboardItem? item = JsonSerializer.Deserialize<ClipboardItem>(json);
            if (item is null || string.IsNullOrEmpty(item.Content))
                return false;

            return SetSystemClipboardSafe(item.Content);
        }

        public static bool SetSystemClipboardSafe(string text)
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    Clipboard.SetDataObject(text, true);
                    return true;
                }
                catch (ExternalException)
                {
                    Thread.Sleep(15);
                }
            }
            return false;
        }

        private void TrimExcess()
        {
            while (Items.Count > _maxItems)
            {
                Items.RemoveAt(Items.Count - 1);
            }
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
'@

# 3. Services\ShortcutFileAssociation.cs
Write-IdempotentFile -RelativePath "Services\ShortcutFileAssociation.cs" -Content @'
using Microsoft.Win32;
using System;

namespace MaestriniDev.Services
{
    public static class ShortcutFileAssociation
    {
        public static void RegisterMdClipExtension()
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return;

            const string progId = "MaestriniDev.ClipShortcut";
            string expectedCommand = $"\"{exePath}\" --clip \"%1\"";

            using (RegistryKey extKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\.mdclip"))
            {
                if (!string.Equals(extKey.GetValue("") as string, progId, StringComparison.Ordinal))
                    extKey.SetValue("", progId);
            }

            using (RegistryKey progKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}"))
            {
                const string description = "Atalho de Cópia - Maestrini Dev";
                if (!string.Equals(progKey.GetValue("") as string, description, StringComparison.Ordinal))
                    progKey.SetValue("", description);

                using RegistryKey cmdKey = progKey.CreateSubKey(@"shell\open\command");
                if (!string.Equals(cmdKey.GetValue("") as string, expectedCommand, StringComparison.Ordinal))
                    cmdKey.SetValue("", expectedCommand);
            }
        }
    }
}
'@

# 4. Services\ClipboardWatcher.cs
Write-IdempotentFile -RelativePath "Services\ClipboardWatcher.cs" -Content @'
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MaestriniDev.Services
{
    public sealed class ClipboardWatcher : IDisposable
    {
        private const int WM_CLIPBOARDUPDATE = 0x031D;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        private HwndSource? _hwndSource;
        private readonly Action _onClipboardChanged;
        private bool _isListening;

        public ClipboardWatcher(Window window, Action onClipboardChanged)
        {
            _onClipboardChanged = onClipboardChanged;

            IntPtr handle = new WindowInteropHelper(window).EnsureHandle();
            _hwndSource = HwndSource.FromHwnd(handle);
            _hwndSource?.AddHook(WndProc);

            _isListening = AddClipboardFormatListener(handle);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_CLIPBOARDUPDATE)
            {
                _onClipboardChanged();
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_hwndSource is not null)
            {
                if (_isListening)
                {
                    RemoveClipboardFormatListener(_hwndSource.Handle);
                    _isListening = false;
                }

                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }
        }
    }
}
'@

# 5. Services\GlobalHotkeyService.cs
Write-IdempotentFile -RelativePath "Services\GlobalHotkeyService.cs" -Content @'
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace MaestriniDev.Services
{
    public sealed class GlobalHotkeyService : IDisposable
    {
        private const int WM_HOTKEY = 0x0312;

        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint MOD_WIN = 0x0008;
        private const uint MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private readonly int _hotkeyId;
        private readonly Action _callback;
        private HwndSource? _hwndSource;
        private bool _isRegistered;

        public GlobalHotkeyService(Window hostWindow, Key key, ModifierKeys modifiers, Action callback, int hotkeyId = 9001)
        {
            _hotkeyId = hotkeyId;
            _callback = callback;

            IntPtr handle = new WindowInteropHelper(hostWindow).EnsureHandle();
            _hwndSource = HwndSource.FromHwnd(handle);
            _hwndSource?.AddHook(WndProc);

            uint win32Modifiers = ConvertModifiers(modifiers) | MOD_NOREPEAT;
            uint virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);

            _isRegistered = RegisterHotKey(handle, _hotkeyId, win32Modifiers, virtualKey);
        }

        public bool IsRegistered => _isRegistered;

        private static uint ConvertModifiers(ModifierKeys modifiers)
        {
            uint result = 0;
            if (modifiers.HasFlag(ModifierKeys.Alt)) result |= MOD_ALT;
            if (modifiers.HasFlag(ModifierKeys.Control)) result |= MOD_CONTROL;
            if (modifiers.HasFlag(ModifierKeys.Shift)) result |= MOD_SHIFT;
            if (modifiers.HasFlag(ModifierKeys.Windows)) result |= MOD_WIN;
            return result;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == _hotkeyId)
            {
                _callback();
                handled = true;
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_hwndSource is not null)
            {
                if (_isRegistered)
                {
                    UnregisterHotKey(_hwndSource.Handle, _hotkeyId);
                    _isRegistered = false;
                }

                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }
        }
    }
}
'@

# 6. Services\AutoPasteHelper.cs
Write-IdempotentFile -RelativePath "Services\AutoPasteHelper.cs" -Content @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace MaestriniDev.Services
{
    public enum PasteShortcutMode
    {
        Auto,
        CtrlV,
        CtrlShiftV,
        ShiftInsert
    }

    public static class AutoPasteHelper
    {
        private const uint INPUT_KEYBOARD = 1;
        private const ushort VK_SHIFT = 0x10;
        private const ushort VK_CONTROL = 0x11;
        private const ushort VK_INSERT = 0x2D;
        private const ushort VK_V = 0x56;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

        private static readonly HashSet<string> ModernTerminalProcesses = new(StringComparer.OrdinalIgnoreCase)
        {
            "WindowsTerminal",
            "OpenConsole",
            "mintty",
            "alacritty",
            "wezterm-gui",
            "hyper",
            "conemu64",
            "conemu"
        };

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        public static (string ProcessName, PasteShortcutMode Mode) InspectTargetWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
                return ("Nenhum", PasteShortcutMode.CtrlV);

            try
            {
                GetWindowThreadProcessId(hwnd, out uint processId);
                if (processId == 0)
                    return ("Desconhecido", PasteShortcutMode.CtrlV);

                using Process proc = Process.GetProcessById((int)processId);
                string name = proc.ProcessName;

                if (name.Equals("conhost", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("cmd", StringComparison.OrdinalIgnoreCase))
                {
                    return (name, PasteShortcutMode.ShiftInsert);
                }

                if (ModernTerminalProcesses.Contains(name))
                {
                    return (name, PasteShortcutMode.CtrlShiftV);
                }

                return (name, PasteShortcutMode.CtrlV);
            }
            catch
            {
                return ("Sistema", PasteShortcutMode.CtrlV);
            }
        }

        public static async Task PasteIntoWindowAsync(IntPtr targetHwnd, PasteShortcutMode mode = PasteShortcutMode.Auto)
        {
            if (targetHwnd == IntPtr.Zero)
                return;

            PasteShortcutMode resolvedMode = mode == PasteShortcutMode.Auto
                ? InspectTargetWindow(targetHwnd).Mode
                : mode;

            SetForegroundWindow(targetHwnd);
            await Task.Delay(50);

            INPUT[] inputs = resolvedMode switch
            {
                PasteShortcutMode.CtrlShiftV => BuildCtrlShiftV(),
                PasteShortcutMode.ShiftInsert => BuildShiftInsert(),
                _ => BuildCtrlV()
            };

            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        }

        private static INPUT[] BuildCtrlV() => new[]
        {
            KeyDown(VK_CONTROL),
            KeyDown(VK_V),
            KeyUp(VK_V),
            KeyUp(VK_CONTROL)
        };

        private static INPUT[] BuildCtrlShiftV() => new[]
        {
            KeyDown(VK_CONTROL),
            KeyDown(VK_SHIFT),
            KeyDown(VK_V),
            KeyUp(VK_V),
            KeyUp(VK_SHIFT),
            KeyUp(VK_CONTROL)
        };

        private static INPUT[] BuildShiftInsert() => new[]
        {
            KeyDown(VK_SHIFT),
            KeyDown(VK_INSERT, extended: true),
            KeyUp(VK_INSERT, extended: true),
            KeyUp(VK_SHIFT)
        };

        private static INPUT KeyDown(ushort vk, bool extended = false) => new()
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    dwFlags = extended ? KEYEVENTF_EXTENDEDKEY : 0
                }
            }
        };

        private static INPUT KeyUp(ushort vk, bool extended = false) => new()
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    dwFlags = KEYEVENTF_KEYUP | (extended ? KEYEVENTF_EXTENDEDKEY : 0)
                }
            }
        };
    }
}
'@

# 7. Windows\FloatingButtonWindow.xaml
Write-IdempotentFile -RelativePath "Windows\FloatingButtonWindow.xaml" -Content @'
<Window x:Class="MaestriniDev.Windows.FloatingButtonWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Maestrini Dev — Botão Flutuante"
        SizeToContent="WidthAndHeight"
        WindowStyle="None"
        ResizeMode="NoResize"
        AllowsTransparency="True"
        Background="Transparent"
        Topmost="True"
        ShowActivated="False"
        ShowInTaskbar="False">

    <Grid Margin="10">
        <!-- Botão Principal -->
        <Button x:Name="ActionButton"
                Content="Clips"
                Padding="18,12"
                MinWidth="74"
                MinHeight="44"
                Foreground="#E8F0FA"
                FontWeight="SemiBold"
                FontSize="14"
                ToolTip="Abrir histórico de cópias (Ctrl+Shift+V)"
                Cursor="Hand"
                PreviewMouseLeftButtonDown="ActionButton_PreviewMouseLeftButtonDown"
                PreviewMouseMove="ActionButton_PreviewMouseMove"
                PreviewMouseLeftButtonUp="ActionButton_PreviewMouseLeftButtonUp"
                Click="Action_Click">
            <Button.Template>
                <ControlTemplate TargetType="Button">
                    <Border x:Name="MainBorder"
                            Padding="{TemplateBinding Padding}"
                            Background="#0B1220"
                            BorderBrush="#233554"
                            BorderThickness="1.5"
                            CornerRadius="14">
                        <Border.Effect>
                            <DropShadowEffect BlurRadius="10"
                                              ShadowDepth="2"
                                              Opacity="0.45"
                                              Color="#000000"/>
                        </Border.Effect>
                        <ContentPresenter HorizontalAlignment="Center"
                                          VerticalAlignment="Center"/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property="IsMouseOver" Value="True">
                            <Setter TargetName="MainBorder" Property="Background" Value="#152238"/>
                            <Setter TargetName="MainBorder" Property="BorderBrush" Value="#69CDF5"/>
                        </Trigger>
                        <Trigger Property="IsPressed" Value="True">
                            <Setter TargetName="MainBorder" Property="Background" Value="#080D17"/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Button.Template>
        </Button>

        <!-- Botão Fechar -->
        <Button Width="20"
                Height="20"
                HorizontalAlignment="Right"
                VerticalAlignment="Top"
                Margin="0,-7,-7,0"
                Panel.ZIndex="10"
                ToolTip="Fechar botão flutuante"
                Cursor="Hand"
                Click="Close_Click">
            <Button.Template>
                <ControlTemplate TargetType="Button">
                    <Border x:Name="CloseBorder"
                            Background="#C62828"
                            BorderBrush="#0B1220"
                            BorderThickness="1.5"
                            CornerRadius="10">
                        <Path Data="M 0,0 L 7,7 M 7,0 L 0,7"
                              Stroke="White"
                              StrokeThickness="1.8"
                              StrokeStartLineCap="Round"
                              StrokeEndLineCap="Round"
                              HorizontalAlignment="Center"
                              VerticalAlignment="Center"/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property="IsMouseOver" Value="True">
                            <Setter TargetName="CloseBorder" Property="Background" Value="#E53935"/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Button.Template>
        </Button>
    </Grid>
</Window>
'@

# 8. Windows\FloatingButtonWindow.xaml.cs
Write-IdempotentFile -RelativePath "Windows\FloatingButtonWindow.xaml.cs" -Content @'
using System;
using System.Windows;
using System.Windows.Input;
using MaestriniDev.Services;

namespace MaestriniDev.Windows
{
    public partial class FloatingButtonWindow : Window
    {
        private readonly ClipboardHistoryService _historyService = new();
        private ClipboardWatcher? _clipboardWatcher;
        private GlobalHotkeyService? _hotkeyService;
        private ClipboardHistoryWindow? _historyWindow;

        private Point _mouseDownPosition;
        private bool _isMouseDown;
        private bool _wasDragged;
        private bool _isDragging;

        public FloatingButtonWindow()
        {
            InitializeComponent();
            this.WindowStartupLocation = WindowStartupLocation.Manual;

            this.SourceInitialized += OnSourceInitialized;
            this.ContentRendered += OnContentRendered;
            this.SizeChanged += (_, _) =>
            {
                if (!_isDragging)
                    ClampToWorkArea();
            };
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            _clipboardWatcher = new ClipboardWatcher(this, _historyService.CaptureFromSystemClipboard);

            _hotkeyService = new GlobalHotkeyService(
                hostWindow: this,
                key: Key.V,
                modifiers: ModifierKeys.Control | ModifierKeys.Shift,
                callback: ToggleHistoryPopup);

            FloatingClipConfig cfg = WindowPositionStore.Load();
            if (!double.IsNaN(cfg.Left) && !double.IsNaN(cfg.Top))
            {
                this.Left = cfg.Left;
                this.Top = cfg.Top;
                ClampToWorkArea();
            }
        }

        private void OnContentRendered(object? sender, EventArgs e)
        {
            FloatingClipConfig cfg = WindowPositionStore.Load();
            if (double.IsNaN(cfg.Left) || double.IsNaN(cfg.Top))
            {
                Rect workArea = SystemParameters.WorkArea;
                this.Left = workArea.Right - this.ActualWidth - 16;
                this.Top = workArea.Bottom - this.ActualHeight - 16;
                SaveCurrentPosition();
            }
            else
            {
                ClampToWorkArea();
            }
        }

        private void ToggleHistoryPopup()
        {
            if (_historyWindow is { IsVisible: true })
            {
                _historyWindow.Hide();
                return;
            }

            _historyWindow ??= new ClipboardHistoryWindow(_historyService);
            _historyWindow.ShowNearCursor();
        }

        private void ActionButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _isMouseDown = true;
            _wasDragged = false;
            _mouseDownPosition = e.GetPosition(this);
        }

        private void ActionButton_PreviewMouseMove(object sender, MouseButtonEventArgs e)
        {
            if (!_isMouseDown || e.LeftButton != MouseButtonState.Pressed)
                return;

            Point currentPosition = e.GetPosition(this);
            double deltaX = Math.Abs(currentPosition.X - _mouseDownPosition.X);
            double deltaY = Math.Abs(currentPosition.Y - _mouseDownPosition.Y);

            if (deltaX >= SystemParameters.MinimumHorizontalDragDistance ||
                deltaY >= SystemParameters.MinimumVerticalDragDistance)
            {
                _wasDragged = true;
                _isMouseDown = false;
                _isDragging = true;

                try
                {
                    this.DragMove();
                }
                catch (InvalidOperationException)
                {
                }
                finally
                {
                    _isDragging = false;
                    ClampToWorkArea();
                    SaveCurrentPosition();
                }
            }
        }

        private void ActionButton_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            _isMouseDown = false;

            if (_wasDragged)
            {
                _wasDragged = false;
                e.Handled = true;
            }
        }

        private void ClampToWorkArea()
        {
            Rect workArea = SystemParameters.WorkArea;
            double width = this.ActualWidth > 0 ? this.ActualWidth : 94;
            double height = this.ActualHeight > 0 ? this.ActualHeight : 64;

            double maxLeft = Math.Max(workArea.Left, workArea.Right - width);
            double maxTop = Math.Max(workArea.Top, workArea.Bottom - height);

            this.Left = Math.Clamp(this.Left, workArea.Left, maxLeft);
            this.Top = Math.Clamp(this.Top, workArea.Top, maxTop);
        }

        private void SaveCurrentPosition()
        {
            FloatingClipConfig cfg = WindowPositionStore.Load();
            cfg.Left = this.Left;
            cfg.Top = this.Top;
            WindowPositionStore.Save(cfg);
        }

        private void Action_Click(object sender, RoutedEventArgs e)
        {
            ToggleHistoryPopup();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            SaveCurrentPosition();
            _hotkeyService?.Dispose();
            _clipboardWatcher?.Dispose();
            _historyWindow?.Close();
            base.OnClosed(e);
        }
    }
}
'@

# 9. Windows\ClipboardHistoryWindow.xaml
Write-IdempotentFile -RelativePath "Windows\ClipboardHistoryWindow.xaml" -Content @'
<Window x:Class="MaestriniDev.Windows.ClipboardHistoryWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Maestrini Dev — Histórico de Cópias"
        Width="420"
        Height="500"
        WindowStyle="None"
        ResizeMode="NoResize"
        AllowsTransparency="True"
        Background="Transparent"
        Topmost="True"
        ShowInTaskbar="False">

    <Border Margin="8"
            Background="#0B1220"
            BorderBrush="#233554"
            BorderThickness="1.5"
            CornerRadius="14">
        <Border.Effect>
            <DropShadowEffect BlurRadius="16" ShadowDepth="4" Opacity="0.55" Color="#000000"/>
        </Border.Effect>

        <Grid Margin="14">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
                <RowDefinition Height="Auto"/>
            </Grid.RowDefinitions>

            <!-- Cabeçalho + Limite de Cache na RAM -->
            <Grid Grid.Row="0" Margin="0,0,0,10">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="Auto"/>
                </Grid.ColumnDefinitions>

                <StackPanel Grid.Column="0" VerticalAlignment="Center">
                    <TextBlock Text="Histórico de Cópias"
                               Foreground="#E8F0FA"
                               FontSize="16"
                               FontWeight="Bold"/>
                    <TextBlock x:Name="TargetStatusText"
                               Text="Alvo: Auto (Ctrl+V)"
                               Foreground="#69CDF5"
                               FontSize="11"/>
                </StackPanel>

                <StackPanel Grid.Column="1" Orientation="Horizontal" VerticalAlignment="Center">
                    <TextBlock Text="Cache RAM:"
                               Foreground="#94A3B8"
                               FontSize="11"
                               VerticalAlignment="Center"
                               Margin="0,0,6,0"/>
                    <TextBox x:Name="MaxItemsTextBox"
                             Width="38"
                             Height="24"
                             Text="{Binding MaxItems, UpdateSourceTrigger=PropertyChanged}"
                             Background="#152238"
                             Foreground="#E8F0FA"
                             BorderBrush="#2C4268"
                             BorderThickness="1"
                             TextAlignment="Center"
                             VerticalContentAlignment="Center"
                             FontSize="12"
                             ToolTip="Quantidade máxima de itens mantidos na memória RAM (1 a 200)"/>
                    <Button Content="Limpar"
                            Margin="8,0,0,0"
                            Padding="8,4"
                            Background="#2A151B"
                            Foreground="#FCA5A5"
                            BorderBrush="#7F1D1D"
                            BorderThickness="1"
                            FontSize="11"
                            Cursor="Hand"
                            ToolTip="Apagar todos os registros da memória RAM"
                            Click="ClearAll_Click"/>
                </StackPanel>
            </Grid>

            <!-- Campo de Busca -->
            <TextBox x:Name="SearchBox"
                     Grid.Row="1"
                     Height="30"
                     Margin="0,0,0,10"
                     Padding="8,4"
                     Background="#152238"
                     Foreground="#E8F0FA"
                     CaretBrush="#69CDF5"
                     BorderBrush="#2C4268"
                     BorderThickness="1"
                     VerticalContentAlignment="Center"
                     FontSize="13"
                     TextChanged="SearchBox_TextChanged"/>

            <!-- Lista de Itens na RAM -->
            <ListBox x:Name="HistoryListBox"
                     Grid.Row="2"
                     Background="Transparent"
                     BorderThickness="0"
                     ScrollViewer.HorizontalScrollBarVisibility="Disabled"
                     MouseDoubleClick="HistoryListBox_MouseDoubleClick"
                     PreviewKeyDown="HistoryListBox_PreviewKeyDown">
                <ListBox.ItemContainerStyle>
                    <Style TargetType="ListBoxItem">
                        <Setter Property="HorizontalContentAlignment" Value="Stretch"/>
                        <Setter Property="Padding" Value="0"/>
                        <Setter Property="Margin" Value="0,0,0,6"/>
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="ListBoxItem">
                                    <Border x:Name="ItemBorder"
                                            Background="#152238"
                                            BorderBrush="#1E304F"
                                            BorderThickness="1"
                                            CornerRadius="8"
                                            Padding="10,8">
                                        <ContentPresenter/>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property="IsMouseOver" Value="True">
                                            <Setter TargetName="ItemBorder" Property="BorderBrush" Value="#69CDF5"/>
                                            <Setter TargetName="ItemBorder" Property="Background" Value="#1B2B47"/>
                                        </Trigger>
                                        <Trigger Property="IsSelected" Value="True">
                                            <Setter TargetName="ItemBorder" Property="BorderBrush" Value="#69CDF5"/>
                                            <Setter TargetName="ItemBorder" Property="Background" Value="#1E3252"/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Style>
                </ListBox.ItemContainerStyle>

                <ListBox.ItemTemplate>
                    <DataTemplate>
                        <Grid>
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width="*"/>
                                <ColumnDefinition Width="Auto"/>
                            </Grid.ColumnDefinitions>

                            <StackPanel Grid.Column="0" Margin="0,0,8,0">
                                <StackPanel Orientation="Horizontal">
                                    <TextBlock Text="{Binding Title}"
                                               Foreground="#E8F0FA"
                                               FontWeight="SemiBold"
                                               FontSize="13"
                                               TextTrimming="CharacterEllipsis"
                                               MaxWidth="220"/>
                                    <TextBlock Text="{Binding TimeFormatted}"
                                               Foreground="#64748B"
                                               FontSize="11"
                                               Margin="8,1,0,0"/>
                                </StackPanel>
                                <TextBlock Text="{Binding Preview}"
                                           Foreground="#94A3B8"
                                           FontSize="12"
                                           Margin="0,3,0,0"
                                           TextTrimming="CharacterEllipsis"/>
                            </StackPanel>

                            <!-- Ações: Colar, Salvar como Atalho (.mdclip), Apagar -->
                            <StackPanel Grid.Column="1" Orientation="Horizontal" VerticalAlignment="Center">
                                <Button Content="Colar"
                                        Padding="7,4"
                                        Margin="0,0,4,0"
                                        Background="#0F2942"
                                        Foreground="#69CDF5"
                                        BorderBrush="#1D4ED8"
                                        BorderThickness="1"
                                        FontSize="11"
                                        Cursor="Hand"
                                        ToolTip="Colar na janela anterior"
                                        Click="PasteItem_Click"/>
                                <Button Content="Atalho"
                                        Padding="7,4"
                                        Margin="0,0,4,0"
                                        Background="#132A23"
                                        Foreground="#6EE7B7"
                                        BorderBrush="#047857"
                                        BorderThickness="1"
                                        FontSize="11"
                                        Cursor="Hand"
                                        ToolTip="Salvar como arquivo-atalho (.mdclip)"
                                        Click="SaveAsShortcut_Click"/>
                                <Button Content="✕"
                                        Padding="6,4"
                                        Background="#2A151B"
                                        Foreground="#FCA5A5"
                                        BorderBrush="#7F1D1D"
                                        BorderThickness="1"
                                        FontSize="11"
                                        Cursor="Hand"
                                        ToolTip="Remover este item da memória"
                                        Click="RemoveItem_Click"/>
                            </StackPanel>
                        </Grid>
                    </DataTemplate>
                </ListBox.ItemTemplate>
            </ListBox>

            <!-- Rodapé de Dicas -->
            <TextBlock Grid.Row="3"
                       Margin="0,8,0,0"
                       Foreground="#64748B"
                       FontSize="11"
                       Text="Enter ou Duplo Clique: Colar  •  Teclas 1–9: Colar rápido  •  Esc: Fechar"/>
        </Grid>
    </Border>
</Window>
'@

# 10. Windows\ClipboardHistoryWindow.xaml.cs
Write-IdempotentFile -RelativePath "Windows\ClipboardHistoryWindow.xaml.cs" -Content @'
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using MaestriniDev.Services;

namespace MaestriniDev.Windows
{
    public partial class ClipboardHistoryWindow : Window
    {
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        private readonly ClipboardHistoryService _historyService;
        private readonly ICollectionView _itemsView;
        private IntPtr _previousWindowHwnd;
        private bool _isDialogOpen;

        public ClipboardHistoryWindow(ClipboardHistoryService historyService)
        {
            InitializeComponent();
            _historyService = historyService;
            this.DataContext = _historyService;

            _itemsView = CollectionViewSource.GetDefaultView(_historyService.Items);
            _itemsView.Filter = FilterPredicate;
            HistoryListBox.ItemsSource = _itemsView;

            this.Deactivated += OnWindowDeactivated;
            this.PreviewKeyDown += OnWindowPreviewKeyDown;
        }

        public void ShowNearCursor()
        {
            _previousWindowHwnd = AutoPasteHelper.GetForegroundWindow();

            (string procName, PasteShortcutMode mode) = AutoPasteHelper.InspectTargetWindow(_previousWindowHwnd);
            string shortcutLabel = mode switch
            {
                PasteShortcutMode.CtrlShiftV => "Ctrl+Shift+V",
                PasteShortcutMode.ShiftInsert => "Shift+Insert",
                _ => "Ctrl+V"
            };
            TargetStatusText.Text = $"Alvo: {procName} ({shortcutLabel})";

            SearchBox.Text = string.Empty;
            _itemsView.Refresh();
            if (HistoryListBox.Items.Count > 0)
                HistoryListBox.SelectedIndex = 0;

            double popupWidth = this.ActualWidth > 0 ? this.ActualWidth : this.Width;
            double popupHeight = this.ActualHeight > 0 ? this.ActualHeight : this.Height;

            if (GetCursorPos(out POINT cursorPx))
            {
                PresentationSource? source = PresentationSource.FromVisual(this)
                    ?? (Application.Current.MainWindow is not null ? PresentationSource.FromVisual(Application.Current.MainWindow) : null);

                Matrix transformFromDevice = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
                Point cursorDip = transformFromDevice.Transform(new Point(cursorPx.X, cursorPx.Y));

                double targetLeft = cursorDip.X + 12;
                double targetTop = cursorDip.Y + 12;

                Rect workArea = SystemParameters.WorkArea;

                if (targetLeft + popupWidth > workArea.Right)
                    targetLeft = cursorDip.X - popupWidth - 12;

                if (targetTop + popupHeight > workArea.Bottom)
                    targetTop = cursorDip.Y - popupHeight - 12;

                double maxLeft = Math.Max(workArea.Left, workArea.Right - popupWidth);
                double maxTop = Math.Max(workArea.Top, workArea.Bottom - popupHeight);

                this.Left = Math.Clamp(targetLeft, workArea.Left, maxLeft);
                this.Top = Math.Clamp(targetTop, workArea.Top, maxTop);
            }

            this.Show();
            this.Activate();
            SearchBox.Focus();
        }

        private bool FilterPredicate(object obj)
        {
            if (obj is not ClipboardItem item)
                return false;

            string query = SearchBox.Text;
            if (string.IsNullOrWhiteSpace(query))
                return true;

            return item.Content.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   item.Title.Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            _itemsView.Refresh();
            if (HistoryListBox.Items.Count > 0)
                HistoryListBox.SelectedIndex = 0;
        }

        private void OnWindowDeactivated(object? sender, EventArgs e)
        {
            if (_isDialogOpen || !this.IsVisible)
                return;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_isDialogOpen && this.IsVisible)
                    this.Hide();
            }));
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                this.Hide();
                e.Handled = true;
                return;
            }

            if (string.IsNullOrEmpty(SearchBox.Text) &&
                e.Key >= Key.D1 && e.Key <= Key.D9)
            {
                int index = e.Key - Key.D1;
                if (index < HistoryListBox.Items.Count &&
                    HistoryListBox.Items[index] is ClipboardItem quickItem)
                {
                    e.Handled = true;
                    SelectAndPasteItem(quickItem);
                }
                return;
            }

            if (e.Key == Key.Down && SearchBox.IsFocused && HistoryListBox.Items.Count > 0)
            {
                HistoryListBox.Focus();
                if (HistoryListBox.SelectedIndex < HistoryListBox.Items.Count - 1)
                    HistoryListBox.SelectedIndex++;
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && HistoryListBox.SelectedItem is ClipboardItem selected)
            {
                e.Handled = true;
                SelectAndPasteItem(selected);
            }
        }

        private void HistoryListBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && HistoryListBox.SelectedItem is ClipboardItem selected)
            {
                e.Handled = true;
                SelectAndPasteItem(selected);
            }
        }

        private void HistoryListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (HistoryListBox.SelectedItem is ClipboardItem selected)
                SelectAndPasteItem(selected);
        }

        private void PasteItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: ClipboardItem item })
                SelectAndPasteItem(item);
        }

        private void RemoveItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: ClipboardItem item })
                _historyService.RemoveItem(item);
        }

        private void ClearAll_Click(object sender, RoutedEventArgs e)
        {
            _historyService.ClearAll();
        }

        private void SaveAsShortcut_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: ClipboardItem item })
                return;

            string safeName = string.Join("_", item.Title.Split(Path.GetInvalidFileNameChars())).Trim();
            if (string.IsNullOrWhiteSpace(safeName))
                safeName = "AtalhoCopia";

            var dialog = new SaveFileDialog
            {
                Title = "Salvar registro como atalho (.mdclip)",
                Filter = "Atalho de Cópia Maestrini Dev (*.mdclip)|*.mdclip",
                DefaultExt = ".mdclip",
                FileName = safeName
            };

            _isDialogOpen = true;
            try
            {
                if (dialog.ShowDialog(this) == true)
                {
                    _historyService.SaveAsShortcutFile(item, dialog.FileName);
                }
            }
            finally
            {
                _isDialogOpen = false;
                this.Activate();
            }
        }

        private async void SelectAndPasteItem(ClipboardItem item)
        {
            _historyService.CopyItemToClipboard(item);
            this.Hide();

            PasteShortcutMode mode = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
                ? PasteShortcutMode.CtrlShiftV
                : PasteShortcutMode.Auto;

            await AutoPasteHelper.PasteIntoWindowAsync(_previousWindowHwnd, mode);
        }
    }
}
'@

Write-Host "`nConcluído! Lembre-se de adicionar o tratamento '--clip' e 'ShortcutFileAssociation.RegisterMdClipExtension()' no OnStartup do seu App.xaml.cs." -ForegroundColor Cyan