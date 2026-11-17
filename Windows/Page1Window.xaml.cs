using Microsoft.Win32;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace MaestriniDev.Windows;

public partial class Page1Window : Window, IImageEditorHost
{
    private TextBox StepCode => StepsSection.StepCodeControl;
    private TextBox StepName => StepsSection.StepNameControl;
    private TextBox StepColor => StepsSection.StepColorControl;
    private TextBox StepDescription => StepsSection.StepDescriptionControl;
    private CheckBox IncludeOverlay => StepsSection.IncludeOverlayControl;
    private ListBox StepsList => StepsSection.StepsListControl;
    private StackPanel ToolsPanel => ToolsSection.ToolsPanelControl;
    private ScrollViewer Viewport => CanvasSection.ViewportControl;
    private Grid Surface => CanvasSection.SurfaceControl;
    private ScaleTransform ZoomTransform => CanvasSection.ZoomTransformControl;
    private Image PreviewImage => CanvasSection.PreviewImageControl;
    private Canvas Adorners => CanvasSection.AdornersControl;
    private Border EmptyHint => CanvasSection.EmptyHintControl;
    private StackPanel CropActions => CanvasSection.CropActionsControl;
    private StackPanel PropertiesPanels => SidebarSection.PropertiesPanelsControl;
    private TextBox CanvasW => SidebarSection.AreaControl.CanvasWControl;
    private TextBox CanvasH => SidebarSection.AreaControl.CanvasHControl;
    private ListBox ItemsList => SidebarSection.LayersControl.ItemsListControl;
    private ComboBox ItemStep => SidebarSection.LayersControl.ItemStepControl;
    private TextBlock PropertyTarget => SidebarSection.AppearanceControl.PropertyTargetControl;
    private WrapPanel Palette => SidebarSection.AppearanceControl.PaletteControl;
    private Slider ObjectOpacitySlider => SidebarSection.AppearanceControl.ObjectOpacitySliderControl;
    private TextBox ColorInput => SidebarSection.BorderControl.ColorInputControl;
    private Slider StrokeSlider => SidebarSection.BorderControl.StrokeSliderControl;
    private Slider BorderOpacitySlider => SidebarSection.BorderControl.BorderOpacitySliderControl;
    private TextBox FillInput => SidebarSection.FillControl.FillInputControl;
    private Slider OpacitySlider => SidebarSection.FillControl.OpacitySliderControl;
    private TextBox TextEditorInput => SidebarSection.TextControl.TextEditorInputControl;
    private TextBox TextColorInput => SidebarSection.TextControl.TextColorInputControl;
    private Slider FontSlider => SidebarSection.TextControl.FontSliderControl;
    private CheckBox BoldInput => SidebarSection.TextControl.BoldInputControl;
    private TextBox RotationInput => SidebarSection.TransformControl.RotationInputControl;
    private CheckBox PreviewOverlay => SidebarSection.TrackingControl.PreviewOverlayControl;
    private Button UndoButton => FooterSection.UndoButtonControl;
    private Button RedoButton => FooterSection.RedoButtonControl;
    private TextBlock ZoomText => FooterSection.ZoomTextControl;
    private TextBlock StatusText => FooterSection.StatusTextControl;
    private ImageDocument _document = new();
    private readonly ImageHistory _history = new();
    private readonly Dictionary<string, BitmapSource> _bitmaps = [];
    private readonly DispatcherTimer _draftTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly string _draftDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "ImageEditor", "Drafts");
    private string? _path, _selected, _activeStep, _savedRevision;
    private string _tool = "Select", _gesture = "";
    private Point _start, _panelStart;
    private ImageDocument? _beforeGesture;
    private ImageItem? _original;
    private Rect? _crop;
    private int _handle;
    private bool _ready, _sync, _capturing, _closed;
    private double _zoom = .5;
    private Expander? _dragPanel;
    private ImageItem? Selected => _document.Items.FirstOrDefault(i => i.Id == _selected);
    private ImageStep? ActiveStep => _document.Steps.FirstOrDefault(s => s.Id == _activeStep);
    private bool Dirty => _document.Revision != _savedRevision;
    public event EventHandler<ImageEditorResult>? DocumentConfirmed;
    public ImageEditorResult? Result { get; private set; }

    public void OpenLocalProject(string path) => LoadProject(path, false);
    public void AddLocalImage(string path) => ImportFile(path);

    public Page1Window()
    {
        InitializeComponent();
        foreach (var color in new[] { "#000001", "#0EA5E9", "#22C55E", "#E9EB71", "#F59E0B", "#A855F7", "#C3C3D4", "#FFFFFF", "#EF4444" })
        {
            var button = new Button
            {
                Background = ImageRenderer.Brush(color),
                ToolTip = color,
                Style = (Style)FindResource("EditorSwatchButtonStyle")
            };
            button.Click += (_, _) => ColorInput.Text = color;
            Palette.Children.Add(button);
        }
        _history.Reset(_document); _savedRevision = _document.Revision;
        foreach (var panel in PropertiesPanels.Children.OfType<Expander>())
        {
            var content = (UIElement)panel.Content;
            panel.Content = null;
            var host = new Grid();
            host.RowDefinitions.Add(new RowDefinition());
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var resize = new Thumb { Height = 10, Width = 28, HorizontalAlignment = HorizontalAlignment.Right, Cursor = Cursors.SizeNS, Background = new SolidColorBrush(Color.FromRgb(53, 73, 101)), ToolTip = "Arraste para ajustar a altura do painel" };
            resize.DragDelta += (_, e) => host.Height = Math.Clamp(host.ActualHeight + e.VerticalChange, 80, 700);
            Grid.SetRow(resize, 1); host.Children.Add(resize); panel.Content = host;
        }
        _draftTimer.Tick += (_, _) => SaveDraft();
        _ready = true;
        Loaded += (_, _) => { Refresh(); Fit(); };
        Closed += (_, _) => { _closed = true; _draftTimer.Stop(); _bitmaps.Clear(); };
    }

    private void Error(Exception error) { ErrorText.Text = error.Message; ErrorText.Visibility = Visibility.Visible; }
    private void ClearError() => ErrorText.Visibility = Visibility.Collapsed;
    private void Guard(Action action) { try { ClearError(); action(); } catch (Exception e) { Error(e); } }
    internal async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready || _capturing) return;
        var action = (sender as FrameworkElement)?.Tag?.ToString() ?? "";
        try
        {
            ClearError();
            if (action == "capture") { await Capture(); return; }
            if (_beforeGesture != null) CancelGesture();
            if (action.StartsWith("rotate:")) { Rotate(double.Parse(action[7..], CultureInfo.InvariantCulture)); return; }
            switch (action)
            {
                case "new": if (CanReplace()) { _document = new(); _path = null; ResetSession(); } break;
                case "open": OpenProject(); break;
                case "import": ImportFiles(); break;
                case "paste": Paste(); break;
                case "save": SaveProject(false); break;
                case "saveAs": SaveProject(true); break;
                case "export": Export(); break;
                case "recover": RecoverDraft(); break;
                case "confirm": Result = new(ImageFiles.Png(ImageRenderer.Render(_document, Bitmap, _document.IncludeOverlay)), ImageFiles.ProjectBytes(_document)); DocumentConfirmed?.Invoke(this, Result); StatusText.Text = "Resultado disponível em memória; o projeto permanece aberto."; break;
                case "undo": Restore(_history.Undo()); break;
                case "redo": Restore(_history.Redo()); break;
                case "delete": if (Selected != null) { _document.Items.Remove(Selected); _selected = null; Commit(); } break;
                case "clear": if (_document.Items.Count > 0) { _document.Items.Clear(); _selected = null; Commit(); } break;
                case "front": Reorder(true); break;
                case "back": Reorder(false); break;
                case "toggleLock": ToggleLockSelected(); break;
                case "properties": ApplyProperties(); break;
                case "resizeCanvas": ResizeCanvas(); break;
                case "crop": ApplyCrop(); break;
                case "cancel": _crop = null; Refresh(); break;
                case "zoomIn": SetZoom(_zoom + .1); break;
                case "zoomOut": SetZoom(_zoom - .1); break;
                case "fit": Fit(); break;
                case "stepAdd": SaveStep(false); break;
                case "stepUpdate": SaveStep(true); break;
                case "stepOff": _activeStep = null; Refresh(); break;
            }
        }
        catch (Exception error) { Error(error); }
    }
    private void Commit()
    {
        ImageFiles.PruneAssets(_document);
        foreach (var key in _bitmaps.Keys.Where(key => !_document.Assets.ContainsKey(key)).ToArray()) _bitmaps.Remove(key);
        _document.Revision = Guid.NewGuid().ToString("N"); _history.Push(_document);
        _draftTimer.Stop(); _draftTimer.Start(); Refresh();
    }
    private void Restore(ImageDocument? state)
    {
        if (state == null) return;
        _document = state; _selected = null; _crop = null;
        if (ActiveStep == null) _activeStep = null;
        _draftTimer.Stop(); _draftTimer.Start(); Refresh();
    }
    private void ResetSession()
    {
        _history.Reset(_document); _selected = null; _activeStep = null; _crop = null;
        _savedRevision = _document.Revision; _bitmaps.Clear(); _draftTimer.Stop(); Refresh(); Fit();
    }
    private void Refresh(bool lists = true)
    {
        if (!_ready) return;
        _sync = true;
        try
        {
            Surface.Width = _document.Width; Surface.Height = _document.Height;
            double previewScale = Math.Min(1, Math.Min(1600d / _document.Width, 1200d / _document.Height));
            PreviewImage.Source = ImageRenderer.Render(_document, Bitmap, PreviewOverlay.IsChecked == true, previewScale);
            EmptyHint.Visibility = _document.Items.Count == 0 && _document.BaseAsset == null ? Visibility.Visible : Visibility.Collapsed;
            if (lists)
            {
                CanvasW.Text = _document.Width.ToString(); CanvasH.Text = _document.Height.ToString();
                ItemsList.ItemsSource = _document.Items.AsEnumerable().Reverse().ToList(); ItemsList.SelectedItem = Selected;
                StepsList.ItemsSource = _document.Steps.Select(s => new Choice(s.Id, $"{s.Code} · {s.Name}  ({_document.Items.Count(i => i.StepId == s.Id && i.Kind != "Eraser")})")).ToList();
                StepsList.SelectedItem = StepsList.Items.Cast<Choice>().FirstOrDefault(s => s.Id == _activeStep);
                ItemStep.ItemsSource = new[] { new Choice("", "Sem rastreamento") }.Concat(_document.Steps.Select(s => new Choice(s.Id, s.Label))).ToList();
                ItemStep.SelectedValue = Selected?.StepId ?? ""; IncludeOverlay.IsChecked = _document.IncludeOverlay;
            }
            UndoButton.IsEnabled = _history.CanUndo; RedoButton.IsEnabled = _history.CanRedo;
            PropertyTarget.Text = Selected == null ? "Próximo objeto" : $"Selecionado: {Selected.Label}";
            StatusText.Text = $"{_document.Width} × {_document.Height} px · {_document.Items.Count} camadas · {ActiveStep?.Label ?? "Edição livre"}";
            Title = $"{(Dirty ? "● " : "")}{(_path == null ? "Sem título" : Path.GetFileName(_path))} — Editor de imagem";
            DrawAdorners();
        }
        finally { _sync = false; }
    }
    private BitmapSource Bitmap(string key)
    {
        if (!_bitmaps.TryGetValue(key, out var image)) { image = ImageFiles.Decode(_document.Assets[key]); _bitmaps[key] = image; }
        return image;
    }
    private string AddAsset(BitmapSource image)
    {
        var bytes = ImageFiles.Png(image); var key = Convert.ToHexString(SHA256.HashData(bytes));
        _document.Assets[key] = bytes; _bitmaps[key] = image; return key;
    }
    private void ImportFiles()
    {
        var dialog = new OpenFileDialog { Title = "Adicionar imagens como camadas", Filter = "Imagens|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff", Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        foreach (var path in dialog.FileNames) ImportFile(path);
    }
    private void ImportFile(string path)
    {
        if (new FileInfo(path).Length > 20 * 1024 * 1024) throw new InvalidOperationException("Cada imagem deve ter no máximo 20 MiB.");
        AddImage(ImageFiles.Decode(File.ReadAllBytes(path)), Path.GetFileName(path));
    }
    private void AddImage(BitmapSource image, string name)
    {
        ImageFiles.CheckDimensions(image.PixelWidth, image.PixelHeight);
        if (_document.Items.Count == 0 && _document.BaseAsset == null && !_history.CanUndo) { _document.Width = image.PixelWidth; _document.Height = image.PixelHeight; }
        double scale = Math.Min(1, Math.Min((double)_document.Width / image.PixelWidth, (double)_document.Height / image.PixelHeight));
        var item = new ImageItem { Kind = "Image", Name = name, Asset = AddAsset(image), Width = image.PixelWidth * scale, Height = image.PixelHeight * scale };
        item.X = (_document.Width - item.Width) / 2; item.Y = (_document.Height - item.Height) / 2;
        _document.Items.Add(item); _selected = item.Id; SetTool("Select"); Commit(); LoadProperties(); Fit();
    }
    private void Paste()
    {
        var image = Clipboard.GetImage();
        if (image != null) { AddImage(image, "Imagem colada"); return; }
        if (Clipboard.ContainsFileDropList()) { foreach (string path in Clipboard.GetFileDropList().Cast<string>()) ImportFile(path); return; }
        throw new InvalidOperationException("Não há imagem na área de transferência. Use Win+Shift+S ou adicione um arquivo.");
    }
    internal void Surface_DragOver(object sender, DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }
    internal void Surface_Drop(object sender, DragEventArgs e) { Guard(() => { if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) foreach (var path in paths) ImportFile(path); }); e.Handled = true; }
    internal void Tool_Click(object sender, RoutedEventArgs e) => SetTool(((FrameworkElement)sender).Tag.ToString()!);
    public void SelectTool(string tool) => SetTool(tool);
    public void ExecuteAction(string action) => Action_Click(new FrameworkElement { Tag = action }, new RoutedEventArgs());
    public async System.Threading.Tasks.Task TriggerCapture() => await Capture();
    public void SetStrokeWidth(double width)
    {
        StrokeSlider.Value = width;
        if (Selected != null)
        {
            Selected.StrokeWidth = width;
            Commit();
        }
    }
    public void SetFillOpacity(double opacity)
    {
        opacity = Math.Clamp(opacity, 0.0, 1.0);
        OpacitySlider.Value = opacity;
        if (Selected != null)
        {
            Selected.Opacity = opacity;
            Commit();
        }
    }
    public void SetItemText(string text)
    {
        TextEditorInput.Text = text;
        if (Selected != null && Selected.Kind == "Text")
        {
            Selected.Text = text;
            Commit();
        }
    }
    public void SetPrimaryColor(string hex)
    {
        ColorInput.Text = hex;
        if (Selected != null)
        {
            Selected.Color = hex;
            Commit();
        }
    }
    public void SetFillColor(string hex)
    {
        FillInput.Text = hex;
        if (Selected != null)
        {
            Selected.Fill = hex;
            Commit();
        }
    }
    public void SetTextColor(string hex)
    {
        TextColorInput.Text = hex;
        if (Selected != null)
        {
            Selected.TextColor = hex;
            Commit();
        }
    }
    public void SetFontSize(double size)
    {
        FontSlider.Value = size;
        if (Selected != null)
        {
            Selected.FontSize = size;
            Commit();
        }
    }
    public void ToggleBold()
    {
        BoldInput.IsChecked = !(BoldInput.IsChecked == true);
        if (Selected != null)
        {
            Selected.Bold = BoldInput.IsChecked == true;
            Commit();
        }
    }
    public void ToggleLockSelected()
    {
        if (Selected != null)
        {
            Selected.Locked = !Selected.Locked;
            Commit();
            LoadProperties();
            StatusText.Text = Selected.Locked ? "Camada travada (não pode ser arrastada)." : "Camada destravada.";
        }
    }
    private void SetTool(string tool)
    {
        if (_beforeGesture != null) CancelGesture(); _tool = tool; _crop = null;
        foreach (var button in ToolsPanel.Children.OfType<ToggleButton>()) button.IsChecked = button.Tag.ToString() == tool;
        Surface.Cursor = tool == "Select" ? Cursors.Arrow : Cursors.Cross;
        if (_ready) DrawAdorners();
    }
    private Point Position(MouseEventArgs e)
    {
        var p = e.GetPosition(Surface); // WPF inverts zoom, DPI and the parent PiP transform.
        return new Point(Math.Clamp(p.X, 0, _document.Width), Math.Clamp(p.Y, 0, _document.Height));
    }
    private ImageItem NewItem(string kind, Point p)
    {
        _ = ImageRenderer.Brush(ColorInput.Text); _ = ImageRenderer.Brush(FillInput.Text);
        return new ImageItem { Kind = kind, X = p.X, Y = p.Y, Color = ActiveStep?.Color ?? ColorInput.Text, Fill = FillInput.Text, Opacity = OpacitySlider.Value, ObjectOpacity = ObjectOpacitySlider.Value, BorderOpacity = BorderOpacitySlider.Value, TextColor = TextColorInput.Text, StrokeWidth = StrokeSlider.Value, FontSize = FontSlider.Value, Bold = BoldInput.IsChecked == true, Text = TextEditorInput.Text, StepId = _activeStep };
    }
    internal void Surface_Down(object sender, MouseButtonEventArgs e)
    {
        if (_capturing) return;
        Guard(() =>
        {
            _start = Position(e); _beforeGesture = _document.Clone(); _original = null; _gesture = "";
            if (_tool == "Select")
            {
                if (Selected is { Kind: "Rectangle" or "Image" or "Text" } selected && !selected.Locked && HitHandle(selected, _start) is int h && h >= 0) { _handle = h; _original = selected.Clone(); _gesture = h == 8 ? "rotate" : "resize"; }
                else
                {
                    _selected = _document.Items.LastOrDefault(i => ImageGeometry.Hit(i, _start, 6 / _zoom))?.Id;
                    if (Selected != null)
                    {
                        LoadProperties();
                        if (!Selected.Locked)
                        {
                            _original = Selected.Clone();
                            _gesture = "move";
                        }
                    }
                }
            }
            else if (_tool == "Crop") { _gesture = "crop"; _crop = new Rect(_start, _start); }
            else
            {
                var item = NewItem(_tool, _start);
                if (_tool == "Text") { if (string.IsNullOrWhiteSpace(item.Text)) { _beforeGesture = null; return; } _document.Items.Add(item); _selected = item.Id; _beforeGesture = null; Commit(); return; }
                if (_tool is "Pen" or "Eraser") item.Points.Add(new ImagePoint(_start.X, _start.Y));
                _document.Items.Add(item); _selected = item.Id; _gesture = "draw";
            }
            if (_gesture.Length > 0) Surface.CaptureMouse(); else _beforeGesture = null;
            Refresh(); e.Handled = true;
        });
    }
    internal void Surface_Move(object sender, MouseEventArgs e)
    {
        if (_beforeGesture == null || _gesture.Length == 0)
        {
            var hovered = _document.Items.LastOrDefault(i => i.Kind != "Eraser" && i.StepId != null && ImageGeometry.Hit(i, Position(e), 6 / _zoom));
            var step = _document.Steps.FirstOrDefault(s => s.Id == hovered?.StepId);
            Surface.ToolTip = step == null ? null : $"{step.Label}\n{step.Description}";
            return;
        }
        Guard(() =>
        {
            var p = Position(e); var delta = p - _start; var item = Selected;
            if (_gesture == "crop") { _crop = new Rect(_start, p); DrawAdorners(); return; }
            if (item == null) return;
            if (_gesture == "draw")
            {
                if (item.Kind is "Pen" or "Eraser") { var last = item.Points.Last(); if ((p - new Point(last.X, last.Y)).Length >= .5) item.Points.Add(new ImagePoint(p.X, p.Y)); }
                else { var r = new Rect(_start, p); item.X = r.X; item.Y = r.Y; item.Width = r.Width; item.Height = r.Height; }
            }
            else if (_original != null)
            {
                if (_gesture == "move") { item.X = _original.X + delta.X; item.Y = _original.Y + delta.Y; item.Points = _original.Points.Select(q => new ImagePoint(q.X + delta.X, q.Y + delta.Y)).ToList(); }
                else if (_gesture == "rotate")
                {
                    var center = ImageGeometry.Center(_original);
                    double angle = _original.Rotation + (Math.Atan2(p.Y - center.Y, p.X - center.X) - Math.Atan2(_start.Y - center.Y, _start.X - center.X)) * 180 / Math.PI;
                    if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) angle = Math.Round(angle / 5) * 5;
                    item.Rotation = (angle % 360 + 360) % 360;
                }
                else if (_gesture == "resize") ImageGeometry.Resize(item, _original, _handle, delta);
            }
            Refresh(false);
        });
    }
    internal void Surface_Up(object sender, MouseButtonEventArgs e)
    {
        if (_beforeGesture == null) return;
        Guard(() =>
        {
            var before = _beforeGesture; var gesture = _gesture; _beforeGesture = null; _gesture = ""; Surface.ReleaseMouseCapture();
            if (gesture == "crop") { if (_crop?.Width < 50 || _crop?.Height < 50) _crop = null; Refresh(); return; }
            if (gesture == "draw" && Selected is { } item && ((item.Kind == "Rectangle" && (item.Width < 2 || item.Height < 2)) || (item.Kind is "Pen" or "Eraser" && item.Points.Count < 2))) { _document = before; _selected = null; Refresh(); return; }
            if (gesture.Length > 0 && (gesture == "draw" || (Position(e) - _start).Length > .01)) Commit(); else Refresh();
            LoadProperties();
        });
    }
    private void CancelGesture() { if (_beforeGesture != null) _document = _beforeGesture; _beforeGesture = null; _gesture = ""; _crop = null; Surface.ReleaseMouseCapture(); Refresh(); }
    internal void Surface_LostCapture(object sender, MouseEventArgs e) { if (_beforeGesture != null) CancelGesture(); }
    private int HitHandle(ImageItem item, Point p) { var handles = ImageGeometry.Handles(item, 28 / _zoom); for (int n = 8; n >= 0; n--) if ((handles[n] - p).Length <= 10 / _zoom) return n; return -1; }
    private void DrawAdorners()
    {
        Adorners.Children.Clear(); CropActions.Visibility = _crop is { Width: >= 50, Height: >= 50 } ? Visibility.Visible : Visibility.Collapsed;
        if (_crop is Rect crop)
        {
            Adorners.Children.Add(new System.Windows.Shapes.Path { Fill = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)), Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, _document.Width, _document.Height)), new RectangleGeometry(crop)) });
            Outline(crop, "#60A5FA");
        }
        if (ActiveStep is { } active) foreach (var item in _document.Items.Where(i => i.StepId == active.Id && i.Kind != "Eraser")) Outline(ImageGeometry.Bounds(item), active.Color, item.Rotation);
        if (_tool != "Select" || Selected is not { } selected) return;
        Outline(ImageGeometry.Bounds(selected), selected.Locked ? "#94A3B8" : "#F43F5E", selected.Rotation);
        if (selected.Locked) return;
        if (selected.Kind is not ("Rectangle" or "Text" or "Image")) return;
        var handles = ImageGeometry.Handles(selected, 28 / _zoom);
        Adorners.Children.Add(new Line { X1 = handles[1].X, Y1 = handles[1].Y, X2 = handles[8].X, Y2 = handles[8].Y, Stroke = Brushes.HotPink, StrokeThickness = 1 / _zoom });
        foreach (var p in handles) { double size = 9 / _zoom; var dot = new Ellipse { Width = size, Height = size, Fill = Brushes.White, Stroke = Brushes.DeepPink, StrokeThickness = 1.5 / _zoom }; Canvas.SetLeft(dot, p.X - size / 2); Canvas.SetTop(dot, p.Y - size / 2); Adorners.Children.Add(dot); }
    }
    private void Outline(Rect rect, string color, double rotation = 0)
    {
        var outline = new Rectangle { Width = Math.Max(1, rect.Width), Height = Math.Max(1, rect.Height), Stroke = ImageRenderer.Brush(color), StrokeThickness = 1.5 / _zoom, StrokeDashArray = [4, 3], RenderTransform = new RotateTransform(rotation, rect.Width / 2, rect.Height / 2) };
        Canvas.SetLeft(outline, rect.X); Canvas.SetTop(outline, rect.Y); Adorners.Children.Add(outline);
    }
    internal void Items_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (_sync || !_ready) return; _selected = (ItemsList.SelectedItem as ImageItem)?.Id; SetTool("Select"); LoadProperties(); Refresh(false); }
    private void LoadProperties()
    {
        if (Selected is not { } item) return;
        ColorInput.Text = item.Color; FillInput.Text = item.Fill; StrokeSlider.Value = item.StrokeWidth; OpacitySlider.Value = item.Opacity; ObjectOpacitySlider.Value = item.ObjectOpacity; BorderOpacitySlider.Value = item.BorderOpacity; TextColorInput.Text = item.TextColor ?? item.Color;
        TextEditorInput.Text = item.Text; FontSlider.Value = item.FontSize; BoldInput.IsChecked = item.Bold; RotationInput.Text = item.Rotation.ToString("0.##", CultureInfo.InvariantCulture);
    }
    private void ApplyProperties()
    {
        _ = ImageRenderer.Brush(ColorInput.Text); _ = ImageRenderer.Brush(FillInput.Text); _ = ImageRenderer.Brush(TextColorInput.Text);
        if (Selected is not { } item) { StatusText.Text = "Propriedades prontas para o próximo objeto."; return; }
        if (!double.TryParse(RotationInput.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var rotation) || !double.IsFinite(rotation)) throw new InvalidOperationException("Informe uma rotação válida.");
        item.Color = ColorInput.Text; item.Fill = FillInput.Text; item.Opacity = OpacitySlider.Value; item.ObjectOpacity = ObjectOpacitySlider.Value; item.BorderOpacity = BorderOpacitySlider.Value; item.TextColor = TextColorInput.Text; item.StrokeWidth = StrokeSlider.Value; item.Text = TextEditorInput.Text; item.FontSize = FontSlider.Value; item.Bold = BoldInput.IsChecked == true;
        if (item.Kind is "Text" or "Rectangle" or "Image") item.Rotation = (rotation % 360 + 360) % 360;
        Commit();
    }
    private void Reorder(bool front) { if (Selected is not { } item) return; _document.Items.Remove(item); _document.Items.Insert(front ? _document.Items.Count : 0, item); Commit(); }
    private void Rotate(double angle) { if (Selected is not { Kind: "Text" or "Rectangle" or "Image" } item) return; item.Rotation = (angle % 360 + 360) % 360; Commit(); LoadProperties(); }
    private void ResizeCanvas()
    {
        if (!int.TryParse(CanvasW.Text, out int width) || !int.TryParse(CanvasH.Text, out int height)) throw new InvalidOperationException("Informe dimensões inteiras.");
        ImageFiles.CheckDimensions(width, height); if (_document.Width == width && _document.Height == height) return;
        if (_document.BaseAsset != null) { var baseImage = Bitmap(_document.BaseAsset); _document.BaseAsset = AddAsset(ImageRenderer.Raster(width, height, dc => dc.DrawImage(baseImage, new Rect(0, 0, baseImage.PixelWidth, baseImage.PixelHeight)))); }
        _document.Width = width; _document.Height = height; _crop = null; Commit(); Fit();
    }
    private void ApplyCrop()
    {
        if (_crop is not { Width: >= 50, Height: >= 50 } crop) return;
        int x = (int)Math.Floor(crop.X), y = (int)Math.Floor(crop.Y), w = Math.Min(_document.Width - x, (int)Math.Round(crop.Width)), h = Math.Min(_document.Height - y, (int)Math.Round(crop.Height));
        if (_document.BaseAsset != null) _document.BaseAsset = AddAsset(new CroppedBitmap(Bitmap(_document.BaseAsset), new Int32Rect(x, y, w, h)));
        foreach (var item in _document.Items) { item.X -= x; item.Y -= y; item.Points = item.Points.Select(p => new ImagePoint(p.X - x, p.Y - y)).ToList(); }
        _document.Width = w; _document.Height = h; _crop = null; SetTool("Select"); Commit(); Fit();
    }
    private void SaveStep(bool update)
    {
        string code = StepCode.Text.Trim(), name = StepName.Text.Trim(), color = StepColor.Text.Trim();
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(name)) throw new InvalidOperationException("Informe código e nome do passo.");
        _ = ImageRenderer.Brush(color);
        var step = update ? ActiveStep ?? throw new InvalidOperationException("Selecione um passo para atualizar.") : new ImageStep();
        if (_document.Steps.Any(s => s.Id != step.Id && string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Já existe um passo com esse código.");
        step.Code = code; step.Name = name; step.Description = StepDescription.Text.Trim(); step.Color = color;
        if (!update) _document.Steps.Add(step);
        foreach (var item in _document.Items.Where(i => i.StepId == step.Id)) Recolor(item, color);
        _activeStep = step.Id; ColorInput.Text = color; Commit();
    }
    private static void Recolor(ImageItem item, string color) { if (item.Kind is "Eraser" or "Image") return; item.Color = color; if (item.Kind == "Text") item.TextColor = color; if (!item.Fill.Equals("transparent", StringComparison.OrdinalIgnoreCase)) item.Fill = color; }
    internal void Steps_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_sync || !_ready) return; _activeStep = (StepsList.SelectedItem as Choice)?.Id;
        if (ActiveStep is { } step) { StepCode.Text = step.Code; StepName.Text = step.Name; StepDescription.Text = step.Description; StepColor.Text = step.Color; ColorInput.Text = step.Color; }
        Refresh(false);
    }
    internal void ItemStep_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_sync || !_ready || Selected == null) return;
        Selected.StepId = string.IsNullOrEmpty(ItemStep.SelectedValue as string) ? null : ItemStep.SelectedValue as string;
        var step = _document.Steps.FirstOrDefault(s => s.Id == Selected.StepId); if (step != null) Recolor(Selected, step.Color);
        Commit(); LoadProperties();
    }
    internal void Overlay_Click(object sender, RoutedEventArgs e) { if (_sync || !_ready) return; _document.IncludeOverlay = IncludeOverlay.IsChecked == true; Commit(); }
    internal void PreviewOverlay_Click(object sender, RoutedEventArgs e) { if (_ready) Guard(() => Refresh(false)); }
    private void SetZoom(double zoom) { _zoom = Math.Clamp(zoom, .1, 3); ZoomTransform.ScaleX = ZoomTransform.ScaleY = _zoom; ZoomText.Text = $"{_zoom:P0}"; DrawAdorners(); }
    private void Fit() { if (Viewport.ActualWidth > 40 && Viewport.ActualHeight > 40) SetZoom(Math.Min(1, Math.Min((Viewport.ActualWidth - 40) / _document.Width, (Viewport.ActualHeight - 40) / _document.Height))); }
    internal void Viewport_SizeChanged(object sender, SizeChangedEventArgs e) { if (_ready && IsLoaded) DrawAdorners(); }
    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (!_ready || _capturing) return;
        if (e.Key == Key.Escape) { CancelGesture(); _selected = null; Refresh(); e.Handled = true; return; }
        if (Keyboard.FocusedElement is TextBoxBase or ComboBox) return;
        string? action = null; bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (ctrl) action = e.Key switch { Key.Z => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? "redo" : "undo", Key.Y => "redo", Key.V => "paste", Key.S => "save", Key.O => "open", _ => null };
        else if (e.Key == Key.Delete) action = "delete";
        else if (e.Key == Key.R && Selected != null) { Guard(() => Rotate(Selected.Rotation + 15)); e.Handled = true; }
        if (action != null) { Action_Click(new Button { Tag = action }, new RoutedEventArgs()); e.Handled = true; }
    }
    internal void Panel_Down(object sender, MouseButtonEventArgs e)
    {
        _dragPanel = null;
        if (sender is not Expander panel || e.OriginalSource is not DependencyObject source) return;
        for (var current = source; current != null && current != panel; current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            if (current is ToggleButton { Name: "HeaderSite" }) { _dragPanel = panel; _panelStart = e.GetPosition(this); break; }
    }
    internal void Panel_Move(object sender, MouseEventArgs e) { if (_dragPanel != sender || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(this) - _panelStart).Length < 8) return; var panel = _dragPanel; _dragPanel = null; DragDrop.DoDragDrop(panel!, new DataObject("EditorPanel", panel), DragDropEffects.Move); }
    internal void Panel_Drop(object sender, DragEventArgs e) { if (e.Data.GetData("EditorPanel") is not Expander from || sender is not Expander to || from == to) return; int index = PropertiesPanels.Children.IndexOf(to); PropertiesPanels.Children.Remove(from); PropertiesPanels.Children.Insert(index, from); e.Handled = true; }
    private bool CanReplace()
    {
        if (!Dirty) return true;
        var choice = MessageBox.Show(this, "Salvar o projeto editável antes de continuar?", "Alterações não salvas", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (choice == MessageBoxResult.Cancel) return false;
        return choice != MessageBoxResult.Yes || SaveProject(false);
    }
    private void OpenProject() { var dialog = new OpenFileDialog { Filter = "Projeto de imagem Maestrini|*.maimage" }; if (dialog.ShowDialog(this) == true) LoadProject(dialog.FileName, false); }
    private void LoadProject(string path, bool draft)
    {
        var loaded = ImageFiles.Load(path); // Validate before replacing a valid editing session.
        if (!CanReplace()) return; _document = loaded; _path = draft ? null : path; ResetSession();
        if (draft) { _savedRevision = null; Refresh(); }
    }
    private bool SaveProject(bool saveAs)
    {
        string? path = saveAs ? null : _path;
        if (path == null) { var dialog = new SaveFileDialog { Filter = "Projeto editável Maestrini|*.maimage", DefaultExt = ".maimage", FileName = "imagem.maimage" }; if (dialog.ShowDialog(this) != true) return false; path = dialog.FileName; }
        ImageFiles.Save(path, _document); _path = path; _savedRevision = _document.Revision; Refresh(); return true;
    }
    private void Export()
    {
        var dialog = new SaveFileDialog { Filter = "Imagem PNG|*.png", DefaultExt = ".png", FileName = "imagem-editada.png" };
        if (dialog.ShowDialog(this) != true) return;
        ImageFiles.AtomicWrite(dialog.FileName, stream => stream.Write(ImageFiles.Png(ImageRenderer.Render(_document, Bitmap, _document.IncludeOverlay))));
        StatusText.Text = "PNG exportado. Use Salvar projeto para conservar as camadas.";
    }
    private void RecoverDraft()
    {
        Directory.CreateDirectory(_draftDirectory);
        var dialog = new OpenFileDialog { Title = "Recuperar documento local", InitialDirectory = _draftDirectory, Filter = "Rascunho de imagem|*.maimage" };
        if (dialog.ShowDialog(this) == true) LoadProject(dialog.FileName, true);
    }
    private void SaveDraft()
    {
        if (_beforeGesture != null || _capturing) return;
        _draftTimer.Stop();
        try { if (Dirty) ImageFiles.Save(Path.Combine(_draftDirectory, _document.Id + ".maimage"), _document); }
        catch (Exception e) { Error(new IOException("Não foi possível salvar o rascunho: " + e.Message)); }
    }
    private void Window_Closing(object? sender, CancelEventArgs e) { if (!_ready) return; try { if (_beforeGesture != null) CancelGesture(); if (!CanReplace()) e.Cancel = true; } catch (Exception error) { Error(error); e.Cancel = true; } }
    private async System.Threading.Tasks.Task Capture()
    {
        _capturing = true;
        try
        {
            Hide(); await System.Threading.Tasks.Task.Delay(250); if (_closed) return;
            var capture = DesktopImageCapture.Take(); var picker = new CaptureRegionWindow(capture.Image, capture.Bounds);
            if (picker.ShowDialog() != true || picker.Result == null) return;
            
            int count = _document.Items.Count(i => i.Kind == "Image" && i.Name.StartsWith("Captura")) + 1;
            AddImage(picker.Result, $"Captura {count}");
            StatusText.Text = $"Captura {count} adicionada como camada.";
        }
        finally { _capturing = false; if (!_closed) { Show(); Activate(); } }
    }
    private sealed record Choice(string Id, string Label);
}

