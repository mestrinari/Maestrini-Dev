using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;

namespace MaestriniDev.Services;

/// <summary>
/// Provedor de elementos 3D e controles necessários para manipulação do cubo 3D.
/// </summary>
public interface ICubeHost
{
    Window Window { get; }
    FrameworkElement InteractionSurface { get; }
    Viewport3D Viewport { get; }
    ModelVisual3D CubeRoot { get; }
    AxisAngleRotation3D RotationX3D { get; }
    AxisAngleRotation3D RotationY3D { get; }
    AxisAngleRotation3D RotationZ3D { get; }
    ScaleTransform3D PanelScale3D { get; }
    TranslateTransform3D PanelTranslate3D { get; }
    TextBlock? StatusText { get; }
    TextBlock? TransformText { get; }
}

/// <summary>
/// Informações descritivas de cada modo de movimento do cubo/janela.
/// </summary>
public record CubeModeInfo(string Key, string Label, string Icon, string Hint);

/// <summary>
/// Controlador reutilizável e global para manuseio de cubos 3D (rotação, translação, zoom, etc.)
/// e menu de contexto de clique com o botão direito.
/// </summary>
public class CubeController
{
    private readonly ICubeHost _host;
    private readonly Action<string>? _onModeChanged;
    private readonly Action<string>? _onStatusUpdated;

    private string _mode = "rotate";
    private Point? _lastPoint;
    private bool _dragging;
    private bool _pressStartedOnButton;
    private bool _borderVisible = true;
    private bool _interactionLocked;
    private double _rotationSensitivity = 0.75;
    private double _opacity = 1.0;
    private double _initialScale = 1.0;
    private string _statusMessage = "Pronto";

    private ContextMenu? _contextMenu;
    private readonly Dictionary<string, MenuItem> _modeMenuItems = new();

    private static readonly (double X, double Y)[] Faces =
        [(0, 0), (0, 90), (0, 180), (0, 270), (90, 0), (-90, 0)];

    public static readonly CubeModeInfo[] AvailableModes =
    [
        new("move", "Mover Janela", "✥", "Arraste para mover a janela na tela"),
        new("rotate", "Girar Cubo (Livre)", "⟳", "Arraste para rotacionar X/Y livremente"),
        new("rotate-x", "Rotacionar Eixo X", "⬍", "Arraste verticalmente para girar apenas o eixo X"),
        new("rotate-y", "Rotacionar Eixo Y", "⬄", "Arraste horizontalmente para girar apenas o eixo Y"),
        new("z", "Rotacionar Eixo Z (Roll)", "↻", "Arraste horizontalmente para girar em torno de Z"),
        new("depth", "Profundidade (Distância Z)", "↕", "Arraste verticalmente para aproximar/afastar"),
        new("scale", "Zoom / Escala do Cubo", "🔍", "Arraste verticalmente para aumentar/diminuir o tamanho"),
        new("pan", "Deslocar Cubo (Pan X/Y)", "✋", "Arraste para posicionar o cubo na tela")
    ];

    public string CurrentMode => _mode;
    public bool InteractionLocked => _interactionLocked;
    public bool BorderVisible => _borderVisible;
    public double CurrentOpacity => _opacity;

    public CubeController(
        ICubeHost host,
        string initialMode = "move",
        Action<string>? onModeChanged = null,
        Action<string>? onStatusUpdated = null)
    {
        _host = host;
        _mode = initialMode;
        _onModeChanged = onModeChanged;
        _onStatusUpdated = onStatusUpdated;

        if (_host.PanelScale3D != null)
            _initialScale = _host.PanelScale3D.ScaleX;

        AttachEvents();
        BuildContextMenu();
        SetMode(_mode);
        UpdateStatus();
    }

    private void AttachEvents()
    {
        var surface = _host.InteractionSurface;
        surface.PreviewMouseLeftButtonDown += OnSurface_PreviewMouseLeftButtonDown;
        surface.PreviewMouseMove += OnSurface_PreviewMouseMove;
        surface.PreviewMouseLeftButtonUp += OnSurface_PreviewMouseLeftButtonUp;
        surface.LostMouseCapture += OnSurface_LostMouseCapture;
        surface.PreviewMouseWheel += OnSurface_PreviewMouseWheel;

        _host.Window.PreviewKeyDown += OnWindow_PreviewKeyDown;
        _host.Window.PreviewMouseRightButtonDown += OnWindow_PreviewMouseRightButtonDown;
    }

