using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;

namespace MaestriniDev.Windows;

public partial class Page2Window : Window
{
    private Point? _lastPoint;
    private bool _dragging;
    private string _currentTool = "Select";
    private static readonly (double X, double Y)[] Faces =
        [(0, 0), (0, 90), (0, 180), (0, -90), (-90, 0), (90, 0)];

    public Page2Window()
    {
        InitializeComponent();
        UpdateStatus();
    }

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
                Visual3D visual3D => VisualTreeHelper.GetParent(visual3D),
                _ => null
            };
        }
        return false;
    }

    private void ToggleTopmost_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        PinButton.Content = Topmost ? "●" : "○";
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static IEnumerable<IImageEditorHost> GetActiveEditorHosts()
    {
        if (Application.Current == null) yield break;
        foreach (var window in Application.Current.Windows.OfType<IImageEditorHost>())
        {
            yield return window;
        }
    }

    private void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton button)
            return;

        var toolTag = button.Tag?.ToString() ?? "Select";
        _currentTool = toolTag;

        UncheckOtherToggles(button);
        button.IsChecked = true;

        StatusText.Text = $"Ferramenta: {button.Content}";

        // Replica a ferramenta selecionada no Editor de Imagem (Page1Window) ou Canvas Flutuante
        foreach (var host in GetActiveEditorHosts())
        {
            host.SelectTool(toolTag);
        }
    }

    private void UncheckOtherToggles(ToggleButton current)
    {
        foreach (var visual in CubeRoot.Children.OfType<Viewport2DVisual3D>())
        {
            if (visual.Visual is Border border && border.Child is Panel panel)
            {
                UncheckInPanel(panel, current);
            }
        }
    }

    private void UncheckInPanel(Panel panel, ToggleButton current)
    {
        foreach (var child in panel.Children)
        {
            if (child is ToggleButton toggle && toggle != current)
            {
                toggle.IsChecked = false;
            }
            else if (child is Panel childPanel)
            {
                UncheckInPanel(childPanel, current);
            }
            else if (child is ScrollViewer sv && sv.Content is Panel svPanel)
            {
                UncheckInPanel(svPanel, current);
            }
        }
    }

    private void Action_Click(object sender, RoutedEventArgs e) => ToolAction_Click(sender, e);

    private async void ToolAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
            return;

        var action = button.Tag?.ToString() ?? "";
        if (action == "openEditor")
        {
            var editorWindow = Application.Current.Windows.OfType<Page1Window>().FirstOrDefault();
            if (editorWindow == null)
            {
                editorWindow = new Page1Window();
                editorWindow.Show();
            }
            if (editorWindow.WindowState == WindowState.Minimized)
                editorWindow.WindowState = WindowState.Normal;
            editorWindow.Activate();
            editorWindow.SelectTool(_currentTool);
            StatusText.Text = "Editor aberto";
            return;
        }

        if (action == "openFloatingCanvas")
        {
            var canvasWindow = Application.Current.Windows.OfType<FloatingCanvasWindow>().FirstOrDefault();
            if (canvasWindow == null)
            {
                canvasWindow = new FloatingCanvasWindow();
                canvasWindow.Show();
            }
            if (canvasWindow.WindowState == WindowState.Minimized)
                canvasWindow.WindowState = WindowState.Normal;
            canvasWindow.Activate();
            StatusText.Text = "Canvas flutuante aberto";
            return;
        }

        if (action == "capture")
        {
            var host = GetActiveEditorHosts().FirstOrDefault();
            if (host != null)
            {
                StatusText.Text = "Iniciando captura de tela...";
                await host.TriggerCapture();
                StatusText.Text = "Captura adicionada como camada!";
                return;
            }

            var editorWindow = new Page1Window();
            editorWindow.Show();
            if (editorWindow.WindowState == WindowState.Minimized)
                editorWindow.WindowState = WindowState.Normal;
            editorWindow.Activate();

            StatusText.Text = "Iniciando captura de tela...";
            await editorWindow.TriggerCapture();
            StatusText.Text = "Captura adicionada como camada!";
            return;
        }

        // Replica ações como import, paste, export, clear, delete, front, back no editor ou canvas flutuante
        var activeHost = GetActiveEditorHosts().FirstOrDefault();
        if (activeHost == null && (action == "import" || action == "paste"))
        {
            var targetEditor = new Page1Window();
            targetEditor.Show();
            activeHost = targetEditor;
        }

        if (activeHost != null)
        {
            activeHost.ExecuteAction(action);
            StatusText.Text = $"Comando executado: {button.Content}";
            return;
        }

        StatusText.Text = $"Ação: {button.Content}";
    }

    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag?.ToString() is not string colorHex)
            return;

        foreach (var host in GetActiveEditorHosts())
        {
            host.SetPrimaryColor(colorHex);
        }
        StatusText.Text = $"Cor definida: {colorHex}";
    }

    private void FillSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag?.ToString() is not string fillHex)
            return;

        foreach (var host in GetActiveEditorHosts())
        {
            host.SetFillColor(fillHex);
        }
        StatusText.Text = $"Fundo definido: {fillHex}";
    }

    private void TextColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag?.ToString() is not string colorHex)
            return;

        foreach (var host in GetActiveEditorHosts())
        {
            host.SetTextColor(colorHex);
        }
        StatusText.Text = $"Cor do texto: {colorHex}";
    }

    private void StrokeQuick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || !double.TryParse(button.Tag?.ToString(), out var width))
            return;

        foreach (var host in GetActiveEditorHosts())
        {
            host.SetStrokeWidth(width);
        }
        StatusText.Text = $"Espessura: {width}px";
    }

    private void FontSize_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || !double.TryParse(button.Tag?.ToString(), out var size))
            return;

        foreach (var host in GetActiveEditorHosts())
        {
            host.SetFontSize(size);
        }
        StatusText.Text = $"Fonte: {size}px";
    }

    private void StrokeInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox tb)
        {
            ApplyStrokeWidth(tb.Text);
            e.Handled = true;
        }
    }

    private void StrokeInput_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb)
            ApplyStrokeWidth(tb.Text);
    }

    private void ApplyStrokeWidth(string text)
    {
        if (double.TryParse(text.Replace("px", "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var width) ||
            double.TryParse(text.Replace("px", "").Trim(), out width))
        {
            width = Math.Clamp(width, 1, 20);
            foreach (var host in GetActiveEditorHosts())
            {
                host.SetStrokeWidth(width);
            }
            StatusText.Text = $"Espessura: {width}px";
        }
    }

    private void FontSizeInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox tb)
        {
            ApplyFontSize(tb.Text);
            e.Handled = true;
        }
    }

    private void FontSizeInput_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb)
            ApplyFontSize(tb.Text);
    }

    private void ApplyFontSize(string text)
    {
        if (double.TryParse(text.Replace("px", "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var size) ||
            double.TryParse(text.Replace("px", "").Trim(), out size))
        {
            size = Math.Clamp(size, 10, 200);
            foreach (var host in GetActiveEditorHosts())
            {
                host.SetFontSize(size);
            }
            StatusText.Text = $"Fonte: {size}px";
        }
    }

    private void CubeText_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            foreach (var host in GetActiveEditorHosts())
            {
                host.SetItemText(tb.Text);
            }
        }
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is Slider slider)
        {
            ApplyFillOpacity(slider.Value);
        }
    }

    private void OpacityInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox tb)
        {
            ApplyOpacityFromText(tb.Text);
            e.Handled = true;
        }
    }

    private void OpacityInput_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb)
            ApplyOpacityFromText(tb.Text);
    }

    private void ApplyOpacityFromText(string text)
    {
        var clean = text.Replace("%", "").Trim();
        if (double.TryParse(clean, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var val) ||
            double.TryParse(clean, out val))
        {
            if (val > 1.0) val /= 100.0;
            val = Math.Clamp(val, 0.0, 1.0);
            ApplyFillOpacity(val);
        }
    }

    private void ApplyFillOpacity(double opacity)
    {
        foreach (var host in GetActiveEditorHosts())
        {
            host.SetFillOpacity(opacity);
        }
        if (StatusText != null)
        {
            StatusText.Text = $"Transparência: {(int)(opacity * 100)}%";
        }
    }

    private void BoldToggle_Click(object sender, RoutedEventArgs e)
    {
        foreach (var host in GetActiveEditorHosts())
        {
            host.ToggleBold();
        }
        StatusText.Text = "Negrito alternado";
    }

    private void ResetCube_Click(object sender, RoutedEventArgs e)
    {
        StopRotationAnimation();
        RotationX3D.Angle = 0;
        RotationY3D.Angle = 0;
        RotationZ3D.Angle = 0;
        UpdateStatus();
    }

    private void Viewport_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _lastPoint = e.GetPosition(Viewport);
        _dragging = false;
    }

    private void Viewport_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_lastPoint is not Point last || e.LeftButton != MouseButtonState.Pressed)
            return;

        var current = e.GetPosition(Viewport);
        var delta = current - last;

        if (!_dragging)
        {
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            StopRotationAnimation();
            _dragging = true;
            Mouse.Capture(Viewport, CaptureMode.Element);
            e.Handled = true;
            return;
        }

        _lastPoint = current;
        RotationY3D.Angle += delta.X * 0.75;
        RotationX3D.Angle = Math.Clamp(RotationX3D.Angle - delta.Y * 0.75, -90, 90);

        UpdateStatus();
        e.Handled = true;
    }

    private void Viewport_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var wasDragging = _dragging;
        StopDrag();

        if (wasDragging)
        {
            SnapToNearestFace();
            e.Handled = true;
        }
    }

    private void Viewport_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_dragging)
            return;

        StopDrag();
        SnapToNearestFace();
    }

    private void StopDrag()
    {
        _dragging = false;
        _lastPoint = null;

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
        foreach (var rotation in new[] { RotationX3D, RotationY3D })
        {
            var angle = rotation.Angle;
            rotation.BeginAnimation(AxisAngleRotation3D.AngleProperty, null);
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
        StopRotationAnimation();
        AnimateRotation(RotationX3D, target.X);
        var shortestY = RotationY3D.Angle + ((target.Y - RotationY3D.Angle + 540) % 360 + 360) % 360 - 180;
        AnimateRotation(RotationY3D, shortestY);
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

    private void UpdateStatus()
    {
        TransformText.Text = $"X {RotationX3D.Angle:F0}° · Y {RotationY3D.Angle:F0}°";
    }
}
