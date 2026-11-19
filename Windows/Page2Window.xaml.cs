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
using MaestriniDev.Services;

namespace MaestriniDev.Windows;

public partial class Page2Window : Window, ICubeHost
{
    private readonly CubeController _cubeController;
    private string _currentTool = "Select";
    private readonly ComboBox _targetPicker = new() { MinWidth = 180, Margin = new Thickness(8), DisplayMemberPath = "Label" };
    private IImageEditorHost? _targetHost;
    private bool _refreshingTargets;
    private bool _ready;
    private sealed record EditorTarget(IImageEditorHost Host, string Label);

    public Window Window => this;
    public FrameworkElement InteractionSurface => CubeInteractionSurface;
    Viewport3D ICubeHost.Viewport => Viewport;
    ModelVisual3D ICubeHost.CubeRoot => CubeRoot;
    AxisAngleRotation3D ICubeHost.RotationX3D => RotationX3D;
    AxisAngleRotation3D ICubeHost.RotationY3D => RotationY3D;
    AxisAngleRotation3D ICubeHost.RotationZ3D => RotationZ3D;
    ScaleTransform3D ICubeHost.PanelScale3D => PanelScale3D;
    TranslateTransform3D ICubeHost.PanelTranslate3D => PanelTranslate3D;
    TextBlock? ICubeHost.StatusText => StatusText;
    TextBlock? ICubeHost.TransformText => TransformText;

    public Page2Window()
    {
        InitializeComponent();
        _cubeController = new CubeController(this, initialMode: "rotate");
        var originalContent = (UIElement)Content;
        Content = null;
        var layout = new DockPanel();
        var targetRow = new StackPanel { Orientation = Orientation.Horizontal, Background = new SolidColorBrush(Color.FromRgb(20, 36, 59)) };
        targetRow.Children.Add(new TextBlock { Text = "Editor ativo", Margin = new Thickness(12, 12, 0, 0), Foreground = Brushes.White });
        targetRow.Children.Add(_targetPicker);
        DockPanel.SetDock(targetRow, Dock.Top);
        layout.Children.Add(targetRow);
        layout.Children.Add(originalContent);
        Content = layout;
        _targetPicker.DropDownOpened += (_, _) => RefreshTargets();
        _targetPicker.SelectionChanged += (_, _) =>
        {
            if (!_refreshingTargets) _targetHost = (_targetPicker.SelectedItem as EditorTarget)?.Host;
        };
        Activated += (_, _) => RefreshTargets();
        Closed += (_, _) => _cubeController.DetachEvents();
        _ready = true;
        RefreshTargets();
    }

    private void RefreshTargets()
    {
        if (Application.Current == null) return;
        var targets = new List<EditorTarget>();
        var seen = new HashSet<ImageEditorSession>();
        foreach (var host in Application.Current.Windows.OfType<IImageEditorHost>())
        {
            var session = host switch
            {
                Page1Window editor => editor.Session,
                FloatingCanvasWindow canvas => canvas.Session,
                _ => null
            };
            if (session == null || !seen.Add(session)) continue;
            var window = (Window)host;
            targets.Add(new EditorTarget(host, window.Title));
        }
        _refreshingTargets = true;
        try
        {
            var chosen = targets.FirstOrDefault(t => ReferenceEquals(t.Host, _targetHost)) ?? targets.FirstOrDefault();
            _targetHost = chosen?.Host;
            _targetPicker.ItemsSource = targets;
            _targetPicker.SelectedItem = chosen;
        }
        finally { _refreshingTargets = false; }
    }

    private IEnumerable<IImageEditorHost> GetActiveEditorHosts()
    {
        if (!_ready) yield break;
        RefreshTargets();
        if (_targetHost != null) yield return _targetHost;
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
            _targetHost = editorWindow;
            RefreshTargets();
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
            _targetHost = canvasWindow.GetEditor() is { } linked ? linked : canvasWindow;
            RefreshTargets();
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
}
