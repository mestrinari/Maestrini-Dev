using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;

namespace Maestrini_Dev;

public partial class MainWindow : Window
{
    private readonly Dictionary<string, Window> _modules = new();
    private string _mode = "rotate";
    private Point? _lastPoint;
    private bool _dragging;
    private bool _pressStartedOnButton;
    private bool _borderVisible = true;
    private bool _interactionLocked;
    private double _rotationSensitivity = 0.75;
    private double _opacity = 1.0;
    private ContextMenu? _toolsMenu;
    private string _message = "Pronto";
    private static readonly (double X, double Y)[] Faces =
        [(0, 0), (0, 90), (0, 180), (0, 270), (90, 0), (-90, 0)];

    public MainWindow()
    {
        InitializeComponent();
        UpdateStatus();
        SetMode(_mode);
        ConfigureExtraTools();
    }

    private void Module_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string module })
            return;

        var windowType = module switch
        {
            "http-client" => "ApiWindow",
            "workflows" => "WorkflowsWindow",
            "collections" => "ConsoleWindow",
            "console" => "ConsoleWindow",
            "page-1" => "Page1Window",
            "page-2" => "Page2Window",
            "floating-canvas" => "FloatingCanvasWindow",
            _ => null
        };

        if (windowType is null)
            return;

        if (_modules.TryGetValue(module, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized)
                existing.WindowState = WindowState.Normal;

            existing.Activate();
            return;
        }

        var type = Assembly.GetExecutingAssembly().GetTypes()
            .FirstOrDefault(candidate =>
                typeof(Window).IsAssignableFrom(candidate) &&
                candidate.Name.Equals(windowType, StringComparison.Ordinal));

        if (type is null)
        {
            StatusText.Text = $"Janela {windowType} ainda não encontrada.";
            return;
        }

        if (Activator.CreateInstance(type) is not Window window)
        {
            StatusText.Text = $"Não foi possível abrir {windowType}.";
            return;
        }

        _modules[module] = window;
        window.Closed += (_, _) => _modules.Remove(module);
        window.Show();
        window.Activate();
    }

    private void SetMode(string mode)
    {
        _mode = mode;
        _message = mode switch
        {
            "move" => "Modo: Mover Janela (Arraste a tela)",
            "rotate" => "Modo: Girar Cubo (Arraste ou roda do mouse)",
            "z" => "Modo: Rotação Z (Arraste horizontal)",
            "depth" => "Modo: Profundidade (Arraste vertical)",
            _ => "Pronto"
        };
        UpdateModeButtons();
        UpdateCursor();
        UpdateStatus();
    }

    private void UpdateCursor()
    {
        var cursor = _mode switch
        {
            "move" => Cursors.SizeAll,
            "rotate" => Cursors.Hand,
            "z" => Cursors.ScrollWE,
            "depth" => Cursors.SizeNS,
            _ => Cursors.Arrow
        };

        if (_interactionLocked)
            cursor = Cursors.No;

        if (CubeInteractionSurface != null)
            CubeInteractionSurface.Cursor = cursor;
        if (Viewport != null)
            Viewport.Cursor = cursor;
    }

    private void UpdateModeButtons()
    {
        var activeBrush = new SolidColorBrush(Color.FromRgb(39, 75, 107));
        var normalBrush = new SolidColorBrush(Color.FromRgb(19, 38, 61));
        var activeBorder = new SolidColorBrush(Color.FromRgb(81, 216, 255));
        var normalBorder = new SolidColorBrush(Color.FromRgb(87, 125, 155));

        if (ModeMoveButton != null)
        {
            ModeMoveButton.Background = _mode == "move" ? activeBrush : normalBrush;
            ModeMoveButton.BorderBrush = _mode == "move" ? activeBorder : normalBorder;
        }
        if (ModeRotateButton != null)
        {
            ModeRotateButton.Background = _mode == "rotate" ? activeBrush : normalBrush;
            ModeRotateButton.BorderBrush = _mode == "rotate" ? activeBorder : normalBorder;
        }
        if (ModeZButton != null)
        {
            ModeZButton.Background = _mode == "z" ? activeBrush : normalBrush;
            ModeZButton.BorderBrush = _mode == "z" ? activeBorder : normalBorder;
        }
        if (ModeDepthButton != null)
        {
            ModeDepthButton.Background = _mode == "depth" ? activeBrush : normalBrush;
            ModeDepthButton.BorderBrush = _mode == "depth" ? activeBorder : normalBorder;
        }
    }

    private void ModeMove_Click(object sender, RoutedEventArgs e) => SetMode("move");
    private void ModeRotate_Click(object sender, RoutedEventArgs e)
    {
        SetMode("rotate");
        AdvanceFace(1);
    }
    private void ModeZ_Click(object sender, RoutedEventArgs e) => SetMode("z");
    private void ModeDepth_Click(object sender, RoutedEventArgs e) => SetMode("depth");

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        StopRotationAnimation();
        RotationX3D.Angle = 0;
        RotationY3D.Angle = 0;
        RotationZ3D.Angle = 0;
        PanelTranslate3D.OffsetX = 0;
        PanelTranslate3D.OffsetY = 0;
        PanelTranslate3D.OffsetZ = 0;
        var cubeSizeScale = (double)FindResource("CubeSizeScale");
        PanelScale3D.ScaleX = cubeSizeScale;
        PanelScale3D.ScaleY = cubeSizeScale;
        PanelScale3D.ScaleZ = cubeSizeScale;
        SetOpacity(1);
        _interactionLocked = false;
        _rotationSensitivity = 0.75;
        _message = "Configurações restauradas";
        UpdateCursor();
        UpdateStatus();
    }

    private void ToggleTopmost_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        PinButton.Content = Topmost ? "●" : "○";
    }

    private void ToggleBorder_Click(object sender, RoutedEventArgs e)
    {
        _borderVisible = !_borderVisible;
        BorderButton.Content = _borderVisible ? "▣" : "□";

        foreach (var visual in CubeRoot.Children.OfType<System.Windows.Media.Media3D.Viewport2DVisual3D>())
        {
            if (visual.Visual is Border face)
                face.BorderThickness = _borderVisible ? new Thickness(1) : new Thickness(0);
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void DragBar_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsButton(e.OriginalSource as DependencyObject))
            return;

        DragMove();
        e.Handled = true;
    }

    private static readonly string[] Modes = ["move", "rotate", "z", "depth"];

    private void CycleNextMode()
    {
        var currentIndex = Array.IndexOf(Modes, _mode);
        var nextIndex = (currentIndex + 1) % Modes.Length;
        SetMode(Modes[nextIndex]);
    }

    private void Root_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.RightButton != MouseButtonState.Pressed)
            return;

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && !_interactionLocked)
        {
            CycleNextMode();
            e.Handled = true;
        }
    }

    private static bool IsButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ButtonBase)
                return true;

            source = source switch
            {
                Visual visual => VisualTreeHelper.GetParent(visual),
                System.Windows.Media.Media3D.Visual3D visual3D => VisualTreeHelper.GetParent(visual3D),
                FrameworkContentElement contentElement => contentElement.Parent,
                _ => null
            };
        }

        return false;
    }

    private void Viewport_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_interactionLocked)
            return;

        _pressStartedOnButton = IsButton(e.OriginalSource as DependencyObject);
        _lastPoint = _pressStartedOnButton ? null : e.GetPosition(Viewport);
        _dragging = false;

        if (_mode == "move" && !_pressStartedOnButton)
        {
            _lastPoint = null;
            DragMove();
            e.Handled = true;
        }
    }

    private void Viewport_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_interactionLocked || _lastPoint is not Point last || e.LeftButton != MouseButtonState.Pressed)
            return;

        if (_mode == "move")
            return;

        var current = e.GetPosition(Viewport);
        var delta = current - last;

        if (!_dragging)
        {
            var movement = current - last;
            if (Math.Abs(movement.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(movement.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            StopRotationAnimation();
            _dragging = true;
            Mouse.Capture(CubeInteractionSurface, CaptureMode.Element);
            _lastPoint = current;
            e.Handled = true;
            return;
        }

        _lastPoint = current;
        if (_mode == "rotate")
        {
            RotationY3D.Angle += delta.X * _rotationSensitivity;
            RotationX3D.Angle = Math.Clamp(RotationX3D.Angle - delta.Y * _rotationSensitivity, -90, 90);
        }
        else if (_mode == "z")
        {
            RotationZ3D.Angle += delta.X * 0.5;
        }
        else if (_mode == "depth")
        {
            PanelTranslate3D.OffsetZ = Math.Clamp(PanelTranslate3D.OffsetZ - delta.Y * 0.01, -1.0, 0.8);
        }

        UpdateStatus();
        e.Handled = true;
    }

    private void Viewport_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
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

    private void Viewport_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_dragging)
            return;

        StopDrag();
        if (_mode == "rotate")
            SnapToNearestFace();
    }

    private void StopDrag()
    {
        _dragging = false;
        _lastPoint = null;
        _pressStartedOnButton = false;

        if (Mouse.Captured == CubeInteractionSurface)
            Mouse.Capture(null);
    }

    private void Viewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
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

    private void StopRotationAnimation()
    {
        foreach (var rotation in new[] { RotationX3D, RotationY3D })
        {
            var angle = rotation.Angle;
            rotation.BeginAnimation(System.Windows.Media.Media3D.AxisAngleRotation3D.AngleProperty, null);
            rotation.Angle = angle;
        }
    }

    private void AdvanceFace(int direction)
    {
        StopRotationAnimation();
        var current = NearestFace();
        AnimateToFace(Faces[(current + direction + Faces.Length) % Faces.Length]);
    }

    private void SnapToNearestFace()
    {
        AnimateToFace(Faces[NearestFace()]);
    }

    private int NearestFace()
    {
        var x = RotationX3D.Angle * Math.PI / 180;
        var y = RotationY3D.Angle * Math.PI / 180;
        double[] facing = [Math.Cos(x) * Math.Cos(y), Math.Sin(y),
            -Math.Cos(x) * Math.Cos(y), -Math.Sin(y), Math.Sin(x) * Math.Cos(y), -Math.Sin(x) * Math.Cos(y)];
        return Array.IndexOf(facing, facing.Max());
    }

    private void AnimateToFace((double X, double Y) target)
    {
        StopRotationAnimation();
        AnimateRotation(RotationX3D, target.X);
        var shortestY = RotationY3D.Angle + ((target.Y - RotationY3D.Angle + 540) % 360 + 360) % 360 - 180;
        AnimateRotation(RotationY3D, shortestY);
    }

    private void AnimateRotation(System.Windows.Media.Media3D.AxisAngleRotation3D rotation, double target)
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
        rotation.BeginAnimation(System.Windows.Media.Media3D.AxisAngleRotation3D.AngleProperty, animation);
    }

    private void UpdateStatus()
    {
        TransformText.Text = $"X {RotationX3D.Angle:F0}°  Y {RotationY3D.Angle:F0}°  Z {RotationZ3D.Angle:F0}°  Zoom {PanelScale3D.ScaleX:F2}  Opacidade {_opacity:P0}";
        StatusText.Text = _interactionLocked ? "Interação bloqueada · Ctrl+L para desbloquear" : _message;
    }
    private void ConfigureExtraTools()
    {
        _toolsMenu = new ContextMenu();
        _toolsMenu.Items.Add(CreateMenuItem("Próxima face", () => AdvanceFace(1), "PageDown"));
        _toolsMenu.Items.Add(CreateMenuItem("Face anterior", () => AdvanceFace(-1), "PageUp"));
        _toolsMenu.Items.Add(CreateMenuItem("Centralizar cubo", CenterCube, "Ctrl+0"));
        _toolsMenu.Items.Add(CreateMenuItem("Redefinir tudo", () => Reset_Click(this, new RoutedEventArgs()), "Ctrl+R"));
        _toolsMenu.Items.Add(new Separator());

        var transparencyMenu = new MenuItem { Header = "Transparência da janela" };
        foreach (var percentage in new[] { 100, 90, 80, 70, 60, 50, 40, 30 })
        {
            var selected = percentage;
            transparencyMenu.Items.Add(CreateMenuItem($"{selected}% de opacidade", () => SetOpacity(selected / 100.0)));
        }
        _toolsMenu.Items.Add(transparencyMenu);

        var scaleMenu = new MenuItem { Header = "Tamanho do cubo" };
        foreach (var percentage in new[] { 50, 75, 100, 125, 150, 200 })
        {
            var selected = percentage;
            scaleMenu.Items.Add(CreateMenuItem($"{selected}%", () => SetScale(GetInitialScale() * selected / 100.0)));
        }
        _toolsMenu.Items.Add(scaleMenu);

        var sensitivityMenu = new MenuItem { Header = "Sensibilidade de rotação" };
        foreach (var option in new[] { ("Baixa", 0.3), ("Normal", 0.75), ("Alta", 1.5), ("Muito alta", 2.5) })
        {
            var selected = option;
            sensitivityMenu.Items.Add(CreateMenuItem(selected.Item1, () =>
            {
                _rotationSensitivity = selected.Item2;
                _message = $"Sensibilidade: {selected.Item1}";
                UpdateStatus();
            }));
        }
        _toolsMenu.Items.Add(sensitivityMenu);
        _toolsMenu.Items.Add(new Separator());
        _toolsMenu.Items.Add(CreateMenuItem("Alternar fixação no topo", () => ToggleTopmost_Click(this, new RoutedEventArgs()), "Ctrl+T"));
        _toolsMenu.Items.Add(CreateMenuItem("Mostrar/ocultar bordas", () => ToggleBorder_Click(this, new RoutedEventArgs()), "Ctrl+B"));
        _toolsMenu.Items.Add(CreateMenuItem("Bloquear/desbloquear interação", ToggleInteractionLock, "Ctrl+L"));
        _toolsMenu.Items.Add(CreateMenuItem("Centralizar janela na tela", CenterWindow));

        CubeInteractionSurface.ContextMenu = _toolsMenu;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
    }

    private static MenuItem CreateMenuItem(string header, Action action, string? shortcut = null)
    {
        var item = new MenuItem { Header = header, InputGestureText = shortcut ?? string.Empty };
        item.Click += (_, _) => action();
        return item;
    }

    private double GetInitialScale()
    {
        return TryFindResource("CubeSizeScale") is double scale ? scale : 1.0;
    }

    private void SetOpacity(double value)
    {
        _opacity = Math.Clamp(value, 0.3, 1.0);
        Opacity = _opacity;
        if (OpacitySlider != null && Math.Abs(OpacitySlider.Value - _opacity * 100) > 0.1)
            OpacitySlider.Value = _opacity * 100;
        if (OpacityValueText != null)
            OpacityValueText.Text = $"{_opacity:P0}";
        UpdateStatus();
    }

    private void ChangeOpacity(double delta) => SetOpacity(_opacity + delta);

    private void SetScale(double value)
    {
        var scale = Math.Clamp(value, 0.2, 3.0);
        PanelScale3D.ScaleX = scale;
        PanelScale3D.ScaleY = scale;
        PanelScale3D.ScaleZ = scale;
        UpdateStatus();
    }

    private void ChangeScale(double delta) => SetScale(PanelScale3D.ScaleX + delta);

    private void CenterCube()
    {
        PanelTranslate3D.OffsetX = 0;
        PanelTranslate3D.OffsetY = 0;
        PanelTranslate3D.OffsetZ = 0;
        UpdateStatus();
    }

    private void CenterWindow()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left + (workArea.Width - ActualWidth) / 2;
        Top = workArea.Top + (workArea.Height - ActualHeight) / 2;
    }

    private void ToggleInteractionLock()
    {
        _interactionLocked = !_interactionLocked;
        StopDrag();
        UpdateCursor();
        UpdateStatus();
    }


    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityValueText == null || TransformText == null)
            return;

        SetOpacity(e.NewValue / 100.0);
    }

    private void ToolsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_toolsMenu == null)
            return;

        _toolsMenu.PlacementTarget = ToolsButton;
        _toolsMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        _toolsMenu.IsOpen = true;
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBoxBase || e.OriginalSource is PasswordBox)
            return;

        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;

        if (control && e.Key == Key.L)
            ToggleInteractionLock();
        else if (control && e.Key == Key.R)
            Reset_Click(this, new RoutedEventArgs());
        else if (control && e.Key == Key.D0)
            CenterCube();
        else if (control && e.Key == Key.T)
            ToggleTopmost_Click(this, new RoutedEventArgs());
        else if (control && e.Key == Key.B)
            ToggleBorder_Click(this, new RoutedEventArgs());
        else if (!_interactionLocked && e.Key == Key.PageDown)
            AdvanceFace(1);
        else if (!_interactionLocked && e.Key == Key.PageUp)
            AdvanceFace(-1);
        else if (!_interactionLocked && (e.Key == Key.Add || e.Key == Key.OemPlus))
            ChangeScale(0.1);
        else if (!_interactionLocked && (e.Key == Key.Subtract || e.Key == Key.OemMinus))
            ChangeScale(-0.1);
        else if (e.Key == Key.Escape && _toolsMenu?.IsOpen == true)
            _toolsMenu.IsOpen = false;
        else
            return;

        e.Handled = true;
    }

}