public sealed record ImageEditorResult(byte[] Png, byte[] Project);

internal sealed class ImageDocument
{
    public int Version { get; set; } = 1;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Revision { get; set; } = Guid.NewGuid().ToString("N");
    public int Width { get; set; } = 1200;
    public int Height { get; set; } = 800;
    public string? BaseAsset { get; set; }
    public bool IncludeOverlay { get; set; } = true;
    public List<ImageItem> Items { get; set; } = [];
    public List<ImageStep> Steps { get; set; } = [];
    [JsonIgnore] public Dictionary<string, byte[]> Assets { get; set; } = [];
    public ImageDocument Clone() => new() { Version = Version, Id = Id, Revision = Revision, Width = Width, Height = Height, BaseAsset = BaseAsset, IncludeOverlay = IncludeOverlay, Items = Items.Select(i => i.Clone()).ToList(), Steps = Steps.Select(s => s.Clone()).ToList(), Assets = new(Assets) };
}
internal sealed class ImageItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "Rectangle";
    public string? StepId { get; set; }
    public string? Asset { get; set; }
    public string Name { get; set; } = "Imagem";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public double Rotation { get; set; }
    public string Color { get; set; } = "#0EA5E9";
    public string Fill { get; set; } = "transparent";
    public double Opacity { get; set; } = .15;
    public double ObjectOpacity { get; set; } = 1;
    public double BorderOpacity { get; set; } = 1;
    public string? TextColor { get; set; }
    public double StrokeWidth { get; set; } = 3;
    public double FontSize { get; set; } = 36;
    public bool Bold { get; set; } = true;
    public bool Locked { get; set; } = false;
    public string Text { get; set; } = "";
    public List<ImagePoint> Points { get; set; } = [];
    [JsonIgnore] public string Label => $"{(Locked ? "🔒 " : "")}{(Kind switch { "Image" => Name, "Text" => Text.Replace('\n', ' '), "Pen" => "Traço", "Eraser" => "Borracha", _ => "Retângulo" })}";
    public ImageItem Clone() { var copy = (ImageItem)MemberwiseClone(); copy.Points = [.. Points]; return copy; }
}
internal readonly record struct ImagePoint(double X, double Y);
internal static class ImageGeometry
{
    public static FormattedText Text(ImageItem item) => new(item.Text.Length == 0 ? " " : item.Text, CultureInfo.GetCultureInfo("pt-BR"), FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, item.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), item.FontSize, ImageRenderer.Brush(item.TextColor ?? item.Color), 1);
    public static Rect Bounds(ImageItem item)
    {
        if (item.Kind == "Text") { var text = Text(item); return new Rect(item.X, item.Y, Math.Max(1, text.WidthIncludingTrailingWhitespace), Math.Max(1, text.Height)); }
        if (item.Kind is "Pen" or "Eraser" && item.Points.Count > 0) { double x = item.Points.Min(p => p.X), y = item.Points.Min(p => p.Y); return new Rect(x, y, Math.Max(1, item.Points.Max(p => p.X) - x), Math.Max(1, item.Points.Max(p => p.Y) - y)); }
        return new Rect(item.X, item.Y, Math.Max(0, item.Width), Math.Max(0, item.Height));
    }
    public static Point Center(ImageItem item) { var r = Bounds(item); return new Point(r.X + r.Width / 2, r.Y + r.Height / 2); }
    public static Point Rotate(Point p, Point center, double degrees) => new RotateTransform(degrees, center.X, center.Y).Transform(p);
    public static Point[] Handles(ImageItem item, double offset)
    {
        var r = Bounds(item); var c = Center(item);
        Point[] points = [r.TopLeft, new(c.X, r.Top), r.TopRight, new(r.Right, c.Y), r.BottomRight, new(c.X, r.Bottom), r.BottomLeft, new(r.Left, c.Y), new(c.X, r.Top - offset)];
        return points.Select(p => Rotate(p, c, item.Rotation)).ToArray();
    }
    public static bool Hit(ImageItem item, Point p, double tolerance)
    {
        if (item.Kind is "Pen" or "Eraser")
        {
            for (int n = 1; n < item.Points.Count; n++)
            {
                var a = new Point(item.Points[n - 1].X, item.Points[n - 1].Y); var b = new Point(item.Points[n].X, item.Points[n].Y);
                var v = b - a; var t = v.LengthSquared == 0 ? 0 : Math.Clamp(Vector.Multiply(p - a, v) / v.LengthSquared, 0, 1);
                if ((p - (a + v * t)).Length <= tolerance + item.StrokeWidth / 2) return true;
            }
            return false;
        }
        var local = Rotate(p, Center(item), -item.Rotation); var r = Bounds(item); r.Inflate(tolerance, tolerance); return r.Contains(local);
    }
    public static void Resize(ImageItem item, ImageItem original, int handle, Vector delta)
    {
        var r = Bounds(original); var d = new RotateTransform(-original.Rotation).Value.Transform(delta);
        bool left = handle is 0 or 6 or 7, right = handle is 2 or 3 or 4, top = handle is 0 or 1 or 2, bottom = handle is 4 or 5 or 6;
        double width = Math.Max(5, r.Width + (left ? -d.X : right ? d.X : 0)), height = Math.Max(5, r.Height + (top ? -d.Y : bottom ? d.Y : 0));
        if (item.Kind == "Text") { double ratio = top || bottom ? height / r.Height : width / Math.Max(1, r.Width); item.FontSize = Math.Clamp(original.FontSize * ratio, 10, 200); var measured = Text(item); width = Math.Max(1, measured.WidthIncludingTrailingWhitespace); height = measured.Height; }
        var centerShift = new Vector(left ? (r.Width - width) / 2 : right ? (width - r.Width) / 2 : 0, top ? (r.Height - height) / 2 : bottom ? (height - r.Height) / 2 : 0);
        var newCenter = Center(original) + new RotateTransform(original.Rotation).Value.Transform(centerShift);
        item.X = newCenter.X - width / 2; item.Y = newCenter.Y - height / 2; item.Width = width; item.Height = height;
    }
}