    public void DetachEvents()
    {
        var surface = _host.InteractionSurface;
        surface.PreviewMouseLeftButtonDown -= OnSurface_PreviewMouseLeftButtonDown;
        surface.PreviewMouseMove -= OnSurface_PreviewMouseMove;
        surface.PreviewMouseLeftButtonUp -= OnSurface_PreviewMouseLeftButtonUp;
        surface.LostMouseCapture -= OnSurface_LostMouseCapture;
        surface.PreviewMouseWheel -= OnSurface_PreviewMouseWheel;

        _host.Window.PreviewKeyDown -= OnWindow_PreviewKeyDown;
        _host.Window.PreviewMouseRightButtonDown -= OnWindow_PreviewMouseRightButtonDown;
    }

    public void BuildContextMenu(Action<ContextMenu>? customizeMenu = null)
    {
        _contextMenu = new ContextMenu();
        _modeMenuItems.Clear();

        var modesMenu = new MenuItem { Header = "Tipo de movimento" };
        foreach (var mode in AvailableModes)
        {
            var targetMode = mode.Key;
            var menuItem = new MenuItem
            {
                Header = $"{mode.Icon} {mode.Label}",
                IsCheckable = true,
                IsChecked = (_mode == targetMode)
            };
            menuItem.Click += (_, _) => SetMode(targetMode);
            _modeMenuItems[targetMode] = menuItem;
            modesMenu.Items.Add(menuItem);
        }
        _contextMenu.Items.Add(modesMenu);
        _contextMenu.Items.Add(new Separator());

        _contextMenu.Items.Add(CreateMenuItem("Próxima face", () => AdvanceFace(1), "PageDown"));
        _contextMenu.Items.Add(CreateMenuItem("Face anterior", () => AdvanceFace(-1), "PageUp"));
        _contextMenu.Items.Add(CreateMenuItem("Centralizar cubo", CenterCube, "Ctrl+0"));
        _contextMenu.Items.Add(CreateMenuItem("Redefinir tudo", ResetAll, "Ctrl+R"));
        _contextMenu.Items.Add(new Separator());

        var transparencyMenu = new MenuItem { Header = "Opacidade / Transparência" };
        foreach (var percentage in new[] { 100, 95, 90, 85, 80, 75, 70, 60, 50, 40, 30 })
        {
            var selected = percentage;
            transparencyMenu.Items.Add(CreateMenuItem($"{selected}%", () => SetOpacity(selected / 100.0)));
        }
        _contextMenu.Items.Add(transparencyMenu);

        var scaleMenu = new MenuItem { Header = "Tamanho do cubo" };
        foreach (var percentage in new[] { 50, 75, 100, 125, 150, 200 })
        {
            var selected = percentage;
            scaleMenu.Items.Add(CreateMenuItem($"{selected}%", () => SetScale(_initialScale * selected / 100.0)));
        }
        _contextMenu.Items.Add(scaleMenu);

        var sensitivityMenu = new MenuItem { Header = "Sensibilidade de rotação" };
        foreach (var option in new[] { ("Baixa", 0.3), ("Normal", 0.75), ("Alta", 1.5), ("Muito alta", 2.5) })
        {
            var selected = option;
            sensitivityMenu.Items.Add(CreateMenuItem(selected.Item1, () =>
            {
                _rotationSensitivity = selected.Item2;
                _statusMessage = $"Sensibilidade: {selected.Item1}";
                UpdateStatus();
            }));
        }
        _contextMenu.Items.Add(sensitivityMenu);
        _contextMenu.Items.Add(new Separator());

        _contextMenu.Items.Add(CreateMenuItem("Alternar fixação no topo", ToggleTopmost, "Ctrl+T"));
        _contextMenu.Items.Add(CreateMenuItem("Mostrar/ocultar bordas", ToggleBorders, "Ctrl+B"));
        _contextMenu.Items.Add(CreateMenuItem("Bloquear/desbloquear interação", ToggleInteractionLock, "Ctrl+L"));
        _contextMenu.Items.Add(CreateMenuItem("Centralizar janela na tela", CenterWindow));

        customizeMenu?.Invoke(_contextMenu);

        _contextMenu.Items.Add(new Separator());
        _contextMenu.Items.Add(CreateMenuItem("Minimizar janela", () => _host.Window.WindowState = WindowState.Minimized));
        _contextMenu.Items.Add(CreateMenuItem("Fechar cubo", () => _host.Window.Close()));

        _host.InteractionSurface.ContextMenu = _contextMenu;
        if (_host.Window.Content is FrameworkElement rootElement)
        {
            rootElement.ContextMenu = _contextMenu;
        }
    }

    private static MenuItem CreateMenuItem(string header, Action action, string? shortcut = null)
    {
        var item = new MenuItem { Header = header, InputGestureText = shortcut ?? string.Empty };
        item.Click += (_, _) => action();
        return item;
    }

