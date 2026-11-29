using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace MaestriniDev.Windows;

public partial class FloatingCanvasWindow : Window, IImageEditorHost
{
    private Page1Window? _linkedEditor;

    // Estado autônomo do documento quando não há Page1Window
    private ImageEditorSession _session = new();
    internal ImageEditorSession Session => _session;
    private ImageDocument _document { get => _session.Document; set => _session.Document = value; }
    private ImageHistory _history => _session.History;
    private readonly Dictionary<string, BitmapSource> _bitmaps = [];
    private readonly System.Windows.Threading.DispatcherTimer _draftTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly ImagePreviewQueue _gesturePreview;
    private readonly CancellationTokenSource _exportOnClose = new();
    private readonly string _draftDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "ImageEditor", "Drafts");
    private string? _path { get => _session.Path; set => _session.Path = value; }
    private string? _selected { get => _session.SelectedId; set => _session.SelectedId = value; }
    private string _tool { get => _session.Tool; set => _session.Tool = value; }
    private string _gesture = "";
    private Point _start;
    private ImageDocument? _gestureSnapshot;
    private string? _selectionBeforeGesture;
    private ImageDocument? _beforeGesture
    {
        get => _gestureSnapshot;
        set
        {
            if (value != null)
            {
                _session.BeginGesture(this, CancelGesture);
                _selectionBeforeGesture = _selected;
            }
            _gestureSnapshot = value;
            if (value == null)
            {
                _selectionBeforeGesture = null;
                _session.EndGesture(this);
            }
        }
    }
    private ImageItem? _original;
    private Rect? _crop;
    private int _handle;
    private bool _ready, _capturing, _closed, _syncingSteps;
    private double _zoom = 0.5;
    private sealed record StepChoice(string? Id, string Label, string Color)
    {
        public override string ToString() => Label;
    }
    private ImageStep? ActiveStep => _document.Steps.FirstOrDefault(s => s.Id == _session.ActiveStepId);

    // Propriedades padrão de estilo para novos itens ou modificações
    private string _currentColor = "#0EA5E9";
    private string _currentFill = "transparent";
    private string? _currentTextColor;
    private double _currentStrokeWidth = 3;
    private double _currentFillOpacity = 0.15;
    private double _currentFontSize = 36;
    private bool _currentBold = true;
    private string _currentText = "Texto";

    private ScrollViewer Viewport => CanvasSection.ViewportControl;
    private Grid Surface => CanvasSection.SurfaceControl;
    private ScaleTransform ZoomTransform => CanvasSection.ZoomTransformControl;
    private Image PreviewImage => CanvasSection.PreviewImageControl;
    private Canvas Adorners => CanvasSection.AdornersControl;
    private Border EmptyHint => CanvasSection.EmptyHintControl;
    private StackPanel CropActions => CanvasSection.CropActionsControl;

    private ImageItem? Selected => _document.Items.FirstOrDefault(i => i.Id == _selected);

    public FloatingCanvasWindow()
    {
        _gesturePreview = new(Dispatcher, PaintGesturePreview);
        InitializeComponent();
        ImageEditorMenu.Attach(this, this);
        _history.Reset(_document);
        _draftTimer.Tick += (_, _) => SaveDraft();
        _session.Changed += Session_Changed;
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            _closed = true;
            _exportOnClose.Cancel();
            _exportOnClose.Dispose();
            _gesturePreview.Dispose();
            _draftTimer.Stop();
            _session.Changed -= Session_Changed;
            if (_linkedEditor != null) _linkedEditor.Closed -= LinkedEditor_Closed;
            _bitmaps.Clear();
        };
        _ready = true;
        Loaded += FloatingCanvasWindow_Loaded;
    }

    public Page1Window? GetEditor() => _linkedEditor;

    private void FloatingCanvasWindow_Loaded(object sender, RoutedEventArgs e)
    {
        AttachToEditor();
        Refresh();
        Fit();
    }

    public void AttachToEditor(Page1Window? editor = null)
    {
        var target = editor ?? Application.Current.Windows.OfType<Page1Window>().FirstOrDefault();
        if (target == null || ReferenceEquals(target, _linkedEditor)) return;
        // Never replace a standalone document implicitly.
        if (_session.Dirty || _document.Items.Count > 0 || _path != null) return;
        if (_beforeGesture != null) CancelGesture();
        if (_linkedEditor != null) _linkedEditor.Closed -= LinkedEditor_Closed;
        _session.Changed -= Session_Changed;
        _linkedEditor = target;
        _session = target.Session;
        _session.Changed += Session_Changed;
        target.Closed += LinkedEditor_Closed;
        _bitmaps.Clear();
        UpdateSyncStatus();
        Refresh();
    }

    internal void AttachSession(ImageEditorSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (ReferenceEquals(_session, session))
        {
            Refresh();
            Fit();
            return;
        }
        if (_beforeGesture != null) CancelGesture();
        if (_linkedEditor != null)
        {
            _linkedEditor.Closed -= LinkedEditor_Closed;
            _linkedEditor = null;
        }
        _session.Changed -= Session_Changed;
        _session = session;
        _session.Changed += Session_Changed;
        _bitmaps.Clear();
        _crop = null;
        UpdateSyncStatus();
        Refresh();
        Fit();
    }

    private void LinkedEditor_Closed(object? sender, EventArgs e)
    {
        if (_linkedEditor != null) _linkedEditor.Closed -= LinkedEditor_Closed;
        _linkedEditor = null;
        // Keep the document and its history when the other view closes.
        UpdateSyncStatus();
    }

    private void Session_Changed(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => Session_Changed(sender, e));
            return;
        }
        if (!ReferenceEquals(sender, this) && _ready && !_closed)
            Refresh(redrawContent: e is not ImageEditorSession.ViewChanged);
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_beforeGesture != null) CancelGesture();
        if (_linkedEditor != null || !_session.Dirty) return;
        var choice = MessageBox.Show(this, "Salvar o projeto editável antes de fechar?",
            "Alterações não salvas", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (choice == MessageBoxResult.Cancel) { e.Cancel = true; return; }
        if (choice != MessageBoxResult.Yes) return;
        try { e.Cancel = !SaveProject(); }
        catch (Exception error)
        {
            e.Cancel = true;
            MessageBox.Show(this, error.Message, "Não foi possível salvar", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void UpdateSyncStatus()
    {
        if (SyncStatusText != null)
        {
            SyncStatusText.Text = _linkedEditor != null
                ? "· Sincronizado com Editor"
                : "· Modo Autônomo Ativo";
            SyncStatusText.Foreground = _linkedEditor != null
                ? new SolidColorBrush(Color.FromRgb(140, 163, 191))
                : new SolidColorBrush(Color.FromRgb(56, 189, 248));
        }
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
        while (source != null)
        {
            if (source is ButtonBase)
                return true;

            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private void ToggleTopmost_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        PinButton.Content = Topmost ? "●" : "○";
    }

    private void FitZoom_Click(object sender, RoutedEventArgs e) => Fit();
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom + 0.1);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom - 0.1);
    private void ResetZoom_Click(object sender, RoutedEventArgs e) => SetZoom(1.0);
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    #region Implementação de IImageEditorHost

    public void SelectTool(string tool)
    {
        if (_linkedEditor != null) _linkedEditor.SelectTool(tool);
        SetTool(tool);
    }

    public void ExecuteAction(string action)
    {
        _session.CancelPendingGesture();
        var editor = GetEditor();
        if (editor != null && action is not ("crop" or "cancel" or "fit"))
        {
            editor.ExecuteAction(action);
            return;
        }

        HandleAutonomousAction(action);
    }

    public async Task TriggerCapture()
    {
        var editor = GetEditor();
        if (editor != null)
        {
            await editor.TriggerCapture();
            return;
        }

        await CaptureScreen();
    }

    public void SetStrokeWidth(double width)
    {
        if (!double.IsFinite(width)) return;
        width = Math.Clamp(width, 1, 120);
        var editor = GetEditor();
        if (editor != null) { editor.SetStrokeWidth(width); return; }

        _currentStrokeWidth = width;
        if (Selected != null)
        {
            Selected.StrokeWidth = width;
            Commit();
        }
    }

    public void SetFillOpacity(double opacity)
    {
        var editor = GetEditor();
        if (editor != null) { editor.SetFillOpacity(opacity); return; }

        _currentFillOpacity = Math.Clamp(opacity, 0.0, 1.0);
        if (Selected != null)
        {
            Selected.Opacity = _currentFillOpacity;
            Commit();
        }
    }

    public void SetItemText(string text)
    {
        var editor = GetEditor();
        if (editor != null) { editor.SetItemText(text); return; }

        _currentText = text;
        if (Selected != null && Selected.Kind == "Text")
        {
            Selected.Text = text;
            Commit();
        }
    }

    public void SetPrimaryColor(string hex)
    {
        var editor = GetEditor();
        if (editor != null) { editor.SetPrimaryColor(hex); return; }

        _currentColor = hex;
        if (Selected != null)
        {
            Selected.Color = hex;
            Commit();
        }
    }

    public void SetFillColor(string hex)
    {
        var editor = GetEditor();
        if (editor != null) { editor.SetFillColor(hex); return; }

        _currentFill = hex;
        if (Selected != null)
        {
            Selected.Fill = hex;
            Commit();
        }
    }

    public void SetTextColor(string hex)
    {
        var editor = GetEditor();
        if (editor != null) { editor.SetTextColor(hex); return; }

        _currentTextColor = hex;
        if (Selected != null)
        {
            Selected.TextColor = hex;
            Commit();
        }
    }

    public void SetFontSize(double size)
    {
        var editor = GetEditor();
        if (editor != null) { editor.SetFontSize(size); return; }

        _currentFontSize = size;
        if (Selected != null)
        {
            Selected.FontSize = size;
            Commit();
        }
    }

    public void SetFontFamily(string family)
    {
        if (GetEditor() is { } editor) { editor.SetFontFamily(family); return; }
        if (!Fonts.SystemFontFamilies.Any(font => font.Source.Equals(family, StringComparison.OrdinalIgnoreCase))) return;
        _session.FontFamily = family;
        if (Selected is { Kind: "Text", Locked: false } item && item.FontFamily != family)
        {
            item.FontFamily = family;
            Commit();
        }
    }

    public void SetEraserWidth(double width)
    {
        if (GetEditor() is { } editor) { editor.SetEraserWidth(width); return; }
        if (!double.IsFinite(width)) return;
        width = Math.Clamp(width, 1, 300);
        _session.EraserWidth = width;
        if (Selected is { Kind: "Eraser", Locked: false } item && item.StrokeWidth != width)
        {
            item.StrokeWidth = width;
            Commit();
        }
    }

    public void SetEraserDensity(double density)
    {
        if (GetEditor() is { } editor) { editor.SetEraserDensity(density); return; }
        if (!double.IsFinite(density)) return;
        density = Math.Clamp(density, 0, 1);
        _session.EraserDensity = density;
        if (Selected is { Kind: "Eraser", Locked: false } item && item.EraserDensity != density)
        {
            item.EraserDensity = density;
            Commit();
        }
    }

    public void ToggleBold()
    {
        var editor = GetEditor();
        if (editor != null) { editor.ToggleBold(); return; }

        _currentBold = !_currentBold;
        if (Selected != null)
        {
            Selected.Bold = _currentBold;
            Commit();
        }
    }

    public void ToggleLockSelected()
    {
        var editor = GetEditor();
        if (editor != null) { editor.ToggleLockSelected(); return; }

        if (Selected != null)
        {
            Selected.Locked = !Selected.Locked;
            Commit();
        }
    }

    #endregion

    #region Ações de Interface e Botões

    public void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton btn) return;
        var tool = btn.Tag?.ToString() ?? "Select";

        var editor = GetEditor();
        if (editor != null)
        {
            editor.SelectTool(tool);
            UpdateToolToggleState(tool);
            return;
        }

        SetTool(tool);
    }

    public async void Action_Click(object sender, RoutedEventArgs e)
    {
        var action = (sender as FrameworkElement)?.Tag?.ToString() ?? "";
        try
        {
            if (action == "capture") await TriggerCapture();
            else ExecuteAction(action);
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "Canvas Flutuante", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void UpdateToolToggleState(string tool)
    {
        foreach (var button in ToolsPanel.Children.OfType<ToggleButton>())
            button.IsChecked = button.Tag?.ToString() == tool;
    }

    private void SetTool(string tool)
    {
        _session.CancelPendingGesture();
        _tool = tool;
        _crop = null;
        UpdateToolToggleState(tool);
        Surface.Cursor = tool == "Select" ? Cursors.Arrow : Cursors.Cross;
        if (_ready) { DrawAdorners(); _session.NotifyChanged(this, redrawContent: false); }
    }

    private async void HandleAutonomousAction(string action)
    {
        try
        {
            if (_beforeGesture != null) CancelGesture();
            switch (action)
            {
                case "new":
                    if (!_session.Dirty || ConfirmReplace())
                    {
                        _document = new();
                        _path = null;
                        _history.Reset(_document);
                        _session.SavedRevision = _document.Revision;
                        _selected = null;
                        _crop = null;
                        _bitmaps.Clear();
                        _draftTimer.Stop();
                        Refresh();
                        Fit();
                    }
                    break;
                case "open": OpenProject(); break;
                case "paste": Paste(); break;
                case "import": ImportFiles(); break;
                case "save": SaveProject(); break;
                case "saveAs": SaveProject(true); break;
                case "export": await Export(); break;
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
                case "delete":
                    if (Selected != null)
                    {
                        _document.Items.Remove(Selected);
                        _selected = null;
                        Commit();
                    }
                    break;
                case "clear":
                    if (_document.Items.Count > 0)
                    {
                        _document.Items.Clear();
                        _selected = null;
                        Commit();
                    }
                    break;
                case "crop": ApplyCrop(); break;
                case "cancel": _crop = null; Refresh(redrawContent: false); break;
                case "toggleLock": ToggleLockSelected(); break;
                case "front": Reorder(true); break;
                case "back": Reorder(false); break;
                case "fit": Fit(); break;
            }
        }
        catch (OperationCanceledException) when (_closed) { }
        catch (Exception ex)
        {
            if (!_closed)
                MessageBox.Show(this, ex.Message, "Canvas Flutuante", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Reorder(bool front)
    {
        if (Selected is not { } item) return;
        _document.Items.Remove(item);
        _document.Items.Insert(front ? _document.Items.Count : 0, item);
        Commit();
    }

    #endregion

    #region Manipulação Autônoma do Canvas / Gestos do Mouse

    public void HandleSurfaceDown(MouseButtonEventArgs e)
    {

        if (_capturing) return;

        try
        {
            _session.CancelPendingGesture();
            _start = Position(e);
            _beforeGesture = _document.Clone();
            _original = null;
            _gesture = "";

            if (_tool == "Select")
            {
                if (Selected is { Kind: "Rectangle" or "Image" or "Text" or "Line" or "Circle" or "Triangle" } selected && !selected.Locked && HitHandle(selected, _start) is int h && h >= 0)
                {
                    _handle = h;
                    _original = selected.Clone();
                    _gesture = h == 8 ? "rotate" : "resize";
                }
                else
                {
                    _selected = _document.Items.LastOrDefault(i => ImageGeometry.Hit(i, _start, 6 / _zoom))?.Id;
                    if (Selected != null && !Selected.Locked)
                    {
                        _original = Selected.Clone();
                        _gesture = "move";
                    }
                }
            }
            else if (_tool == "Crop")
            {
                _gesture = "crop";
                _crop = new Rect(_start, _start);
            }
            else
            {
                var item = NewItem(_tool, _start);
                if (_tool == "Text")
                {
                    if (string.IsNullOrWhiteSpace(item.Text))
                    {
                        _beforeGesture = null;
                        return;
                    }
                    _document.Items.Add(item);
                    _selected = item.Id;
                    _beforeGesture = null;
                    Commit();
                    return;
                }
                if (_tool is "Pen" or "Eraser")
                    item.Points.Add(new ImagePoint(_start.X, _start.Y));

                _document.Items.Add(item);
                _selected = item.Id;
                _gesture = "draw";
            }

            if (_gesture.Length == 0)
                _beforeGesture = null;
            else if (!Surface.CaptureMouse())
            {
                CancelGesture();
                e.Handled = true;
                return;
            }

            Refresh();
            e.Handled = true;
        }
        catch (Exception error)
        {
            if (_beforeGesture != null) CancelGesture();
            StatusInfoText.Text = $"Não foi possível concluir a edição: {error.Message}";
        }
    }

    public void HandleSurfaceMove(MouseEventArgs e)
    {

        if (_beforeGesture == null || _gesture.Length == 0) return;

        try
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
        }
        catch (Exception error)
        {
            if (_beforeGesture != null) CancelGesture();
            StatusInfoText.Text = $"Não foi possível concluir a edição: {error.Message}";
        }
    }

    private void PaintGesturePreview(bool redrawContent)
    {
        if (_closed || _beforeGesture is null)
            return;

        try
        {
            if (redrawContent)
                Refresh();
            else
                DrawAdorners();
        }
        catch (Exception error)
        {
            if (_beforeGesture != null) CancelGesture();
            StatusInfoText.Text = $"Não foi possível concluir a edição: {error.Message}";
        }
    }

    public void HandleSurfaceUp(MouseButtonEventArgs e)
    {
        if (_beforeGesture == null) return;

        try
        {
            FinishGesture(Position(e), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        }
        catch (Exception error)
        {
            if (_beforeGesture != null) CancelGesture();
            StatusInfoText.Text = $"Não foi possível concluir a edição: {error.Message}";
        }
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
    }

    public void HandleSurfaceLostCapture(MouseEventArgs e)
    {
        if (_beforeGesture != null) CancelGesture();
    }

    public void HandleSurfaceDragOver(DragEventArgs e)
    {

        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    public void HandleSurfaceDrop(DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        try
        {
            foreach (var path in paths)
                ImportFile(path);
        }
        catch (Exception error)
        {
            StatusInfoText.Text = $"Não foi possível importar: {error.Message}";
            MessageBox.Show(this, error.Message, "Canvas Flutuante", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public void HandleViewportSizeChanged(SizeChangedEventArgs e)
    {
        if (_ready && IsLoaded) DrawAdorners();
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
        Refresh();
    }

    private Point Position(MouseEventArgs e)
    {
        var p = e.GetPosition(Surface);
        return new Point(Math.Clamp(p.X, 0, _document.Width), Math.Clamp(p.Y, 0, _document.Height));
    }

    private ImageItem NewItem(string kind, Point p)
    {
        if (_linkedEditor != null) return _linkedEditor.NewItem(kind, p);
        var step = ActiveStep;
        return new ImageItem
        {
            Kind = kind,
            X = p.X,
            Y = p.Y,
            Color = step?.Color ?? _currentColor,
            Fill = _currentFill,
            Opacity = _currentFillOpacity,
            ObjectOpacity = 1.0,
            BorderOpacity = 1.0,
            TextColor = _currentTextColor ?? step?.Color,
            StrokeWidth = kind == "Eraser" ? _session.EraserWidth : _currentStrokeWidth,
            FontFamily = _session.FontFamily, EraserDensity = _session.EraserDensity,
            FontSize = _currentFontSize,
            Bold = _currentBold,
            Text = _currentText,
            StepId = kind == "Eraser" ? null : step?.Id
        };
    }

    private int HitHandle(ImageItem item, Point p)
    {
        var handles = ImageGeometry.Handles(item, 28 / _zoom);
        for (int n = 8; n >= 0; n--)
            if ((handles[n] - p).Length <= 10 / _zoom) return n;
        return -1;
    }

    private void DrawAdorners()
    {
        Adorners.Children.Clear();
        CropActions.Visibility = _crop is { Width: >= 50, Height: >= 50 } ? Visibility.Visible : Visibility.Collapsed;
        if (_crop is Rect crop)
        {
            Adorners.Children.Add(new System.Windows.Shapes.Path
            {
                Fill = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)),
                Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, _document.Width, _document.Height)), new RectangleGeometry(crop))
            });
            Outline(crop, "#60A5FA");
        }

        if (ActiveStep is { } active)
            foreach (var item in _document.Items.Where(i => i.StepId == active.Id && i.Kind != "Eraser"))
                Outline(ImageGeometry.Bounds(item), active.Color, item.Rotation);

        if (_tool != "Select" || Selected is not { } selected) return;
        Outline(ImageGeometry.Bounds(selected), selected.Locked ? "#94A3B8" : "#F43F5E", selected.Rotation);
        if (selected.Locked) return;
        if (selected.Kind is not ("Rectangle" or "Text" or "Image" or "Line" or "Circle" or "Triangle")) return;

        var handles = ImageGeometry.Handles(selected, 28 / _zoom);
        Adorners.Children.Add(new Line { X1 = handles[1].X, Y1 = handles[1].Y, X2 = handles[8].X, Y2 = handles[8].Y, Stroke = Brushes.HotPink, StrokeThickness = 1 / _zoom });
        foreach (var p in handles)
        {
            double size = 9 / _zoom;
            var dot = new Ellipse { Width = size, Height = size, Fill = Brushes.White, Stroke = Brushes.DeepPink, StrokeThickness = 1.5 / _zoom };
            Canvas.SetLeft(dot, p.X - size / 2);
            Canvas.SetTop(dot, p.Y - size / 2);
            Adorners.Children.Add(dot);
        }
    }

    private void Outline(Rect rect, string color, double rotation = 0)
    {
        var outline = new Rectangle
        {
            Width = Math.Max(1, rect.Width),
            Height = Math.Max(1, rect.Height),
            Stroke = ImageRenderer.Brush(color),
            StrokeThickness = 1.5 / _zoom,
            StrokeDashArray = [4, 3],
            RenderTransform = new RotateTransform(rotation, rect.Width / 2, rect.Height / 2)
        };
        Canvas.SetLeft(outline, rect.X);
        Canvas.SetTop(outline, rect.Y);
        Adorners.Children.Add(outline);
    }

    private void Refresh(bool redrawContent = true)
    {
        if (!_ready) return;
        if (redrawContent)
            _gesturePreview.Cancel();
        UpdateToolToggleState(_tool);
        Surface.Cursor = _tool == "Select" ? Cursors.Arrow : Cursors.Cross;
        Surface.Width = _document.Width;
        Surface.Height = _document.Height;
        if (redrawContent || PreviewImage.Source is null)
        {
            double previewScale = Math.Min(1, Math.Min(1600d / _document.Width, 1200d / _document.Height));
            PreviewImage.Source = ImageRenderer.Render(_document, Bitmap, _document.IncludeOverlay, previewScale);
        }
        EmptyHint.Visibility = _document.Items.Count == 0 && _document.BaseAsset == null ? Visibility.Visible : Visibility.Collapsed;

        StatusInfoText.Text = $"{_document.Width} × {_document.Height} px · {_document.Items.Count} camada(s) · Ferramenta: {_tool}";
        ZoomPercentText.Text = $"{_zoom:P0}";
        SyncStepSelector();
        DrawAdorners();
        _session.NotifyChanged(this, redrawContent);
        if (_session.LinkedSyncWarning is { } warning)
            StatusInfoText.Text = warning;
    }

    private void SyncStepSelector()
    {
        if (ActiveStepCombo == null) return;
        _syncingSteps = true;
        try
        {
            var choices = new List<StepChoice> { new(null, "✎ Edição livre (sem etapa)", "#64748B") };
            choices.AddRange(_document.Steps.Select(s => new StepChoice(s.Id, $"{s.Code} · {s.Name}", s.Color)));
            ActiveStepCombo.ItemsSource = choices;
            var current = choices.FirstOrDefault(c => c.Id == _session.ActiveStepId) ?? choices[0];
            if (current.Id == null && _session.ActiveStepId != null)
                _session.ActiveStepId = null;
            ActiveStepCombo.SelectedItem = current;
            if (ActiveStepColorDot != null)
                ActiveStepColorDot.Background = ImageRenderer.Brush(current.Color);
        }
        finally
        {
            _syncingSteps = false;
        }
    }

    private void ActiveStepCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSteps || !_ready) return;
        var selected = ActiveStepCombo.SelectedItem as StepChoice;
        _session.ActiveStepId = selected?.Id;
        if (ActiveStep is { } step)
            _currentColor = step.Color;
        if (ActiveStepColorDot != null)
            ActiveStepColorDot.Background = ImageRenderer.Brush(selected?.Color ?? "#64748B");
        Refresh(false);
    }

    private void Commit()
    {
        _session.Commit();
        foreach (var key in _bitmaps.Keys.Where(key => !_document.Assets.ContainsKey(key)).ToArray())
            _bitmaps.Remove(key);
        if (_linkedEditor == null)
        {
            _draftTimer.Stop();
            _draftTimer.Start();
        }
        Refresh();
    }

    private void SaveDraft()
    {
        if (_linkedEditor != null || _session.HasPendingGesture || _capturing) return;
        _draftTimer.Stop();
        try
        {
            if (_session.Dirty)
            {
                Directory.CreateDirectory(_draftDirectory);
                ImageFiles.Save(Path.Combine(_draftDirectory, _document.Id + ".maimage"), _document);
            }
        }
        catch (Exception error)
        {
            StatusInfoText.Text = "Não foi possível salvar o rascunho: " + error.Message;
        }
    }

    private void Restore(ImageDocument? state)
    {
        if (state == null) return;
        _document = state;
        _selected = null;
        _crop = null;
        Refresh();
    }

    private BitmapSource Bitmap(string key)
    {
        if (!_bitmaps.TryGetValue(key, out var image))
        {
            image = ImageFiles.Decode(_document.Assets[key]);
            _bitmaps[key] = image;
        }
        return image;
    }

    private string AddAsset(BitmapSource image)
    {
        var bytes = ImageFiles.Png(image);
        var key = Convert.ToHexString(SHA256.HashData(bytes));
        _document.Assets.TryAdd(key, bytes);
        _bitmaps[key] = image;
        return key;
    }

    private void AddImage(BitmapSource image, string name)
    {
        ImageFiles.CheckDimensions(image.PixelWidth, image.PixelHeight);
        if (_document.Items.Count == 0 && _document.BaseAsset == null && !_history.CanUndo)
        {
            _document.Width = image.PixelWidth;
            _document.Height = image.PixelHeight;
        }
        double scale = Math.Min(1, Math.Min((double)_document.Width / image.PixelWidth, (double)_document.Height / image.PixelHeight));
        var item = NewItem("Image", new Point(0, 0));
        item.Name = name;
        item.Asset = AddAsset(image);
        item.Width = image.PixelWidth * scale;
        item.Height = image.PixelHeight * scale;
        item.X = (_document.Width - item.Width) / 2;
        item.Y = (_document.Height - item.Height) / 2;
        if (ActiveStep is { } step)
            item.StepId = step.Id;
        _document.Items.Add(item);
        _selected = item.Id;
        SetTool("Select");
        Commit();
        Fit();
    }

    private void Paste()
    {
        var image = Clipboard.GetImage();
        if (image != null)
        {
            AddImage(image, "Imagem colada");
            return;
        }
        if (Clipboard.ContainsFileDropList())
        {
            foreach (string path in Clipboard.GetFileDropList().Cast<string>())
                ImportFile(path);
            return;
        }
        MessageBox.Show(this, "Não há imagem na área de transferência.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Information);
    }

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

    private void ApplyCrop()
    {
        if (_crop is not { Width: >= 50, Height: >= 50 } crop) return;
        int x = (int)Math.Floor(crop.X), y = (int)Math.Floor(crop.Y), w = Math.Min(_document.Width - x, (int)Math.Round(crop.Width)), h = Math.Min(_document.Height - y, (int)Math.Round(crop.Height));
        if (_document.BaseAsset != null) _document.BaseAsset = AddAsset(new CroppedBitmap(Bitmap(_document.BaseAsset), new Int32Rect(x, y, w, h)));
        foreach (var item in _document.Items)
        {
            item.X -= x;
            item.Y -= y;
            item.Points = item.Points.Select(p => new ImagePoint(p.X - x, p.Y - y)).ToList();
        }
        _document.Width = w;
        _document.Height = h;
        _crop = null;
        SetTool("Select");
        Commit();
        Fit();
    }

    private bool ConfirmReplace()
    {
        if (!_session.Dirty) return true;
        var choice = MessageBox.Show(this, "Salvar o projeto editável antes de continuar?",
            "Alterações não salvas", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (choice == MessageBoxResult.Cancel) return false;
        return choice != MessageBoxResult.Yes || SaveProject();
    }

    private void OpenProject()
    {
        var dialog = new OpenFileDialog { Filter = "Projeto de imagem Maestrini|*.maimage" };
        if (dialog.ShowDialog(this) != true) return;
        var loaded = ImageFiles.Load(dialog.FileName);
        if (!ConfirmReplace()) return;
        _document = loaded;
        _path = dialog.FileName;
        _history.Reset(_document);
        _session.SavedRevision = _document.Revision;
        _selected = null;
        _crop = null;
        _bitmaps.Clear();
        _draftTimer.Stop();
        Refresh();
        Fit();
    }

    private bool SaveProject(bool saveAs = false)
    {
        var dialog = new SaveFileDialog { Filter = "Projeto editável Maestrini|*.maimage", DefaultExt = ".maimage", FileName = "imagem.maimage" };
        var path = saveAs ? null : _path;
        if (path == null)
        {
            if (dialog.ShowDialog(this) != true) return false;
            path = dialog.FileName;
        }
        ImageFiles.Save(path, _document);
        _path = path;
        _session.SavedRevision = _document.Revision;
        Refresh();
        return true;
    }

    private async Task Export()
    {
        if (_session.PngExport.IsRunning)
        {
            StatusInfoText.Text = "Já há uma exportação PNG em andamento.";
            return;
        }

        var dialog = new SaveFileDialog { Filter = "Imagem PNG|*.png", DefaultExt = ".png", FileName = "imagem-editada.png" };
        if (dialog.ShowDialog(this) != true || _closed) return;
        StatusInfoText.Text = "Exportando PNG…";
        var written = await _session.PngExport.WriteAsync(dialog.FileName, _document, _exportOnClose.Token);
        if (!_closed)
            StatusInfoText.Text = written ? "PNG exportado." : "Já há uma exportação PNG em andamento.";
    }

    private async Task CaptureScreen()
    {
        _capturing = true;
        try
        {
            Hide();
            await Task.Delay(250);
            if (_closed) return;
            var capture = DesktopImageCapture.Take();
            var picker = new CaptureRegionWindow(capture.Image, capture.Bounds);
            if (picker.ShowDialog() == true && picker.Result != null)
            {
                int count = _document.Items.Count(i => i.Kind == "Image" && i.Name.StartsWith("Captura")) + 1;
                AddImage(picker.Result, $"Captura {count}");
            }
        }
        finally
        {
            _capturing = false;
            if (!_closed) { Show(); Activate(); }
        }
    }

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, 0.1, 3.0);
        ZoomTransform.ScaleX = ZoomTransform.ScaleY = _zoom;
        ZoomPercentText.Text = $"{_zoom:P0}";
        DrawAdorners();
    }

    private void Fit()
    {
        if (Viewport.ActualWidth > 40 && Viewport.ActualHeight > 40)
            SetZoom(Math.Min(1, Math.Min((Viewport.ActualWidth - 40) / _document.Width, (Viewport.ActualHeight - 40) / _document.Height)));
    }

    #endregion

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CancelGesture();
            _selected = null;
            Refresh();
            e.Handled = true;
            return;
        }

        if (Keyboard.FocusedElement is TextBoxBase or ComboBox) return;

        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (ctrl)
        {
            if (e.Key == Key.C) { ExecuteAction("copyImage"); e.Handled = true; }
            else if (e.Key == Key.Z) { ExecuteAction(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? "redo" : "undo"); e.Handled = true; }
            else if (e.Key == Key.Y) { ExecuteAction("redo"); e.Handled = true; }
            else if (e.Key == Key.V) { ExecuteAction("paste"); e.Handled = true; }
            else if (e.Key == Key.S) { ExecuteAction("save"); e.Handled = true; }
            else if (e.Key == Key.O) { ExecuteAction("open"); e.Handled = true; }
            else if (e.Key == Key.N) { ExecuteAction("new"); e.Handled = true; }
        }
        else if (e.Key == Key.Delete)
        {
            ExecuteAction("delete");
            e.Handled = true;
        }
        else if (e.Key == Key.R && Selected is { Kind: "Text" or "Rectangle" or "Image" or "Line" or "Circle" or "Triangle", Locked: false } item)
        {
            item.Rotation = ((item.Rotation + 15) % 360 + 360) % 360;
            Commit();
            e.Handled = true;
        }
    }
}
