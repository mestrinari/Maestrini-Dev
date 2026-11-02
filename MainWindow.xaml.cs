using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Windows;
namespace Maestrini_Dev;

public partial class MainWindow : Window
{
    private string _mode = "move";
    private Point? _lastPoint;
    private Point? _resizePoint;
    public MainWindow() { InitializeComponent(); UpdateStatus(); }

    private void Module_Click(object sender, RoutedEventArgs e)
    {
        Window? modal = (sender as FrameworkElement)?.Tag?.ToString() switch
        {
            "http-client" => new ApiWindow(),
            "workflows" => new WorkflowsWindow(),
            "collections" => new CollectionsWindow(),
            "console" => new ConsoleWindow(),
            _ => null
        };
        if (modal == null) return;
        modal.Owner = this;
        modal.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        modal.ShowDialog();
    }

    private void SetMode(string mode) { _mode = mode; StatusText.Text = $"Modo: {mode}. Arraste o cabeçalho do painel."; }
    private void ModeMove_Click(object s, RoutedEventArgs e) => SetMode("move");
    private void ModeRotate_Click(object s, RoutedEventArgs e) => SetMode("rotate");
    private void ModeZ_Click(object s, RoutedEventArgs e) => SetMode("z");
    private void ModeDepth_Click(object s, RoutedEventArgs e) => SetMode("depth");
    private void Reset_Click(object s, RoutedEventArgs e)
    {
        RotationX3D.Angle = 7; RotationY3D.Angle = -8; RotationZ3D.Angle = 0;
        PanelTranslate3D.OffsetX = PanelTranslate3D.OffsetY = PanelTranslate3D.OffsetZ = 0;
        PanelScale3D.ScaleX = PanelScale3D.ScaleY = PanelScale3D.ScaleZ = 1;
        UpdateStatus();
    }
    private void ToggleTopmost_Click(object s, RoutedEventArgs e) { Topmost = !Topmost; PinButton.Content = Topmost ? "FIXADO" : "LIVRE"; }
    private void ToggleBorder_Click(object s, RoutedEventArgs e)
    {
        PanelHost.BorderThickness = PanelHost.BorderThickness.Left > 0 ? new Thickness(0) : new Thickness(1);
        BorderButton.Content = PanelHost.BorderThickness.Left > 0 ? "OCULTAR BORDA" : "MOSTRAR BORDA";
    }
    private void Minimize_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object s, RoutedEventArgs e) => Close();
    private static bool IsControl(DependencyObject? source)
    {
        while (source != null) { if (source is ButtonBase) return true; source = VisualTreeHelper.GetParent(source); }
        return false;
    }
    private void DragBar_PreviewMouseLeftButtonDown(object s, MouseButtonEventArgs e)
    {
        if (IsControl(e.OriginalSource as DependencyObject)) return;
        if (_mode == "move") { DragMove(); e.Handled = true; return; }
        _lastPoint = e.GetPosition(this); PanelHost.CaptureMouse(); e.Handled = true;
    }
    private void PanelHost_PreviewMouseLeftButtonDown(object s, MouseButtonEventArgs e) { }
    private void PanelHost_MouseMove(object s, MouseEventArgs e)
    {
        if (_lastPoint is not Point last || e.LeftButton != MouseButtonState.Pressed) return;
        var current = e.GetPosition(this); var delta = current - last; _lastPoint = current;
        if (_mode == "rotate") { RotationX3D.Angle = Math.Clamp(RotationX3D.Angle - delta.Y * .3, -70, 70); RotationY3D.Angle = Math.Clamp(RotationY3D.Angle + delta.X * .3, -70, 70); }
        else if (_mode == "z") RotationZ3D.Angle += delta.X * .3;
        else if (_mode == "depth") PanelTranslate3D.OffsetZ = Math.Clamp(PanelTranslate3D.OffsetZ - delta.Y * .01, -5, 2);
        UpdateStatus();
    }
    private void PanelHost_PreviewMouseLeftButtonUp(object s, MouseButtonEventArgs e) { _lastPoint = null; PanelHost.ReleaseMouseCapture(); }
    private void PanelHost_LostMouseCapture(object s, MouseEventArgs e) => _lastPoint = null;
    private void PanelHost_MouseWheel(object s, MouseWheelEventArgs e)
    {
        var scale = Math.Clamp(PanelScale3D.ScaleX + e.Delta / 1200.0, .5, 1.8);
        PanelScale3D.ScaleX = PanelScale3D.ScaleY = PanelScale3D.ScaleZ = scale; e.Handled = true;
    }
    private void ResizeGrip_PreviewMouseLeftButtonDown(object s, MouseButtonEventArgs e) { _resizePoint = PointToScreen(e.GetPosition(this)); ResizeGrip.CaptureMouse(); e.Handled = true; }
    private void ResizeGrip_MouseMove(object s, MouseEventArgs e)
    {
        if (_resizePoint is not Point last || e.LeftButton != MouseButtonState.Pressed) return;
        var current = PointToScreen(e.GetPosition(this)); var delta = current - last; _resizePoint = current;
        var dpi = VisualTreeHelper.GetDpi(this);
        Width = Math.Max(MinWidth, Width + delta.X / dpi.DpiScaleX); Height = Math.Max(MinHeight, Height + delta.Y / dpi.DpiScaleY);
    }
    private void ResizeGrip_PreviewMouseLeftButtonUp(object s, MouseButtonEventArgs e) { _resizePoint = null; ResizeGrip.ReleaseMouseCapture(); e.Handled = true; }
    private void ResizeGrip_LostMouseCapture(object s, MouseEventArgs e) => _resizePoint = null;
    private void UpdateStatus() => TransformText.Text = $"X {RotationX3D.Angle:F0}° · Y {RotationY3D.Angle:F0}° · Z {RotationZ3D.Angle:F0}° · PROF {PanelTranslate3D.OffsetZ:F1}";

}