    public void SetMode(string mode)
    {
        _mode = mode;
        var info = AvailableModes.FirstOrDefault(m => m.Key == mode);
        _statusMessage = info != null ? $"Modo: {info.Label} ({info.Hint})" : "Pronto";

        foreach (var (key, item) in _modeMenuItems)
        {
            item.IsChecked = (_mode == key);
        }

        UpdateCursor();
        UpdateStatus();
        _onModeChanged?.Invoke(_mode);
    }

    public void CycleNextMode()
    {
        var index = Array.FindIndex(AvailableModes, m => m.Key == _mode);
        var next = (index + 1) % AvailableModes.Length;
        SetMode(AvailableModes[next].Key);
    }

    public void UpdateCursor()
    {
        var cursor = _mode switch
        {
            "move" => Cursors.SizeAll,
            "rotate" => Cursors.Hand,
            "rotate-x" => Cursors.SizeNS,
            "rotate-y" => Cursors.SizeWE,
            "z" => Cursors.ScrollWE,
            "depth" => Cursors.SizeNS,
            "scale" => Cursors.SizeNS,
            "pan" => Cursors.SizeAll,
            _ => Cursors.Arrow
        };

        if (_interactionLocked)
            cursor = Cursors.No;

        if (_host.InteractionSurface != null)
            _host.InteractionSurface.Cursor = cursor;
        if (_host.Viewport != null)
            _host.Viewport.Cursor = cursor;
    }

    public void SetOpacity(double value)
    {
        _opacity = Math.Clamp(value, 0.3, 1.0);
        _host.Window.Opacity = _opacity;
        UpdateStatus();
    }

    public void ChangeOpacity(double delta) => SetOpacity(_opacity + delta);

    public void SetScale(double value)
    {
        var scale = Math.Clamp(value, 0.2, 3.0);
        if (_host.PanelScale3D != null)
        {
            _host.PanelScale3D.ScaleX = scale;
            _host.PanelScale3D.ScaleY = scale;
            _host.PanelScale3D.ScaleZ = scale;
        }
        UpdateStatus();
    }

    public void ChangeScale(double delta)
    {
        if (_host.PanelScale3D != null)
            SetScale(_host.PanelScale3D.ScaleX + delta);
    }

    public void CenterCube()
    {
        if (_host.PanelTranslate3D != null)
        {
            _host.PanelTranslate3D.OffsetX = 0;
            _host.PanelTranslate3D.OffsetY = 0;
            _host.PanelTranslate3D.OffsetZ = 0;
        }
        UpdateStatus();
    }

    public void CenterWindow()
    {
        var workArea = SystemParameters.WorkArea;
        _host.Window.Left = workArea.Left + (workArea.Width - _host.Window.ActualWidth) / 2;
        _host.Window.Top = workArea.Top + (workArea.Height - _host.Window.ActualHeight) / 2;
    }

    public void ResetAll()
    {
        StopRotationAnimation();
        if (_host.RotationX3D != null) _host.RotationX3D.Angle = 0;
        if (_host.RotationY3D != null) _host.RotationY3D.Angle = 0;
        if (_host.RotationZ3D != null) _host.RotationZ3D.Angle = 0;
        CenterCube();
        SetScale(_initialScale);
        SetOpacity(1.0);
        _interactionLocked = false;
        _rotationSensitivity = 0.75;
        _statusMessage = "Configurações restauradas";
        UpdateCursor();
        UpdateStatus();
    }

    public void ToggleTopmost()
    {
        _host.Window.Topmost = !_host.Window.Topmost;
        _statusMessage = _host.Window.Topmost ? "Janela fixada no topo" : "Fixação no topo desativada";
        UpdateStatus();
    }

    public void ToggleBorders()
    {
        _borderVisible = !_borderVisible;
        if (_host.CubeRoot != null)
        {
            foreach (var visual in _host.CubeRoot.Children.OfType<Viewport2DVisual3D>())
            {
                if (visual.Visual is Border face)
                    face.BorderThickness = _borderVisible ? new Thickness(1) : new Thickness(0);
            }
        }
        _statusMessage = _borderVisible ? "Bordas visíveis" : "Bordas ocultas";
        UpdateStatus();
    }

    public void ToggleInteractionLock()
    {
        _interactionLocked = !_interactionLocked;
        StopDrag();
        UpdateCursor();
        UpdateStatus();
    }

    public void StopDrag()
    {
        _dragging = false;
        _lastPoint = null;
        _pressStartedOnButton = false;

        if (Mouse.Captured == _host.InteractionSurface || Mouse.Captured == _host.Viewport)
            Mouse.Capture(null);
    }

