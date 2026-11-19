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
    private readonly ComboBox _targetPicker = new() { MinWidth = 180, MaxWidth = 360, Height = 32, Margin = new Thickness(8), DisplayMemberPath = "Label" };
    private IImageEditorHost? _targetHost;
    private bool _refreshingTargets;
    private bool _ready;
    private bool _syncControls;
    private ImageEditorSession? _observedSession;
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
        ImageFontFamily.ItemsSource = Fonts.SystemFontFamilies.Select(font => font.Source).OrderBy(name => name).ToArray();
        ImageFontFamily.SelectedItem = "Segoe UI";
        BorderColorPicker.SetColor("#0EA5E9"); FillColorPicker.SetColor("transparent"); TextColorPicker.SetColor("#FFFFFF");
        BorderColorPicker.ColorSelected += color => { foreach (var host in GetActiveEditorHosts()) host.SetPrimaryColor(color); };
        FillColorPicker.ColorSelected += color => { foreach (var host in GetActiveEditorHosts()) host.SetFillColor(color); };
        TextColorPicker.ColorSelected += color => { foreach (var host in GetActiveEditorHosts()) host.SetTextColor(color); };

        foreach (var face in CubeRoot.Children.OfType<Viewport2DVisual3D>())
        {
            if (face.Visual is not Border border || border.Child is not UIElement content) continue;
            border.Child = null;
            border.Child = new ScrollViewer
            {
                Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(2)
            };
        }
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
            if (!_refreshingTargets) { _targetHost = (_targetPicker.SelectedItem as EditorTarget)?.Host; RefreshTargets(); }
        };
        Activated += (_, _) => RefreshTargets();
        Closed += (_, _) => { _cubeController.DetachEvents(); if (_observedSession != null) _observedSession.Changed -= EditorSessionChanged; };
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
            var session = _targetHost switch { Page1Window editor => editor.Session, FloatingCanvasWindow canvas => canvas.Session, _ => null };
            if (!ReferenceEquals(session, _observedSession))
            {
                if (_observedSession != null) _observedSession.Changed -= EditorSessionChanged;
                _observedSession = session;
                if (_observedSession != null) _observedSession.Changed += EditorSessionChanged;
                SyncEditingControls();
            }
            _targetPicker.ItemsSource = targets;
            _targetPicker.SelectedItem = chosen;
        }
        finally { _refreshingTargets = false; }
    }

    private void EditorSessionChanged(object? sender, EventArgs e) => SyncEditingControls();

    private void SyncEditingControls()
    {
        if (_observedSession == null || !_ready) return;
        _syncControls = true;
        try
        {
            _currentTool = _observedSession.Tool;
            SyncToolToggles(_currentTool);
            var item = _observedSession.Document.Items.FirstOrDefault(item => item.Id == _observedSession.SelectedId);
            ImageFontFamily.SelectedItem = item?.Kind == "Text" ? item.FontFamily : _observedSession.FontFamily;
            EraserWidthSlider.Value = item?.Kind == "Eraser" ? item.StrokeWidth : _observedSession.EraserWidth;
            EraserDensitySlider.Value = item?.Kind == "Eraser" ? item.EraserDensity : _observedSession.EraserDensity;
            if (item != null)
            {
                BorderColorPicker.SetColor(item.Color);
                FillColorPicker.SetColor(item.Fill);
                TextColorPicker.SetColor(item.TextColor ?? item.Color);
                if (item.Kind != "Eraser")
                {
                    var strokeText = item.StrokeWidth.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                    if (PenStrokeInput != null) PenStrokeInput.Text = strokeText;
                    if (ShapeStrokeInput != null) ShapeStrokeInput.Text = strokeText;
                }
                if (FillOpacitySlider != null) FillOpacitySlider.Value = item.Opacity;
                if (FillOpacityInput != null) FillOpacityInput.Text = $"{(int)Math.Round(item.Opacity * 100)}%";
                if (item.Kind == "Text")
                {
                    if (CubeTextInput != null && !CubeTextInput.IsKeyboardFocused) CubeTextInput.Text = item.Text;
                    if (CubeFontSizeInput != null && !CubeFontSizeInput.IsKeyboardFocused)
                        CubeFontSizeInput.Text = item.FontSize.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                }
            }
        }
        finally { _syncControls = false; }
    }

    private void SyncToolToggles(string activeTool)
    {
        foreach (var visual in CubeRoot.Children.OfType<Viewport2DVisual3D>())
        {
            if (visual.Visual is not Border border) continue;
            if (border.Child is Panel panel) SyncTogglesInPanel(panel, activeTool);
            else if (border.Child is ScrollViewer { Content: Panel scrollPanel }) SyncTogglesInPanel(scrollPanel, activeTool);
        }
    }

    private static void SyncTogglesInPanel(Panel panel, string activeTool)
    {
        foreach (var child in panel.Children)
        {
            if (child is ToggleButton toggle)
                toggle.IsChecked = string.Equals(toggle.Tag?.ToString(), activeTool, StringComparison.Ordinal);
            else if (child is Panel childPanel)
                SyncTogglesInPanel(childPanel, activeTool);
            else if (child is ScrollViewer { Content: Panel svPanel })
                SyncTogglesInPanel(svPanel, activeTool);
        }
    }

    private IEnumerable<IImageEditorHost> GetActiveEditorHosts()
    {
        if (!_ready || _syncControls) yield break;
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
            if (visual.Visual is not Border border) continue;
            if (border.Child is Panel panel) UncheckInPanel(panel, current);
            else if (border.Child is ScrollViewer { Content: Panel scrollPanel }) UncheckInPanel(scrollPanel, current);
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
        BorderColorPicker.SetColor(colorHex);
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
        FillColorPicker.SetColor(fillHex);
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
        TextColorPicker.SetColor(colorHex);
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
            width = Math.Clamp(width, 1, 120);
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
        if (!_syncControls)
        {
            _syncControls = true;
            try
            {
                if (FillOpacitySlider != null && Math.Abs(FillOpacitySlider.Value - opacity) > 0.001)
                    FillOpacitySlider.Value = opacity;
                if (FillOpacityInput != null && !FillOpacityInput.IsKeyboardFocused)
                    FillOpacityInput.Text = $"{(int)Math.Round(opacity * 100)}%";
            }
            finally { _syncControls = false; }
        }
        foreach (var host in GetActiveEditorHosts())
        {
            host.SetFillOpacity(opacity);
        }
        if (StatusText != null)
        {
            StatusText.Text = $"Transparência: {(int)Math.Round(opacity * 100)}%";
        }
    }

    private void ImageFontFamily_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || ImageFontFamily.SelectedItem is not string family) return;
        foreach (var host in GetActiveEditorHosts()) host.SetFontFamily(family);
    }
    private void EraserWidth_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        foreach (var host in GetActiveEditorHosts()) host.SetEraserWidth(e.NewValue);
    }
    private void EraserDensity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        foreach (var host in GetActiveEditorHosts()) host.SetEraserDensity(e.NewValue);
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
