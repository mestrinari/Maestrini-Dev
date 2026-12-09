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
    internal ImageEditorSession Session { get; private set; } = new();
    private ImageDocument _document { get => Session.Document; set => Session.Document = value; }
    private ImageHistory _history => Session.History;
    private readonly ImageBitmapCache _bitmaps = new();
    private readonly DispatcherTimer _draftTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly ImagePreviewQueue _gesturePreview;
    private readonly CancellationTokenSource _exportOnClose = new();
    private string? _path { get => Session.Path; set => Session.Path = value; }
    private string? _selected { get => Session.SelectedId; set => Session.SelectedId = value; }
    private string? _savedRevision { get => Session.SavedRevision; set => Session.SavedRevision = value; }
    private string? _activeStep { get => Session.ActiveStepId; set => Session.ActiveStepId = value; }
    private string _tool { get => Session.Tool; set => Session.Tool = value; }
    private string _gesture = "";
    private Point _start, _panelStart;
    private ImageDocument? _gestureSnapshot;
    private string? _selectionBeforeGesture;
    private ImageDocument? _beforeGesture
    {
        get => _gestureSnapshot;
        set
        {
            if (value != null)
            {
                Session.BeginGesture(this, CancelGesture);
                _selectionBeforeGesture = _selected;
            }
            _gestureSnapshot = value;
            if (value == null)
            {
                _selectionBeforeGesture = null;
                Session.EndGesture(this);
            }
        }
    }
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

    internal void AttachSession(ImageEditorSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (ReferenceEquals(Session, session))
        {
            Refresh();
            Fit();
            return;
        }
        if (_beforeGesture != null) CancelGesture();
        Session.Changed -= Session_Changed;
        Session = session;
        Session.Changed += Session_Changed;
        _bitmaps.Clear();
        _crop = null;
        LoadProperties();
        Refresh();
        Fit();
    }

    public Page1Window()
    {
        _gesturePreview = new(Dispatcher, PaintGesturePreview);
        InitializeComponent();
        ImageEditorMenu.Attach(this, this);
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
        _draftTimer.Tick += (_, _) => SaveDraft();
        Session.Changed += Session_Changed;
        _ready = true;
        Loaded += (_, _) => { Refresh(); Fit(); };
        Closed += (_, _) =>
        {
            _closed = true;
            _exportOnClose.Cancel();
            _exportOnClose.Dispose();
            _gesturePreview.Dispose();
            Session.Changed -= Session_Changed;
            _draftTimer.Stop();
            Session.Drafts.FinishPendingWrites();
            _bitmaps.Clear();
        };
    }

    private void Session_Changed(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => Session_Changed(sender, e));
            return;
        }
        if (ReferenceEquals(sender, this) || !_ready || _closed) return;
        foreach (var button in ToolsPanel.Children.OfType<ToggleButton>())
            button.IsChecked = button.Tag?.ToString() == _tool;
        Surface.Cursor = _tool == "Select" ? Cursors.Arrow : Cursors.Cross;
        if (ActiveStep == null) _activeStep = null;
        LoadProperties();
        var redrawContent = e is not ImageEditorSession.ViewChanged;
        Refresh(redrawContent: redrawContent);
        if (redrawContent && Dirty) { _draftTimer.Stop(); _draftTimer.Start(); }
    }

    private void Error(Exception error) { ErrorText.Text = error.Message; ErrorText.Visibility = Visibility.Visible; }
    private void ClearError() => ErrorText.Visibility = Visibility.Collapsed;
    private void Guard(Action action, bool cancelGestureOnError = false)
    {
        try { ClearError(); action(); }
        catch (Exception error)
        {
            if (cancelGestureOnError && _beforeGesture != null)
                CancelGesture();
            Error(error);
        }
    }
    internal async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready || _capturing) return;
        var action = (sender as FrameworkElement)?.Tag?.ToString() ?? "";
        try
        {
            ClearError();
            if (action == "capture") { await Capture(); return; }
            Session.CancelPendingGesture();
            if (action.StartsWith("rotate:")) { Rotate(double.Parse(action[7..], CultureInfo.InvariantCulture)); return; }
            switch (action)
            {
                case "new": if (CanReplace()) { _document = new(); _path = null; ResetSession(); } break;
                case "open": OpenProject(); break;
                case "import": ImportFiles(); break;
                case "paste": Paste(); break;
                case "save": SaveProject(false); break;
                case "saveAs": SaveProject(true); break;
                case "export": await Export(); break;
                case "recover": RecoverDraft(); break;
                case "confirm": Result = new(ImageFiles.Png(ImageRenderer.Render(_document, Bitmap, _document.IncludeOverlay)), ImageFiles.ProjectBytes(_document)); DocumentConfirmed?.Invoke(this, Result); StatusText.Text = "Resultado disponível em memória; o projeto permanece aberto."; break;
                case "undo": Restore(_history.Undo()); break;
                case "redo": Restore(_history.Redo()); break;
                case "copyImage": Clipboard.SetImage(ImageRenderer.Render(_document, Bitmap, _document.IncludeOverlay)); break;
                case "deleteUnlocked":
                    if (_document.Items.RemoveAll(item => !item.Locked) > 0)
                    {
                        if (Selected == null) _selected = null;
                        Commit();
                    }
                    break;
                case "delete": if (Selected != null) { _document.Items.Remove(Selected); _selected = null; Commit(); } break;
                case "clear": if (_document.Items.Count > 0) { _document.Items.Clear(); _selected = null; Commit(); } break;
                case "front": Reorder(true); break;
                case "back": Reorder(false); break;
                case "toggleLock": ToggleLockSelected(); break;
                case "properties": ApplyProperties(); break;
                case "resizeCanvas": ResizeCanvas(); break;
                case "crop": ApplyCrop(); break;
                case "cancel": _crop = null; Refresh(redrawContent: false); break;
                case "zoomIn": SetZoom(_zoom + .1); break;
                case "zoomOut": SetZoom(_zoom - .1); break;
                case "fit": Fit(); break;
                case "stepAdd": SaveStep(false); break;
                case "stepUpdate": SaveStep(true); break;
                case "stepOff": _activeStep = null; Refresh(redrawContent: false); break;
            }
        }
        catch (OperationCanceledException) when (_closed) { }
        catch (Exception error) { if (!_closed) Error(error); }
    }
    private void Commit()
    {
        Session.Commit();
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
    private void Refresh(bool lists = true, bool redrawContent = true)
    {
        if (!_ready) return;
        if (redrawContent)
            _gesturePreview.Cancel();
        _sync = true;
        try
        {
            Surface.Width = _document.Width; Surface.Height = _document.Height;
            if (redrawContent || PreviewImage.Source is null)
            {
                _bitmaps.RetainAssets(_document.Assets);
                double previewScale = Math.Min(1, Math.Min(1600d / _document.Width, 1200d / _document.Height));
                PreviewImage.Source = ImageRenderer.Render(_document, Bitmap, PreviewOverlay.IsChecked == true, previewScale);
            }
            EmptyHint.Visibility = _document.Items.Count == 0 && _document.BaseAsset == null ? Visibility.Visible : Visibility.Collapsed;
            if (lists)
            {
                CanvasW.Text = _document.Width.ToString(); CanvasH.Text = _document.Height.ToString();
                ItemsList.ItemsSource = _document.Items.AsEnumerable().Reverse().ToList(); ItemsList.SelectedItem = Selected;
                var itemsByStep = _document.TrackedItemsByStep();
                StepsList.ItemsSource = _document.Steps.Select(s =>
                {
                    var count = itemsByStep[s.Id].Count();
                    var desc = string.IsNullOrWhiteSpace(s.Description) ? "Sem descrição" : s.Description;
                    return new Choice(s.Id, $"{s.Code} · {s.Name} — {desc}  ({count})");
                }).ToList();
                StepsList.SelectedItem = StepsList.Items.Cast<Choice>().FirstOrDefault(s => s.Id == _activeStep);
                if (ActiveStep is { } currentStep && !StepCode.IsKeyboardFocused && !StepName.IsKeyboardFocused && !StepDescription.IsKeyboardFocused && !StepColor.IsKeyboardFocused)
                {
                    StepCode.Text = currentStep.Code;
                    StepName.Text = currentStep.Name;
                    StepDescription.Text = currentStep.Description;
                    StepColor.Text = currentStep.Color;
                }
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
        Session.NotifyChanged(this, redrawContent);
        if (Session.LinkedSyncWarning is { } warning)
            StatusText.Text = warning;
    }
    private BitmapSource Bitmap(string key) => _bitmaps.Get(key, _document.Assets[key]);
    private string AddAsset(BitmapSource image)
    {
        var bytes = ImageFiles.Png(image); var key = Convert.ToHexString(SHA256.HashData(bytes));
        _document.Assets.TryAdd(key, bytes); return key;
    }
    internal string? CurrentProjectPath => _path;
    internal bool IsEmptySession => !Dirty && _document.Items.Count == 0 && _document.BaseAsset == null && string.IsNullOrEmpty(_path);

    public bool OpenImageFromPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            Error(new FileNotFoundException("Imagem não encontrada.", path));
            return false;
        }
        var opened = false;
        Guard(() =>
        {
            ImportFile(path);
            opened = true;
        });
        return opened;
    }

    public bool OpenProjectFromPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            Error(new FileNotFoundException("Projeto não encontrado.", path));
            return false;
        }
        var opened = false;
        Guard(() =>
        {
            LoadProject(path, false);
            opened = true;
        });
        return opened;
    }

    public void OpenCapturedBitmap(BitmapSource image, string label) => Guard(() => AddImage(image, label));

    private void ImportFiles()
    {
        var dialog = new OpenFileDialog { Title = "Adicionar imagens como camadas", Filter = "Imagens|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff", Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        foreach (var path in dialog.FileNames) ImportFile(path);
    }
    private void ImportFile(string path)
    {
        AddImage(ImageFiles.DecodeFile(path), Path.GetFileName(path));
    }
    private void AddImage(BitmapSource image, string name)
    {
        ImageFiles.CheckDimensions(image.PixelWidth, image.PixelHeight);
        if (_document.Items.Count == 0 && _document.BaseAsset == null && !_history.CanUndo) { _document.Width = image.PixelWidth; _document.Height = image.PixelHeight; }
        double scale = Math.Min(1, Math.Min((double)_document.Width / image.PixelWidth, (double)_document.Height / image.PixelHeight));
        var item = new ImageItem { Kind = "Image", Name = name, Asset = AddAsset(image), Width = image.PixelWidth * scale, Height = image.PixelHeight * scale, StepId = _activeStep };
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
        if (!double.IsFinite(width)) return;
        width = Math.Clamp(width, 1, 120);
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
    public void SetFontFamily(string family)
    {
        if (!Fonts.SystemFontFamilies.Any(font => font.Source.Equals(family, StringComparison.OrdinalIgnoreCase))) return;
        Session.FontFamily = family;
        if (Selected is { Kind: "Text", Locked: false } item && item.FontFamily != family)
        {
            item.FontFamily = family;
            Commit();
        }
    }

    public void SetEraserWidth(double width)
    {
        if (!double.IsFinite(width)) return;
        width = Math.Clamp(width, 1, 300);
        Session.EraserWidth = width;
        if (Selected is { Kind: "Eraser", Locked: false } item && item.StrokeWidth != width)
        {
            item.StrokeWidth = width;
            Commit();
        }
    }

    public void SetEraserDensity(double density)
    {
        if (!double.IsFinite(density)) return;
        density = Math.Clamp(density, 0, 1);
        Session.EraserDensity = density;
        if (Selected is { Kind: "Eraser", Locked: false } item && item.EraserDensity != density)
        {
            item.EraserDensity = density;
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
        Session.CancelPendingGesture();
        _tool = tool; _crop = null;
        foreach (var button in ToolsPanel.Children.OfType<ToggleButton>()) button.IsChecked = button.Tag.ToString() == tool;
        Surface.Cursor = tool == "Select" ? Cursors.Arrow : Cursors.Cross;
        if (_ready) { DrawAdorners(); Session.NotifyChanged(this, redrawContent: false); }
    }
    private Point Position(MouseEventArgs e)
    {
        var p = e.GetPosition(Surface); // WPF inverts zoom, DPI and the parent PiP transform.
        return new Point(Math.Clamp(p.X, 0, _document.Width), Math.Clamp(p.Y, 0, _document.Height));
    }
    internal ImageItem NewItem(string kind, Point p)
    {
        _ = ImageRenderer.Brush(ColorInput.Text); _ = ImageRenderer.Brush(FillInput.Text);
        return new ImageItem { Kind = kind, X = p.X, Y = p.Y, Color = ActiveStep?.Color ?? ColorInput.Text, Fill = FillInput.Text, Opacity = OpacitySlider.Value, ObjectOpacity = ObjectOpacitySlider.Value, BorderOpacity = BorderOpacitySlider.Value, TextColor = TextColorInput.Text, StrokeWidth = kind == "Eraser" ? Session.EraserWidth : StrokeSlider.Value, FontFamily = Session.FontFamily, EraserDensity = Session.EraserDensity, FontSize = FontSlider.Value, Bold = BoldInput.IsChecked == true, Text = TextEditorInput.Text, StepId = _activeStep };
    }
    internal void Surface_Down(object sender, MouseButtonEventArgs e)
    {
        if (_capturing) return;
        Guard(() =>
        {
            Session.CancelPendingGesture();
            _start = Position(e); _beforeGesture = _document.Clone(); _original = null; _gesture = "";
            if (_tool == "Select")
            {
                if (Selected is { Kind: "Rectangle" or "Image" or "Text" or "Line" or "Circle" or "Triangle" } selected && !selected.Locked && HitHandle(selected, _start) is int h && h >= 0) { _handle = h; _original = selected.Clone(); _gesture = h == 8 ? "rotate" : "resize"; }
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
            if (_gesture.Length == 0)
                _beforeGesture = null;
            else if (!Surface.CaptureMouse())
            {
                CancelGesture();
                e.Handled = true;
                return;
            }
            Refresh(); e.Handled = true;
        }, cancelGestureOnError: true);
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
            var position = Position(e);
            if (_gesture == "crop")
            {
                _crop = new Rect(_start, position);
                _gesturePreview.Request(redrawContent: false);
            }
            else if (Selected is { } item)
            {
                ImageGeometry.ApplyItemGesture(item, _original, _gesture, _handle, _start, position,
                    Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                _gesturePreview.Request(redrawContent: true);
            }
        }, cancelGestureOnError: true);
    }

    private void PaintGesturePreview(bool redrawContent)
    {
        if (_closed || _beforeGesture is null)
            return;

        Guard(() =>
        {
            if (redrawContent)
                Refresh(false);
            else
                DrawAdorners();
        }, cancelGestureOnError: true);
    }

    internal void Surface_Up(object sender, MouseButtonEventArgs e)
    {
        if (_beforeGesture == null) return;
        Guard(() => FinishGesture(Position(e), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)),
            cancelGestureOnError: true);
    }

    internal void FinishGesture(Point position, bool snapRotation)
    {
        if (_beforeGesture is null)
            return;

        bool changed = false;
        bool crop = _gesture == "crop";
        if (crop)
        {
            var bounds = new Rect(_start, position);
            _crop = bounds.Width >= 50 && bounds.Height >= 50 ? bounds : null;
        }
        else if (Selected is { } item)
        {
            ImageGeometry.ApplyItemGesture(item, _original, _gesture, _handle, _start, position, snapRotation);
            if (_gesture == "draw" && !ImageGeometry.IsCompletedDrawing(item))
            {
                CancelGesture();
                return;
            }

            changed = _gesture == "draw" || ImageGeometry.FinishTransform(item, _original);
        }
        else
        {
            CancelGesture();
            return;
        }

        _beforeGesture = null;
        _original = null;
        _gesture = "";
        if (Surface.IsMouseCaptured)
            Surface.ReleaseMouseCapture();

        if (changed)
            Commit();
        else
            Refresh();

        if (!crop)
            LoadProperties();
    }

    private void CancelGesture()
    {
        if (_beforeGesture is { } before)
        {
            _document = before;
            _selected = _selectionBeforeGesture;
        }

        _beforeGesture = null;
        _original = null;
        _gesture = "";
        _crop = null;
        if (Surface.IsMouseCaptured)
            Surface.ReleaseMouseCapture();
        LoadProperties();
        Refresh();
    }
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
        if (selected.Kind is not ("Rectangle" or "Text" or "Image" or "Line" or "Circle" or "Triangle")) return;
        var handles = ImageGeometry.Handles(selected, 28 / _zoom);
        Adorners.Children.Add(new Line { X1 = handles[1].X, Y1 = handles[1].Y, X2 = handles[8].X, Y2 = handles[8].Y, Stroke = Brushes.HotPink, StrokeThickness = 1 / _zoom });
        foreach (var p in handles) { double size = 9 / _zoom; var dot = new Ellipse { Width = size, Height = size, Fill = Brushes.White, Stroke = Brushes.DeepPink, StrokeThickness = 1.5 / _zoom }; Canvas.SetLeft(dot, p.X - size / 2); Canvas.SetTop(dot, p.Y - size / 2); Adorners.Children.Add(dot); }
    }
    private void Outline(Rect rect, string color, double rotation = 0)
    {
        var outline = new Rectangle { Width = Math.Max(1, rect.Width), Height = Math.Max(1, rect.Height), Stroke = ImageRenderer.Brush(color), StrokeThickness = 1.5 / _zoom, StrokeDashArray = [4, 3], RenderTransform = new RotateTransform(rotation, rect.Width / 2, rect.Height / 2) };
        Canvas.SetLeft(outline, rect.X); Canvas.SetTop(outline, rect.Y); Adorners.Children.Add(outline);
    }
    internal void Items_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_sync || !_ready) return;
        var selectedId = (ItemsList.SelectedItem as ImageItem)?.Id;
        Session.CancelPendingGesture();
        _selected = selectedId;
        SetTool("Select");
        LoadProperties();
        Refresh(lists: false, redrawContent: false);
    }
    private void LoadProperties()
    {
        if (Selected is not { } item) return;
        ColorInput.Text = item.Color; FillInput.Text = item.Fill; StrokeSlider.Value = item.StrokeWidth; OpacitySlider.Value = item.Opacity; ObjectOpacitySlider.Value = item.ObjectOpacity; BorderOpacitySlider.Value = item.BorderOpacity; TextColorInput.Text = item.TextColor ?? item.Color;
        TextEditorInput.Text = item.Text; FontSlider.Value = item.FontSize; BoldInput.IsChecked = item.Bold; RotationInput.Text = item.Rotation.ToString("0.##", CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(item.StepId) && _document.Steps.FirstOrDefault(s => s.Id == item.StepId) is { } linkedStep)
        {
            _activeStep = linkedStep.Id;
            StepCode.Text = linkedStep.Code;
            StepName.Text = linkedStep.Name;
            StepDescription.Text = linkedStep.Description;
            StepColor.Text = linkedStep.Color;
        }
    }
    private void ApplyProperties()
    {
        _ = ImageRenderer.Brush(ColorInput.Text); _ = ImageRenderer.Brush(FillInput.Text); _ = ImageRenderer.Brush(TextColorInput.Text);
        if (Selected is not { } item) { StatusText.Text = "Propriedades prontas para o próximo objeto."; return; }
        if (!double.TryParse(RotationInput.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var rotation) || !double.IsFinite(rotation)) throw new InvalidOperationException("Informe uma rotação válida.");
        item.Color = ColorInput.Text; item.Fill = FillInput.Text; item.Opacity = OpacitySlider.Value; item.ObjectOpacity = ObjectOpacitySlider.Value; item.BorderOpacity = BorderOpacitySlider.Value; item.TextColor = TextColorInput.Text; if (item.Kind != "Eraser") item.StrokeWidth = StrokeSlider.Value; item.Text = TextEditorInput.Text; item.FontSize = FontSlider.Value; item.Bold = BoldInput.IsChecked == true;
        if (item.Kind is "Text" or "Rectangle" or "Image" or "Line" or "Circle" or "Triangle") item.Rotation = (rotation % 360 + 360) % 360;
        Commit();
    }
    private void Reorder(bool front) { if (Selected is not { } item) return; _document.Items.Remove(item); _document.Items.Insert(front ? _document.Items.Count : 0, item); Commit(); }
    private void Rotate(double angle) { if (Selected is not { Kind: "Text" or "Rectangle" or "Image" or "Line" or "Circle" or "Triangle" } item) return; item.Rotation = (angle % 360 + 360) % 360; Commit(); LoadProperties(); }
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
        Refresh(lists: false, redrawContent: false);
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
        if (ctrl) action = e.Key switch { Key.Z => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? "redo" : "undo", Key.Y => "redo", Key.V => "paste", Key.C => "copyImage", Key.S => "save", Key.O => "open", _ => null };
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
        Session.Drafts.FinishBeforeProjectSave(path);
        ImageFiles.Save(path, _document); _path = path; _savedRevision = _document.Revision; Refresh(); return true;
    }
    private async Task Export()
    {
        var export = Session.PngExport;
        if (export.IsRunning)
        {
            StatusText.Text = "Já há uma exportação PNG em andamento.";
            return;
        }

        var dialog = new SaveFileDialog { Filter = "Imagem PNG|*.png", DefaultExt = ".png", FileName = "imagem-editada.png" };
        if (dialog.ShowDialog(this) != true || _closed) return;
        StatusText.Text = "Exportando PNG…";
        var written = await Session.PngExport.WriteAsync(dialog.FileName, _document, _exportOnClose.Token);
        if (!_closed)
            StatusText.Text = written ? "PNG exportado." : "Já há uma exportação PNG em andamento.";
    }

    private void SidebarSection_Loaded()
    {

    }

    private void RecoverDraft()
    {
        var directory = Session.Drafts.DirectoryPath;
        Directory.CreateDirectory(directory);
        var dialog = new OpenFileDialog { Title = "Recuperar documento local", InitialDirectory = directory, Filter = "Rascunho de imagem|*.maimage" };
        if (dialog.ShowDialog(this) == true) LoadProject(dialog.FileName, true);
    }
    private async void SaveDraft()
    {
        if (Session.HasPendingGesture || _capturing) return;
        _draftTimer.Stop();
        if (!Dirty) return;

        var session = Session;
        var revision = _document.Revision;
        try { await session.Drafts.SaveAsync(_document); }
        catch (Exception error)
        {
            if (!_closed && ReferenceEquals(Session, session) && _document.Revision == revision && Dirty)
                Error(new IOException("Não foi possível salvar o rascunho: " + error.Message, error));
        }
    }
    private void Window_Closing(object? sender, CancelEventArgs e) { if (!_ready) return; try { Session.CancelPendingGesture(); if (!CanReplace()) e.Cancel = true; } catch (Exception error) { Error(error); e.Cancel = true; } }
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