    public void StopRotationAnimation()
    {
        if (_host.RotationX3D != null)
        {
            var angle = _host.RotationX3D.Angle;
            _host.RotationX3D.BeginAnimation(AxisAngleRotation3D.AngleProperty, null);
            _host.RotationX3D.Angle = angle;
        }
        if (_host.RotationY3D != null)
        {
            var angle = _host.RotationY3D.Angle;
            _host.RotationY3D.BeginAnimation(AxisAngleRotation3D.AngleProperty, null);
            _host.RotationY3D.Angle = angle;
        }
    }

    public void AdvanceFace(int direction)
    {
        StopRotationAnimation();
        var current = NearestFace();
        AnimateToFace(Faces[(current + direction + Faces.Length) % Faces.Length]);
    }

    public void SnapToNearestFace()
    {
        AnimateToFace(Faces[NearestFace()]);
    }

    public int NearestFace()
    {
        var xAngle = _host.RotationX3D?.Angle ?? 0;
        var yAngle = _host.RotationY3D?.Angle ?? 0;
        var x = xAngle * Math.PI / 180;
        var y = yAngle * Math.PI / 180;
        double[] facing = [
            Math.Cos(x) * Math.Cos(y),
            Math.Sin(y),
            -Math.Cos(x) * Math.Cos(y),
            -Math.Sin(y),
            Math.Sin(x) * Math.Cos(y),
            -Math.Sin(x) * Math.Cos(y)
        ];
        return Array.IndexOf(facing, facing.Max());
    }

    private void AnimateToFace((double X, double Y) target)
    {
        if (_host.RotationX3D == null || _host.RotationY3D == null) return;

        StopRotationAnimation();
        AnimateRotation(_host.RotationX3D, target.X);
        var shortestY = _host.RotationY3D.Angle + ((target.Y - _host.RotationY3D.Angle + 540) % 360 + 360) % 360 - 180;
        AnimateRotation(_host.RotationY3D, shortestY);
    }

    private void AnimateRotation(AxisAngleRotation3D rotation, double target)
    {
        var animation = new DoubleAnimation
        {
            From = rotation.Angle,
            To = target,
            Duration = TimeSpan.FromMilliseconds(220),
            AccelerationRatio = 0.15,
            DecelerationRatio = 0.75,
            FillBehavior = FillBehavior.Stop
        };

        animation.Completed += (_, _) => UpdateStatus();
        rotation.Angle = target;
        rotation.BeginAnimation(AxisAngleRotation3D.AngleProperty, animation);
    }

    public void UpdateStatus()
    {
        var rotX = _host.RotationX3D?.Angle ?? 0;
        var rotY = _host.RotationY3D?.Angle ?? 0;
        var rotZ = _host.RotationZ3D?.Angle ?? 0;
        var scale = _host.PanelScale3D?.ScaleX ?? 1.0;

        if (_host.TransformText != null)
        {
            _host.TransformText.Text = $"X {rotX:F0}°  Y {rotY:F0}°  Z {rotZ:F0}°  Zoom {scale:F2}  Opacidade {_opacity:P0}";
        }

        var message = _interactionLocked ? "Interação bloqueada · Ctrl+L para desbloquear" : _statusMessage;
        if (_host.StatusText != null)
        {
            _host.StatusText.Text = message;
        }

        _onStatusUpdated?.Invoke(message);
    }

