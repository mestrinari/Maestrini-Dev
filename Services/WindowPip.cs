using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace MaestriniDev.Services;

// Reuses each live window and its content: editors, requests and capture sessions stay alive.
public static class WindowPip
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(WindowPip), new PropertyMetadata(false, EnabledChanged));
    public static bool GetEnabled(DependencyObject value) => (bool)value.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject value, bool enabled) => value.SetValue(EnabledProperty, enabled);
    private static readonly Dictionary<Window, Controller> Windows = [];
    private static bool _allEnabled;

    private static void EnabledChanged(DependencyObject value, DependencyPropertyChangedEventArgs e)
    {
        if (value is not Window window || e.NewValue is not true) return;
        window.Loaded += OnLoaded;
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var window = (Window)sender;
        if (Windows.ContainsKey(window) || window.Content is not FrameworkElement content) return;
        window.Loaded -= OnLoaded;
        var controller = new Controller(window, content);
        Windows.Add(window, controller);
        window.Closed += (_, _) => Windows.Remove(window);
        if (_allEnabled) window.Dispatcher.BeginInvoke(() => controller.SetActive(true));
    }

    public static bool IsActive(Window window) => Windows.TryGetValue(window, out var controller) && controller.Active;
    public static void SetActive(Window window, bool active)
    {
        if (Windows.TryGetValue(window, out var controller)) controller.SetActive(active);
    }
    public static void SetAll(bool active)
    {
        _allEnabled = active;
        foreach (var controller in Windows.Values.ToArray()) controller.SetActive(active);
    }

    public const int WM_NCLBUTTONDOWN = 0xA1;
    public const int HT_CAPTION = 0x2;

    [DllImport("user32.dll")]
    public static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private sealed class Controller
    {
        private readonly Window _window;
        private readonly Grid _host = new();
        private readonly Grid _canvas = new();
        private readonly Viewbox _scaled = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both };
        private readonly Button _toggle;
        private Rect _bounds;
        private WindowState _state;
        private bool _topmost;
        private double _minWidth, _minHeight;
        public bool Active { get; private set; }

        public Controller(Window window, FrameworkElement content)
        {
            _window = window;
            var shell = new DockPanel();
            var bar = new DockPanel { LastChildFill = true, Margin = new Thickness(6, 3, 6, 3) };
            var background = new Border { Background = new SolidColorBrush(Color.FromRgb(16, 34, 56)), Child = bar };
            DockPanel.SetDock(background, Dock.Top);
            shell.Children.Add(background);
            shell.Children.Add(_host);
            _toggle = Button("PiP", "Ativar janela compacta sempre à frente · Ctrl+Alt+P");
            _toggle.Click += (_, _) => SetActive(!Active);
            var menuButton = Button("⋯", "Opções de PiP para todas as janelas");
            var menu = new ContextMenu();
            var enableAll = new MenuItem { Header = "Todas em PiP (inclui novas janelas)" };
            var disableAll = new MenuItem { Header = "Restaurar todas as janelas" };
            enableAll.Click += (_, _) => SetAll(true);
            disableAll.Click += (_, _) => SetAll(false);
            menu.Items.Add(enableAll); menu.Items.Add(disableAll);
            menuButton.Click += (_, _) => { menu.PlacementTarget = menuButton; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true; };
            DockPanel.SetDock(menuButton, Dock.Right); bar.Children.Add(menuButton);
            DockPanel.SetDock(_toggle, Dock.Right); bar.Children.Add(_toggle);
            bar.Children.Add(new TextBlock { Text = "Janela flutuante", Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0), FontSize = 11 });
            background.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
                {
                    try { window.DragMove(); }
                    catch (InvalidOperationException) { }
                }
            };
            shell.PreviewMouseRightButtonDown += (_, e) =>
            {
                if (Active && e.RightButton == MouseButtonState.Pressed && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
                {
                    e.Handled = true;
                    var helper = new WindowInteropHelper(window);
                    ReleaseCapture();
                    SendMessage(helper.Handle, WM_NCLBUTTONDOWN, (IntPtr)HT_CAPTION, IntPtr.Zero);
                }
            };
            window.Content = null;
            _canvas.Children.Add(content);
            _host.Children.Add(_canvas);
            window.Content = shell;
            var command = new RoutedCommand();
            window.CommandBindings.Add(new CommandBinding(command, (_, _) => SetActive(!Active)));
            window.InputBindings.Add(new KeyBinding(command, Key.P, ModifierKeys.Control | ModifierKeys.Alt));
        }

        private static Button Button(string text, string tooltip) => new()
        {
            Content = text, ToolTip = tooltip, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(2, 0, 2, 0),
            MinHeight = 26, FontSize = 11, Background = new SolidColorBrush(Color.FromRgb(37, 67, 104)),
            Foreground = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(71, 110, 152)), Cursor = Cursors.Hand
        };

        public void SetActive(bool active)
        {
            if (active == Active || !_window.IsLoaded) return;
            if (active)
            {
                _state = _window.WindowState;
                _bounds = _state == WindowState.Normal
                    ? new Rect(_window.Left, _window.Top, _window.ActualWidth, _window.ActualHeight) : _window.RestoreBounds;
                _topmost = _window.Topmost;
                _minWidth = _window.MinWidth; _minHeight = _window.MinHeight;
                var width = Math.Max(1, _canvas.ActualWidth);
                var height = Math.Max(1, _canvas.ActualHeight);
                _window.WindowState = WindowState.Normal;
                _canvas.Width = width; _canvas.Height = height;
                _host.Children.Remove(_canvas);
                _scaled.Child = _canvas;
                _host.Children.Add(_scaled);
                _window.MinWidth = 260; _window.MinHeight = 180;
                _window.Width = Math.Min(480, _bounds.Width);
                _window.Height = Math.Clamp(_window.Width * height / width + 72, 240, 420);
                _window.Topmost = true;
            }
            else
            {
                _host.Children.Remove(_scaled);
                _scaled.Child = null;
                _canvas.Width = double.NaN; _canvas.Height = double.NaN;
                _host.Children.Add(_canvas);
                _window.MinWidth = _minWidth; _window.MinHeight = _minHeight;
                _window.Left = _bounds.Left; _window.Top = _bounds.Top;
                _window.Width = _bounds.Width; _window.Height = _bounds.Height;
                _window.Topmost = _topmost;
                _window.WindowState = _state;
            }
            Active = active;
            _toggle.Content = active ? "Restaurar" : "PiP";
            _toggle.ToolTip = active ? "Voltar ao tamanho e posição anteriores · Ctrl+Alt+P" : "Ativar janela compacta sempre à frente · Ctrl+Alt+P";
        }
    }
}