internal static class ImageRenderer
{
    public static SolidColorBrush Brush(string value)
    {
        try { var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)); brush.Freeze(); return brush; }
        catch { throw new InvalidOperationException($"Cor inválida: {value}. Use #RRGGBB ou transparent."); }
    }
    public static BitmapSource Raster(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual(); using (var dc = visual.RenderOpen()) draw(dc);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual); bitmap.Freeze(); return bitmap;
    }
    public static BitmapSource Render(ImageDocument document, Func<string, BitmapSource> bitmap, bool overlay, double scale = 1)
    {
        int width = Math.Max(1, (int)Math.Round(document.Width * scale)), height = Math.Max(1, (int)Math.Round(document.Height * scale));
        var transform = new ScaleTransform((double)width / document.Width, (double)height / document.Height);
        BitmapSource? composed = null; var batch = new List<ImageItem>(); bool first = true;
        void Flush()
        {
            var previous = composed;
            composed = Raster(width, height, dc =>
            {
                if (previous != null) dc.DrawImage(previous, new Rect(0, 0, width, height));
                dc.PushTransform(transform);
                if (previous == null && first && document.BaseAsset != null) dc.DrawImage(bitmap(document.BaseAsset), new Rect(0, 0, document.Width, document.Height));
                foreach (var item in batch) DrawItem(dc, item, bitmap);
                dc.Pop();
            });
            first = false; batch.Clear();
        }
        foreach (var item in document.Items)
        {
            if (item.Kind != "Eraser") { batch.Add(item); continue; }
            Flush(); var mask = Raster(width, height, dc => { dc.PushTransform(transform); DrawStroke(dc, item, Brushes.Black); dc.Pop(); });
            int stride = width * 4; var pixels = new byte[stride * height]; var coverage = new byte[pixels.Length];
            composed!.CopyPixels(pixels, stride, 0); mask.CopyPixels(coverage, stride, 0);
            for (int i = 0; i < pixels.Length; i += 4) { int remaining = 255 - coverage[i + 3]; for (int channel = 0; channel < 4; channel++) pixels[i + channel] = (byte)((pixels[i + channel] * remaining + 127) / 255); }
            composed = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride); composed.Freeze();
        }
        Flush(); if (!overlay) return composed!;
        var result = composed;
        return Raster(width, height, dc => { dc.DrawImage(result, new Rect(0, 0, width, height)); dc.PushTransform(transform); DrawTracking(dc, document); dc.Pop(); });
    }
    private static void DrawStroke(DrawingContext dc, ImageItem item, Brush color)
    {
        if (item.Points.Count < 2) return;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open()) { context.BeginFigure(new Point(item.Points[0].X, item.Points[0].Y), false, false); context.PolyLineTo(item.Points.Skip(1).Select(p => new Point(p.X, p.Y)).ToArray(), true, false); }
        geometry.Freeze(); dc.DrawGeometry(null, new Pen(color, item.StrokeWidth) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, geometry);
    }
    private static void DrawItem(DrawingContext dc, ImageItem item, Func<string, BitmapSource> bitmap)
    {
        dc.PushOpacity(item.ObjectOpacity);
        if (item.Kind == "Pen") { DrawStroke(dc, item, Brush(item.Color)); dc.Pop(); return; }
        var center = ImageGeometry.Center(item); dc.PushTransform(new RotateTransform(item.Rotation, center.X, center.Y));
        if (item.Kind == "Image" && item.Asset != null) dc.DrawImage(bitmap(item.Asset), new Rect(item.X, item.Y, item.Width, item.Height));
        else if (item.Kind == "Text") dc.DrawText(ImageGeometry.Text(item), new Point(item.X, item.Y));
        else if (item.Kind == "Rectangle") { var r = new Rect(item.X, item.Y, item.Width, item.Height); dc.PushOpacity(item.Opacity); dc.DrawRectangle(Brush(item.Fill), null, r); dc.Pop(); dc.PushOpacity(item.BorderOpacity); dc.DrawRectangle(null, new Pen(Brush(item.Color), item.StrokeWidth), r); dc.Pop(); }
        dc.Pop(); dc.Pop();
    }
    private static FormattedText Label(string text, double size, Brush brush, bool bold = false) => new(text, CultureInfo.GetCultureInfo("pt-BR"), FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, brush, 1);
    private static void DrawTracking(DrawingContext dc, ImageDocument document)
    {
        var steps = document.Steps.Where(s => document.Items.Any(i => i.StepId == s.Id && i.Kind != "Eraser")).ToList(); if (steps.Count == 0) return;
        double font = Math.Clamp(document.Width / 85d, 11, 20), radius = Math.Max(9, font * .9), padding = Math.Min(font, Math.Min(document.Width, document.Height) / 8d);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, document.Width, document.Height)));
        for (int n = 0; n < steps.Count; n++) foreach (var item in document.Items.Where(i => i.StepId == steps[n].Id && i.Kind != "Eraser"))
        {
            var bounds = ImageGeometry.Bounds(item); double x = Math.Clamp(bounds.X, 0, document.Width), y = Math.Clamp(bounds.Y, 0, document.Height);
            dc.DrawEllipse(Brush(steps[n].Color), new Pen(Brushes.White, 2), new Point(x, y), radius, radius);
            var number = Label((n + 1).ToString(), font, Brushes.White, true); dc.DrawText(number, new Point(x - number.Width / 2, y - number.Height / 2));
        }
        double width = Math.Max(1, Math.Min(document.Width - padding * 2, Math.Max(240, document.Width * .4)));
        var panel = new Rect(Math.Max(0, document.Width - width - padding), padding, width, Math.Max(1, document.Height - padding * 2));
        var rows = steps.Select((s, index) => Label($"{index + 1}. {s.Label}\n{s.Description}", font, Brushes.White)).ToList();
        foreach (var row in rows) row.MaxTextWidth = Math.Max(1, width - padding * 2);
        panel.Height = Math.Min(panel.Height, rows.Sum(row => row.Height + padding) + font * 2 + padding * 2);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(225, 10, 15, 30)), null, panel, 4, 4); dc.PushClip(new RectangleGeometry(panel));
        var title = Label("RASTREAMENTO DA EDIÇÃO", font, Brushes.White, true); title.MaxTextWidth = Math.Max(1, width - padding * 2);
        dc.DrawText(title, new Point(panel.X + padding, panel.Y + padding)); double cursor = panel.Y + padding + title.Height + padding;
        foreach (var row in rows) { dc.DrawText(row, new Point(panel.X + padding, cursor)); cursor += row.Height + padding; }
        dc.Pop(); dc.Pop();
    }
}