    public static bool IsButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ButtonBase or TextBoxBase or PasswordBox or Slider or ComboBox or ListBox or ScrollBar or Thumb)
                return true;

            source = source switch
            {
                Visual visual => VisualTreeHelper.GetParent(visual),
                Visual3D visual3D => VisualTreeHelper.GetParent(visual3D),
                FrameworkContentElement contentElement => contentElement.Parent,
                _ => null
            };
        }
        return false;
    }

    private void OnSurface_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_interactionLocked)
            return;

        _pressStartedOnButton = IsButton(e.OriginalSource as DependencyObject);
        _lastPoint = _pressStartedOnButton ? null : e.GetPosition(_host.Viewport);
        _dragging = false;

        if (_mode == "move" && !_pressStartedOnButton)
        {
            _lastPoint = null;
            try { _host.Window.DragMove(); }
            catch (InvalidOperationException) { }
            e.Handled = true;
        }
    }

    private void OnSurface_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_interactionLocked || _lastPoint is not Point last || e.LeftButton != MouseButtonState.Pressed)
            return;

        if (_mode == "move")
            return;

        var current = e.GetPosition(_host.Viewport);
        var delta = current - last;

        if (!_dragging)
        {
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            StopRotationAnimation();
            _dragging = true;
            Mouse.Capture(_host.InteractionSurface, CaptureMode.Element);
            _lastPoint = current;
            e.Handled = true;
            return;
        }

        _lastPoint = current;

        if (_mode == "rotate")
        {
            if (_host.RotationY3D != null) _host.RotationY3D.Angle += delta.X * _rotationSensitivity;
            if (_host.RotationX3D != null) _host.RotationX3D.Angle = Math.Clamp(_host.RotationX3D.Angle - delta.Y * _rotationSensitivity, -90, 90);
        }
        else if (_mode == "rotate-x")
        {
            if (_host.RotationX3D != null) _host.RotationX3D.Angle = Math.Clamp(_host.RotationX3D.Angle - delta.Y * _rotationSensitivity, -90, 90);
        }
        else if (_mode == "rotate-y")
        {
            if (_host.RotationY3D != null) _host.RotationY3D.Angle += delta.X * _rotationSensitivity;
        }
        else if (_mode == "z")
        {
            if (_host.RotationZ3D != null) _host.RotationZ3D.Angle += delta.X * 0.5;
        }
        else if (_mode == "depth")
        {
            if (_host.PanelTranslate3D != null)
                _host.PanelTranslate3D.OffsetZ = Math.Clamp(_host.PanelTranslate3D.OffsetZ - delta.Y * 0.01, -1.0, 0.8);
        }
        else if (_mode == "scale")
        {
            ChangeScale(-delta.Y * 0.005);
        }
        else if (_mode == "pan")
        {
            if (_host.PanelTranslate3D != null)
            {
                _host.PanelTranslate3D.OffsetX = Math.Clamp(_host.PanelTranslate3D.OffsetX + delta.X * 0.005, -1.5, 1.5);
                _host.PanelTranslate3D.OffsetY = Math.Clamp(_host.PanelTranslate3D.OffsetY - delta.Y * 0.005, -1.5, 1.5);
            }
        }

        UpdateStatus();
        e.Handled = true;
    }

    private void OnSurface_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var wasDragging = _dragging;
        StopDrag();

        if (wasDragging)
        {
            if (_mode == "rotate")
                SnapToNearestFace();
            e.Handled = true;
        }
    }

    private void OnSurface_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_dragging)
            return;

        StopDrag();
        if (_mode == "rotate")
            SnapToNearestFace();
    }

    private void OnSurface_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (IsButton(e.OriginalSource as DependencyObject)) return;
        var source = e.OriginalSource as DependencyObject;
        while (source != null)
        {
            if (source is ScrollViewer { ScrollableHeight: > 0 } && Keyboard.Modifiers == ModifierKeys.None) return;
            source = source switch
            {
                Visual visual => VisualTreeHelper.GetParent(visual),
                Visual3D visual3D => VisualTreeHelper.GetParent(visual3D),
                FrameworkContentElement element => element.Parent,
                _ => null
            };
        }
        if (_interactionLocked)
            return;

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            ChangeScale(e.Delta > 0 ? 0.1 : -0.1);
        else if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            ChangeOpacity(e.Delta > 0 ? 0.05 : -0.05);
        else
            AdvanceFace(e.Delta > 0 ? -1 : 1);

        e.Handled = true;
    }

    private void OnWindow_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.RightButton != MouseButtonState.Pressed)
            return;

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && !_interactionLocked)
        {
            CycleNextMode();
            e.Handled = true;
        }
    }

    private void OnWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBoxBase || e.OriginalSource is PasswordBox)
            return;

        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;

        if (control && e.Key == Key.L)
            ToggleInteractionLock();
        else if (control && e.Key == Key.R)
            ResetAll();
        else if (control && e.Key == Key.D0)
            CenterCube();
        else if (control && e.Key == Key.T)
            ToggleTopmost();
        else if (control && e.Key == Key.B)
            ToggleBorders();
        else if (!_interactionLocked && e.Key == Key.PageDown)
            AdvanceFace(1);
        else if (!_interactionLocked && e.Key == Key.PageUp)
            AdvanceFace(-1);
        else if (!_interactionLocked && (e.Key == Key.Add || e.Key == Key.OemPlus))
            ChangeScale(0.1);
        else if (!_interactionLocked && (e.Key == Key.Subtract || e.Key == Key.OemMinus))
            ChangeScale(-0.1);
        else if (e.Key == Key.Escape && _contextMenu?.IsOpen == true)
            _contextMenu.IsOpen = false;
        else
            return;

        e.Handled = true;
    }
}

