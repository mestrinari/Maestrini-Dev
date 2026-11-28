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

namespace Maestrini_Dev;

public partial class MainWindow : Window
{
    private readonly Dictionary<string, Window> _modules = new();
    private string _mode = "rotate";
    private Point? _lastPoint;
    private bool _dragging;
    private bool _borderVisible = true;

    public MainWindow()
    {
        InitializeComponent();
        UpdateStatus();
        SetMode(_mode);
    }

    private void Module_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string module })
            return;

        var windowType = module switch
        {
            "collections" => "CollectionsWindow",
            "http-client" => "ApiWindow",
            "workflows" => "WorkflowsWindow",
            "console" => "ConsoleWindow",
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
        StatusText.Text = mode switch
        {
            "move" => "Modo: Mover Janela (Arraste a tela)",
            "rotate" => "Modo: Girar Cubo (Arraste ou roda do mouse)",
            "z" => "Modo: Rotação Z (Arraste horizontal)",
            "depth" => "Modo: Profundidade (Arraste vertical)",
            _ => "Pronto"
        };
        UpdateModeButtons();
        UpdateCursor();
    }

    private void UpdateCursor()
    {
        var cursor = _mode switch
        {
            "move" => Cursors.SizeAll,
            "rotate" => Cursors.Hand,
            "z" => Cursors.SizeWE,
            "depth" => Cursors.SizeNS,
            _ => Cursors.Arrow
        };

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
    private void ModeRotate_Click(object sender, RoutedEventArgs e) => SetMode("rotate");
    private void ModeZ_Click(object sender, RoutedEventArgs e) => SetMode("z");
    private void ModeDepth_Click(object sender, RoutedEventArgs e) => SetMode("depth");

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        RotationY3D.BeginAnimation(System.Windows.Media.Media3D.AxisAngleRotation3D.AngleProperty, null);
        RotationX3D.Angle = 0;
        RotationY3D.Angle = 0;
        RotationZ3D.Angle = 0;
        PanelTranslate3D.OffsetX = 0;
        PanelTranslate3D.OffsetY = 0;
        PanelTranslate3D.OffsetZ = 0;
        PanelScale3D.ScaleX = 1;
        PanelScale3D.ScaleY = 1;
        PanelScale3D.ScaleZ = 1;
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
        if (e.RightButton == MouseButtonState.Pressed)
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

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private void Viewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsButton(e.OriginalSource as DependencyObject))
            return;

        if (_mode == "move")
        {
            DragMove();
            return;
        }

        RotationY3D.BeginAnimation(System.Windows.Media.Media3D.AxisAngleRotation3D.AngleProperty, null);
        _lastPoint = e.GetPosition(this);
        _dragging = true;
        Viewport.CaptureMouse();
        e.Handled = true;
    }

    private void Viewport_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || _lastPoint is not Point last || e.LeftButton != MouseButtonState.Pressed)
            return;

        var current = e.GetPosition(this);
        var delta = current - last;
        _lastPoint = current;

        if (_mode == "rotate")
        {
            RotationY3D.Angle += delta.X * 0.7;
            RotationX3D.Angle = Math.Clamp(RotationX3D.Angle - delta.Y * 0.3, -35, 35);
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
    }

    private void Viewport_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        StopDrag();
        if (_mode == "rotate")
            SnapToNearestFace();
    }

    private void Viewport_LostMouseCapture(object sender, MouseEventArgs e) => StopDrag();

    private void StopDrag()
    {
        _dragging = false;
        _lastPoint = null;

        if (Viewport.IsMouseCaptured)
            Viewport.ReleaseMouseCapture();
    }

    private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        RotationY3D.BeginAnimation(System.Windows.Media.Media3D.AxisAngleRotation3D.AngleProperty, null);
        var currentFace = Math.Round(RotationY3D.Angle / 90.0);
        var nextFace = currentFace + (e.Delta > 0 ? 1 : -1);
        AnimateToFace(nextFace * 90);
        e.Handled = true;
    }

    private void SnapToNearestFace()
    {
        var angle = Math.Round(RotationY3D.Angle / 90.0) * 90.0;
        AnimateToFace(angle);
    }

    private void AnimateToFace(double target)
    {
        var animation = new DoubleAnimation
        {
            To = target,
            Duration = TimeSpan.FromMilliseconds(220),
            AccelerationRatio = 0.15,
            DecelerationRatio = 0.75,
            FillBehavior = FillBehavior.Stop
        };

        animation.Completed += (_, _) =>
        {
            RotationY3D.BeginAnimation(System.Windows.Media.Media3D.AxisAngleRotation3D.AngleProperty, null);
            RotationY3D.Angle = target;
            UpdateStatus();
        };

        RotationY3D.BeginAnimation(System.Windows.Media.Media3D.AxisAngleRotation3D.AngleProperty, animation);
    }

    private void UpdateStatus()
    {
        TransformText.Text = $"X {RotationX3D.Angle:F0}° · Y {RotationY3D.Angle:F0}° · Z {RotationZ3D.Angle:F0}°";
    }
}