internal static class ImageFiles
{
    public const long MaxArchiveBytes = 256L * 1024 * 1024;
    public static void CheckDimensions(int width, int height) { if (width < 1 || height < 1 || width > 8192 || height > 8192 || (long)width * height > 16777216) throw new InvalidOperationException("Use dimensões de 1 a 8192 px e até 16 megapixels. Reduza imagens maiores antes de importar."); }
    public static BitmapSource Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, false);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0]; CheckDimensions(frame.PixelWidth, frame.PixelHeight); frame.Freeze(); return frame;
    }
    public static byte[] Png(BitmapSource image) { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); using var stream = new MemoryStream(); encoder.Save(stream); return stream.ToArray(); }
    public static void AtomicWrite(string path, Action<Stream> write)
    {
        string full = Path.GetFullPath(path); Directory.CreateDirectory(Path.GetDirectoryName(full)!); string temporary = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write)) { write(stream); stream.Flush(true); } File.Move(temporary, full, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public static void Save(string path, ImageDocument document)
    {
        Validate(document);
        AtomicWrite(path, output => WriteProject(output, document));
    }
    public static byte[] ProjectBytes(ImageDocument document)
    {
        Validate(document);
        using var output = new MemoryStream(); WriteProject(output, document); return output.ToArray();
    }
    private static void WriteProject(Stream output, ImageDocument document)
    {
            using var archive = new ZipArchive(output, ZipArchiveMode.Create, true);
            using (var stream = archive.CreateEntry("manifest.json").Open()) JsonSerializer.Serialize(stream, document);
            foreach (string key in ReferencedAssets(document)) { using var stream = archive.CreateEntry($"assets/{key}.png", CompressionLevel.Fastest).Open(); stream.Write(document.Assets[key]); }
    }
    public static void PruneAssets(ImageDocument document)
    { var used = ReferencedAssets(document).ToHashSet(); foreach (string key in document.Assets.Keys.Where(key => !used.Contains(key)).ToArray()) document.Assets.Remove(key); }
    private static IEnumerable<string> ReferencedAssets(ImageDocument document) => document.Items.Where(i => i.Asset != null).Select(i => i.Asset!).Concat(document.BaseAsset == null ? [] : new[] { document.BaseAsset }).Distinct();
    public static ImageDocument Load(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        if (archive.Entries.Count > 10002 || archive.Entries.Sum(e => e.Length) > MaxArchiveBytes) throw new InvalidDataException("Projeto excede o limite de 256 MiB descompactados.");
        var manifest = archive.GetEntry("manifest.json") ?? throw new InvalidDataException("Manifesto não encontrado.");
        if (manifest.Length > 32 * 1024 * 1024) throw new InvalidDataException("Manifesto muito grande.");
        ImageDocument document; using (var stream = manifest.Open()) document = JsonSerializer.Deserialize<ImageDocument>(stream) ?? throw new InvalidDataException("Projeto vazio.");
        if (document.Items == null || document.Steps == null || document.Items.Any(i => i == null)) throw new InvalidDataException("Coleções inválidas.");
        foreach (string key in ReferencedAssets(document))
        {
            if (key.Length != 64 || !key.All(Uri.IsHexDigit)) throw new InvalidDataException("Identificador de imagem inválido.");
            var entry = archive.GetEntry($"assets/{key}.png") ?? throw new InvalidDataException("Imagem do projeto ausente.");
            using var stream = entry.Open(); using var bytes = new MemoryStream(); stream.CopyTo(bytes); var data = bytes.ToArray();
            if (Convert.ToHexString(SHA256.HashData(data)) != key) throw new InvalidDataException("Imagem do projeto está corrompida.");
            _ = Decode(data); document.Assets[key] = data;
        }
        Validate(document); return document;
    }
    public static void Validate(ImageDocument document)
    {
        if (document.Version != 1) throw new InvalidDataException("Versão do projeto não suportada.");
        if (!Guid.TryParseExact(document.Id, "N", out _)) throw new InvalidDataException("Identidade do documento inválida.");
        CheckDimensions(document.Width, document.Height);
        if (document.Items == null || document.Steps == null || document.Items.Count > 10000 || document.Steps.Count > 1000) throw new InvalidDataException("Quantidade de objetos ou passos inválida.");
        if (document.Items.Any(i => i == null) || document.Steps.Any(s => s == null)) throw new InvalidDataException("Objeto vazio no projeto.");
        if (document.Items.Select(i => i.Id).Distinct().Count() != document.Items.Count || document.Steps.Select(s => s.Id).Distinct().Count() != document.Steps.Count) throw new InvalidDataException("IDs duplicados no projeto.");
        if (document.Steps.Select(s => s.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count() != document.Steps.Count) throw new InvalidDataException("Códigos de passo duplicados.");
        foreach (var step in document.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.Id) || string.IsNullOrWhiteSpace(step.Code) || step.Code.Length > 32 || string.IsNullOrWhiteSpace(step.Name) || step.Name.Length > 80 || step.Description == null || step.Description.Length > 240) throw new InvalidDataException("Passo inválido.");
            _ = ImageRenderer.Brush(step.Color);
        }
        long points = 0;
        foreach (var item in document.Items)
        {
            if (string.IsNullOrWhiteSpace(item.Id) || item.Kind is not ("Pen" or "Eraser" or "Rectangle" or "Text" or "Image") || item.Points == null || item.Text == null || item.Text.Length > 100000) throw new InvalidDataException("Objeto inválido.");
            double[] numbers = [item.X, item.Y, item.Width, item.Height, item.Rotation, item.StrokeWidth, item.FontSize, item.Opacity, item.ObjectOpacity, item.BorderOpacity];
            if (numbers.Any(v => !double.IsFinite(v) || Math.Abs(v) > 1000000) || item.Width < 0 || item.Height < 0 || item.StrokeWidth < 1 || item.StrokeWidth > 20 || item.FontSize < 10 || item.FontSize > 200 || item.Opacity < 0 || item.Opacity > 1 || item.ObjectOpacity < 0 || item.ObjectOpacity > 1 || item.BorderOpacity < 0 || item.BorderOpacity > 1) throw new InvalidDataException("Geometria inválida.");
            points += item.Points.Count;
            if (points > 1000000 || item.Points.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y) || Math.Abs(p.X) > 1000000 || Math.Abs(p.Y) > 1000000)) throw new InvalidDataException("Traço inválido ou muito grande.");
            if (item.StepId != null && !document.Steps.Any(s => s.Id == item.StepId)) throw new InvalidDataException("Vínculo de passo inválido.");
            if (item.Kind == "Image" && item.Asset == null) throw new InvalidDataException("Camada sem imagem.");
            _ = ImageRenderer.Brush(item.Color); _ = ImageRenderer.Brush(item.Fill); if (item.TextColor != null) _ = ImageRenderer.Brush(item.TextColor);
        }
        foreach (var asset in ReferencedAssets(document)) if (!document.Assets.ContainsKey(asset)) throw new InvalidDataException("Imagem ausente.");
        if (ReferencedAssets(document).Sum(key => (long)document.Assets[key].Length) > MaxArchiveBytes) throw new InvalidDataException("Imagens excedem 256 MiB.");
    }
}

