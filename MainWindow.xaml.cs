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
    private bool _pressStartedOnButton;
    private bool _borderVisible = true;

    public MainWindow()
    {
        InitializeComponent();
        UpdateStatus();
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
            "move" => "Arraste a barra para mover a janela",
            "rotate" => "Gire pelo arraste ou pela roda do mouse",
            "z" => "Arraste para inclinar no eixo Z",
            "depth" => "Arraste para ajustar a profundidade",
            _ => "Pronto"
        };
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
        RotationY3D.BeginAnimation(System.Windows.Media.Media3D.AxisAngleRotation3D.AngleProperty, null);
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
        _lastPoint = e.GetPosition(Viewport);
        _pressStartedOnButton = IsButton(e.OriginalSource as DependencyObject);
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
        if (_lastPoint is not Point last || e.LeftButton != MouseButtonState.Pressed)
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
            Mouse.Capture(Viewport, CaptureMode.Element);
            e.Handled = true;
            return;
        }

        _lastPoint = current;
        if (_mode == "rotate")
        {
            RotationY3D.Angle += delta.X * 0.75;
            RotationX3D.Angle = Math.Clamp(RotationX3D.Angle - delta.Y * 0.25, -25, 25);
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

        if (Mouse.Captured == Viewport)
            Mouse.Capture(null);
    }

    private void Viewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        AdvanceFace(e.Delta > 0 ? -1 : 1);
        e.Handled = true;
    }

    private void StopRotationAnimation()
    {
        var angle = RotationY3D.Angle;
        RotationY3D.BeginAnimation(System.Windows.Media.Media3D.AxisAngleRotation3D.AngleProperty, null);
        RotationY3D.Angle = angle;
    }

    private void AdvanceFace(int direction)
    {
        StopRotationAnimation();
        var current = Math.Round(RotationY3D.Angle / 90.0, MidpointRounding.AwayFromZero);
        AnimateToFace((current + direction) * 90.0);
    }

    private void SnapToNearestFace()
    {
        var angle = Math.Round(RotationY3D.Angle / 90.0) * 90.0;
        AnimateToFace(angle);
    }

    private void AnimateToFace(double target)
    {
        StopRotationAnimation();
        var animation = new DoubleAnimation
        {
            From = RotationY3D.Angle,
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