internal static class DesktopImageCapture
{
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sx, int sy, uint operation);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    public static (BitmapSource Image, Rect Bounds) Take()
    {
        int x = GetSystemMetrics(76), y = GetSystemMetrics(77), width = GetSystemMetrics(78), height = GetSystemMetrics(79); ImageFiles.CheckDimensions(width, height);
        IntPtr screen = GetDC(IntPtr.Zero), memory = IntPtr.Zero, bitmap = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            if (screen == IntPtr.Zero) throw new IOException("Tela indisponível para captura.");
            memory = CreateCompatibleDC(screen); bitmap = CreateCompatibleBitmap(screen, width, height);
            if (memory == IntPtr.Zero || bitmap == IntPtr.Zero) throw new IOException("Não foi possível preparar a captura.");
            old = SelectObject(memory, bitmap);
            if (!BitBlt(memory, 0, 0, width, height, screen, x, y, 0x40CC0020)) throw new IOException("Não foi possível capturar a tela. Use Win+Shift+S e cole no editor.");
            var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); image.Freeze(); return (image, new Rect(x, y, width, height));
        }
        finally { if (old != IntPtr.Zero) SelectObject(memory, old); if (bitmap != IntPtr.Zero) DeleteObject(bitmap); if (memory != IntPtr.Zero) DeleteDC(memory); if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen); }
    }
}
internal sealed class CaptureRegionWindow : Window
{
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    private readonly BitmapSource _source;
    private readonly Canvas _overlay = new();
    private Point? _start;
    public BitmapSource? Result { get; private set; }
    public CaptureRegionWindow(BitmapSource source, Rect bounds)
    {
        _source = source; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = false; Background = Brushes.Black; Cursor = Cursors.Cross;
        var grid = new Grid(); grid.Children.Add(new Image { Source = source, Stretch = Stretch.Fill }); grid.Children.Add(_overlay);
        grid.Children.Add(new TextBlock { Text = "Arraste para capturar uma região · Enter: tela inteira · Esc: cancelar", Foreground = Brushes.White, Background = Brushes.Black, Padding = new Thickness(16), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false }); Content = grid;
        SourceInitialized += (_, _) => SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), (int)bounds.X, (int)bounds.Y, (int)bounds.Width, (int)bounds.Height, 0x0040);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) DialogResult = false; if (e.Key == Key.Enter) { Result = _source; DialogResult = true; } };
        grid.MouseLeftButtonDown += (_, e) => { _start = e.GetPosition(grid); grid.CaptureMouse(); };
        grid.MouseMove += (_, e) =>
        {
            if (_start == null) return; var rect = new Rect(_start.Value, e.GetPosition(grid)); _overlay.Children.Clear();
            var outline = new Rectangle { Width = rect.Width, Height = rect.Height, Stroke = Brushes.DeepSkyBlue, StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(35, 0, 120, 255)) }; Canvas.SetLeft(outline, rect.X); Canvas.SetTop(outline, rect.Y); _overlay.Children.Add(outline);
        };
        grid.MouseLeftButtonUp += (_, e) =>
        {
            if (_start == null) return; grid.ReleaseMouseCapture(); var rect = new Rect(_start.Value, e.GetPosition(grid)); _start = null;
            int x = Math.Clamp((int)(rect.X * source.PixelWidth / grid.ActualWidth), 0, source.PixelWidth - 1), y = Math.Clamp((int)(rect.Y * source.PixelHeight / grid.ActualHeight), 0, source.PixelHeight - 1);
            int w = Math.Clamp((int)(rect.Width * source.PixelWidth / grid.ActualWidth), 1, source.PixelWidth - x), h = Math.Clamp((int)(rect.Height * source.PixelHeight / grid.ActualHeight), 1, source.PixelHeight - y);
            if (w < 2 || h < 2) return; Result = new CroppedBitmap(source, new Int32Rect(x, y, w, h)); Result.Freeze(); DialogResult = true;
        };
    }
}
internal sealed class ImageStep
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Color { get; set; } = "#0EA5E9";
    [JsonIgnore] public string Label => $"{Code} · {Name}";
    public ImageStep Clone() => (ImageStep)MemberwiseClone();
}
internal sealed class ImageHistory
{
    private readonly List<ImageDocument> _states = [];
    private int _index;
    public bool CanUndo => _index > 0;
    public bool CanRedo => _index < _states.Count - 1;
    public void Reset(ImageDocument document) { _states.Clear(); _states.Add(document.Clone()); _index = 0; }
    public void Push(ImageDocument document)
    {
        _states.RemoveRange(_index + 1, _states.Count - _index - 1); _states.Add(document.Clone());
        if (_states.Count > 50) _states.RemoveAt(0);
        // Bitmap bytes are immutable and shared across snapshots.
        while (_states.Count > 2 && EstimatedBytes() > 256L * 1024 * 1024) _states.RemoveAt(0);
        _index = _states.Count - 1;
    }
    private long EstimatedBytes() => _states.SelectMany(s => s.Assets.Values).Distinct().Sum(b => (long)b.Length) + _states.Sum(s => s.Items.Sum(i => 256L + i.Points.Count * 16L));
    public ImageDocument? Undo() => CanUndo ? _states[--_index].Clone() : null;
    public ImageDocument? Redo() => CanRedo ? _states[++_index].Clone() : null;
}
