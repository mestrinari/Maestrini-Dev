using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public sealed partial class InstrumentWaveformView : UserControl
{
    public static readonly DependencyProperty AudioPathProperty = DependencyProperty.Register(nameof(AudioPath), typeof(string), typeof(InstrumentWaveformView), new PropertyMetadata(null, (d, _) => ((InstrumentWaveformView)d).ResetSource()));
    public string AudioPath { get => (string)GetValue(AudioPathProperty); set => SetValue(AudioPathProperty, value); }
    internal event Action<double>? Seek;
    internal event Action? Ready;
    internal event Action<string>? EditEvent;
    internal event Action<string>? DeleteEvent;
    internal event Action<string, double>? SplitEvent;
    internal event Action<bool>? WordVisibilityChanged;
    internal event Action<string>? EventSelected;
    internal event Action<string, bool>? SelectionRequested;
    private HashSet<string> _selectedIds = [];
    internal event Action<double>? PointSelected;
    internal event Action<string, string, double>? BoundaryChanged;
    private string? _boundaryId, _boundaryEdge;
    private readonly List<UIElement> _boundaryVisuals = [];
    private readonly TextBlock _boundaryStatus = new() { FontSize = 11, Foreground = Brushes.Gold };
    private MusicReviewEvent[] _events = [];
    private readonly List<EventVisual> _eventVisuals = [];
    private sealed class EventVisual(MusicReviewEvent item, Border visual) { internal MusicReviewEvent Item = item; internal Border Visual = visual; internal bool? Active; }
    private double? _position;
    private string? _selectedId;
    private readonly Canvas _plot = new() { Height = 160, Background = new SolidColorBrush(Color.FromRgb(11, 18, 32)), ClipToBounds = true };
    private readonly Slider _zoom = new() { Minimum = 1, Maximum = 128, Value = 1, Width = 100, ToolTip = "Zoom horizontal" };
    private readonly Slider _verticalZoom = new() { Minimum = 1, Maximum = 6, Value = 1, Width = 65, ToolTip = "Zoom vertical das notas" };
    private readonly Slider _noteShare = new() { Minimum = 0.2, Maximum = 0.85, Value = 0.5, Width = 65, ToolTip = "Espaço reservado às notas" };
    private readonly CheckBox _showWords = new() { Content = "Palavras", IsChecked = true };
    private readonly CheckBox _showNotes = new() { Content = "Notas", IsChecked = true };
    private readonly CheckBox _showChords = new() { Content = "Acordes", IsChecked = true };
    private readonly CheckBox _showBeats = new() { Content = "Batidas", IsChecked = true };
    private readonly CheckBox _showWave = new() { Content = "Onda", IsChecked = true };
    private readonly CheckBox _behind = new() { Content = "Onda atrás", IsChecked = false };
    private readonly TextBlock _status = new() { FontSize = 10 };
    private readonly ScrollViewer _scroll;
    private readonly Rectangle _cursor = new() { Width = 2, Fill = Brushes.White, IsHitTestVisible = false };
    private readonly TranslateTransform _cursorTransform = new();
    private readonly DispatcherTimer _redraw = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(140) };
    private StemWaveform? _wave;
    private CancellationTokenSource? _load;
    private bool _dirty;
    private bool _restoringView, _restoreScrollPending;
    private WaveformViewState? _pendingView;
    internal event Action? ViewChanged;
    internal event Action<bool, bool, bool>? EventVisibilityChanged;
    private double Duration => Math.Max(0.001, _wave?.Duration ?? _events.Select(e => e.End).DefaultIfEmpty(1).Max());
    private static readonly SemaphoreSlim Readers = new(2);
    private static readonly ConcurrentDictionary<string, Lazy<Task<StemWaveform>>> Cache = new();
    private static readonly ConcurrentQueue<string> CacheOrder = new();
    internal long DrawCount { get; private set; }

    public InstrumentWaveformView()
    {
        Focusable = true;
        var root = new Grid(); root.RowDefinitions.Add(new() { Height = GridLength.Auto }); root.RowDefinitions.Add(new());
        var tools = new WrapPanel();
        foreach (var item in new UIElement[] { new TextBlock { Text = "Zoom" }, _zoom, new TextBlock { Text = "Altura" }, _verticalZoom,
            new TextBlock { Text = "Notas/onda" }, _noteShare, _showNotes, _showChords, _showBeats, _beatGrid, _showWords, _showWave, _behind, _snapRhythm, _snapLyrics, _snapDivision, _rhythmInfo, _status, _boundaryStatus }) tools.Children.Add(item);
        _snapDivision.SelectionChanged+=(_,_)=>{if(!_restoringView)ViewChanged?.Invoke();};
        root.Children.Add(tools);
        _scroll = new ScrollViewer { Content = _plot, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, CanContentScroll = false };
        Grid.SetRow(_scroll, 1); root.Children.Add(_scroll); Content = root;
        _cursor.RenderTransform = _cursorTransform;
        foreach (var slider in new[] { _zoom, _verticalZoom, _noteShare }) slider.ValueChanged += (_, _) => { Schedule(); if (!_restoringView && !_restoreScrollPending) ViewChanged?.Invoke(); };
        foreach (var box in new[] { _showNotes, _showChords, _showBeats, _beatGrid, _showWords, _showWave, _behind, _snapRhythm, _snapLyrics }) box.Click += (_, _) =>
        {
            Schedule();
            if (box == _showWords) WordVisibilityChanged?.Invoke(_showWords.IsChecked == true);
            if (box == _showNotes || box == _showChords || box == _showBeats) EventVisibilityChanged?.Invoke(_showNotes.IsChecked == true, _showChords.IsChecked == true, _showBeats.IsChecked == true);
            if (!_restoringView && !_restoreScrollPending) ViewChanged?.Invoke();
        };
        _scroll.SizeChanged += (_, _) => Schedule();
        _scroll.ScrollChanged += (_, e) => { if (e.HorizontalChange != 0 || e.VerticalChange != 0) { Schedule(); if (!_restoringView && !_restoreScrollPending) ViewChanged?.Invoke(); } };
        _redraw.Tick += (_, _) =>
        {
            if (!IsVisible) { _redraw.Stop(); return; }
            if (ResizeDeferral.IsActive(Window.GetWindow(this)) || Mouse.Captured is Thumb && Mouse.LeftButton == MouseButtonState.Pressed) return;
            _redraw.Stop(); if (_dirty) Draw();
        };
        _plot.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (_boundaryId is null || _boundaryEdge is null || _events.FirstOrDefault(e => e.Id == _boundaryId) is not { } boundary || !EventVisible(boundary)) return;
            DependencyObject? source = e.OriginalSource as DependencyObject;
            while (source is not null && source != _plot) { if (source is Thumb) return; source = VisualTreeHelper.GetParent(source); }
            e.Handled = true; CommitBoundary(_boundaryId, _boundaryEdge, Math.Clamp(e.GetPosition(_plot).X / Math.Max(1, _plot.Width) * Duration, 0, Duration));
        };
        _plot.MouseLeftButtonDown += (_, e) => { var time = Math.Clamp(e.GetPosition(_plot).X / Math.Max(1, _plot.Width), 0, 1) * Duration; PointSelected?.Invoke(time); Seek?.Invoke(time); };
        PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            _zoom.Value = Math.Clamp(_zoom.Value * (e.Delta > 0 ? 1.4 : 1 / 1.4), 1, 128); e.Handled = true;
        };
        Loaded += async (_, _) => { await EnsureWaveAsync(); Schedule(); };
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible) { await EnsureWaveAsync(); Schedule(); }
            else { _load?.Cancel(); _redraw.Stop(); }
        };
        Unloaded += (_, _) => { _load?.Cancel(); _redraw.Stop(); };
    }
    internal void SetEventVisibility(bool notes, bool chords, bool beats)
    {
        if ((_showNotes.IsChecked == true) == notes && (_showChords.IsChecked == true) == chords && (_showBeats.IsChecked == true) == beats) return;
        _showNotes.IsChecked = notes; _showChords.IsChecked = chords; _showBeats.IsChecked = beats;
        DrawBoundaries(); Schedule();
    }
    internal void SetWordVisibility(bool words) { if ((_showWords.IsChecked == true) == words) return; _showWords.IsChecked = words; DrawBoundaries(); Schedule(); }
    private HashSet<string> _scoreRevealIds=[];
    internal void RevealScoreEvent(string id)=>RevealScoreEvents([id]);
    internal void RevealScoreEvents(IEnumerable<string> ids){_scoreRevealIds=ids.ToHashSet();DrawBoundaries();Schedule();}
    private bool EventVisible(MusicReviewEvent item) => _scoreRevealIds.Contains(item.Id) || KindVisible(item.Kind);
    private bool KindVisible(string kind) => kind switch { "note" => _showNotes.IsChecked == true, "chord" => _showChords.IsChecked == true, "beat" => _showBeats.IsChecked == true, "word" => _showWords.IsChecked == true, _ => true };
    internal void SetBoundaryEditing(string? id, string? edge)
    {
        if (_boundaryId == id && _boundaryEdge == edge) return; _boundaryId = id; _boundaryEdge = edge; DrawBoundaries();
    }
    internal void CommitBoundary(string id, string edge, double time)
    {
        var item=_events.FirstOrDefault(e=>e.Id==id);if(item is null)return;
        var lower=edge=="end"?item.Start+0.001:0;var upper=edge=="start"?item.End-0.001:edge=="move"?Duration-(item.End-item.Start):Duration;
        if(upper<lower)return;BoundaryChanged?.Invoke(id,edge,Math.Clamp(SnapTime(id,time),lower,upper));
    }
    private void DrawBoundaries()
    {
        foreach (var visual in _boundaryVisuals) _plot.Children.Remove(visual); _boundaryVisuals.Clear();
        _boundaryStatus.Text = _boundaryEdge is null ? "Selecione Início/Fim na tabela para marcar na onda." : _boundaryEdge == "start" ? "Clique na onda para ajustar o início." : "Clique na onda para ajustar o fim.";
        var item = _events.FirstOrDefault(e => e.Id == _boundaryId);
        if (item is null || !EventVisible(item) || _selectedIds.Count > 1 || !double.IsFinite(_plot.Width)) return;
        var fill = new Rectangle { Width = Math.Max(1, (item.End - item.Start) / Duration * _plot.Width), Height = _plot.Height, Fill = Brushes.Gold, Opacity = 0.08, IsHitTestVisible = false };
        Canvas.SetLeft(fill, item.Start / Duration * _plot.Width); _plot.Children.Add(fill); _boundaryVisuals.Add(fill);
        foreach (var edge in new[] { "start", "end" })
        {
            var original = edge == "start" ? item.Start : item.End; var pending = original;
            var thumb = new Thumb { Tag = edge, Width = 7, Height = _plot.Height, Background = edge == "start" ? Brushes.LimeGreen : Brushes.OrangeRed, Opacity = 0.8, Cursor = Cursors.SizeWE, ToolTip = $"{(edge == "start" ? "Início" : "Fim")}: {original:0.000} s · arraste para ajustar" };
            Panel.SetZIndex(thumb, 1000); Canvas.SetLeft(thumb, original / Duration * _plot.Width - 3);
            thumb.DragStarted += (_, _) => {pending = original;BeginSnapGesture();};
            thumb.DragDelta += (_, e) =>
            {
                var lower = edge == "start" ? 0 : item.Start + 0.001; var upper = edge == "start" ? item.End - 0.001 : Duration;
                if (upper < lower) return; pending = Math.Clamp(pending + e.HorizontalChange / Math.Max(1, _plot.Width) * Duration, lower, upper); var display=Math.Clamp(SnapTime(item.Id,pending),lower,upper);
                Canvas.SetLeft(thumb, display / Duration * _plot.Width - 3); thumb.ToolTip = $"{pending:0.000} s";
                var start = edge == "start" ? display : item.Start; var end = edge == "end" ? display : item.End;
                Canvas.SetLeft(fill, start / Duration * _plot.Width); fill.Width = Math.Max(1, (end - start) / Duration * _plot.Width);
            };
            thumb.DragCompleted += (_, e) => { try{if (!e.Canceled) CommitBoundary(item.Id, edge, pending); else DrawBoundaries();}finally{EndSnapGesture();} };
            _plot.Children.Add(thumb); _boundaryVisuals.Add(thumb);
        }
    }
    internal WaveformViewState CaptureView() => new() { Zoom = _zoom.Value, VerticalZoom = _verticalZoom.Value, NoteShare = _noteShare.Value,
        HorizontalOffset = _pendingView?.HorizontalOffset ?? _scroll.HorizontalOffset, VerticalOffset = _pendingView?.VerticalOffset ?? _scroll.VerticalOffset,
        Words = _showWords.IsChecked == true, Notes = _showNotes.IsChecked == true, Chords = _showChords.IsChecked == true, Beats = _showBeats.IsChecked == true, Wave = _showWave.IsChecked == true, Behind = _behind.IsChecked == true, SnapRhythm=_snapRhythm.IsChecked==true, SnapLyrics=_snapLyrics.IsChecked==true, SnapDivision=_snapDivision.SelectedIndex, BeatGrid=_beatGrid.IsChecked==true };
    internal void RestoreView(WaveformViewState state)
    {
        _restoringView = true; _restoreScrollPending = true;
        try { _zoom.Value = Math.Clamp(state.Zoom, 1, 128); _verticalZoom.Value = Math.Clamp(state.VerticalZoom, 1, 6); _noteShare.Value = Math.Clamp(state.NoteShare, 0.2, 0.85);
            _showWords.IsChecked = state.Words; _showNotes.IsChecked = state.Notes; _showChords.IsChecked = state.Chords; _showBeats.IsChecked = state.Beats; _beatGrid.IsChecked=state.BeatGrid; _showWave.IsChecked = state.Wave; _behind.IsChecked = state.Behind; _snapRhythm.IsChecked=state.SnapRhythm; _snapLyrics.IsChecked=state.SnapLyrics; _snapDivision.SelectedIndex=Math.Clamp(state.SnapDivision,0,3); _pendingView = state; Schedule(); }
        finally { _restoringView = false; }
    }
    internal void SetEvents(IEnumerable<MusicReviewEvent> events) { _events = events.Select(e => e.Clone()).ToArray(); Schedule(); }
    internal void SelectEvent(string? id) => SelectEvents(id is null ? [] : [id]);
    internal void SelectEvents(IEnumerable<string> ids)
    {
        var selection = ids.ToHashSet(); if (_selectedIds.SetEquals(selection)) return;
        _selectedIds = selection; _selectedId = selection.FirstOrDefault();
        foreach (var entry in _eventVisuals) entry.Visual.BorderThickness = new Thickness(selection.Contains(entry.Item.Id) ? 3 : 0);
        if (_events.FirstOrDefault(e => e.Id == _selectedId) is { } selected)
        {
            var x = selected.Start / Duration * _plot.Width;
            if (x < _scroll.HorizontalOffset || x > _scroll.HorizontalOffset + _scroll.ViewportWidth)
                _scroll.ScrollToHorizontalOffset(Math.Max(0, x - _scroll.ViewportWidth * 0.25));
            var visual = _eventVisuals.FirstOrDefault(e => e.Item.Id == _selectedId)?.Visual;
            if (visual is not null) visual.BringIntoView(); else Schedule();
        }
    }
    internal void SetWaveform(StemWaveform wave) { _wave = wave; Schedule(); }
    internal StemWaveform? Waveform => _wave;
    private void ResetSource() { _load?.Cancel(); _wave = null; if (IsLoaded && IsVisible) _ = EnsureWaveAsync(); Schedule(); }
    private async Task EnsureWaveAsync()
    {
        if (_wave is not null || _load is not null || !IsVisible || string.IsNullOrWhiteSpace(AudioPath)) return;
        var requestedPath = AudioPath;
        using var cancellation = new CancellationTokenSource(); _load = cancellation;
        try
        {
            _status.Text = "Carregando…";
            var info = new FileInfo(AudioPath); var path = info.FullName;
            var key = $"{path}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            var task = Cache.GetOrAdd(key, _ => { CacheOrder.Enqueue(key); return new Lazy<Task<StemWaveform>>(async () =>
            {
                await Readers.WaitAsync();
                try { return await Task.Run(() => StemWaveform.Read(path, 2048, CancellationToken.None)); }
                finally { Readers.Release(); }
            }); }).Value;
            _wave = await task.WaitAsync(cancellation.Token);
            while (Cache.Count > 64 && CacheOrder.TryDequeue(out var old)) Cache.TryRemove(old, out _);
            _status.Text = $"{_wave.Duration:0.00} s";
            Draw(); Ready?.Invoke();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { _status.Text = error.Message; }
        finally { if (ReferenceEquals(_load, cancellation)) _load = null; if (requestedPath != AudioPath && IsVisible) _ = EnsureWaveAsync(); }
    }
    private void Schedule()
    {
        _dirty = true;
        if (!ResizeDeferral.IsActive(Window.GetWindow(this))) _plot.Width = Math.Max(400, _scroll?.ViewportWidth ?? 0) * _zoom.Value;
        if (!IsVisible) return;
        _redraw.Stop(); _redraw.Start();
    }
    private void Draw()
    {
        if (!IsVisible || ResizeDeferral.IsActive(Window.GetWindow(this))) { _dirty = true; return; }
        _dirty = false; DrawCount++;
        _plot.Width = Math.Max(400, _scroll.ViewportWidth) * _zoom.Value;
        _plot.Height = Math.Max(100, _scroll.ViewportHeight) * _verticalZoom.Value;
        _cursor.Height = _plot.Height;
        var syllables=_showWords.IsChecked==true?(_syllableTargets?.Invoke()??[]).ToArray():[];
        var hasSyllables=syllables.Length>0;
        var hasWords = _showWords.IsChecked == true && _events.Any(e => e.Kind == "word");
        var noteHeight = _behind.IsChecked == true ? _plot.Height - (hasSyllables ? 85 : hasWords ? 60 : 30) : Math.Max(35, _plot.Height * _noteShare.Value);
        var chordY = noteHeight + 2;
        var waveTop = _behind.IsChecked == true ? 4 : chordY + 24 + (hasWords ? 27 : 0) + (hasSyllables?24:0);
        var waveBottom = _behind.IsChecked == true ? noteHeight : _plot.Height - 3;
        _plot.Children.Clear(); _eventVisuals.Clear();DrawTimeRuler();
        if (_wave is { Duration: > 0 } && _showWave.IsChecked == true)
        {
            var geometry = new StreamGeometry(); var middle = (waveTop + waveBottom) / 2; var amp = Math.Max(5, (waveBottom - waveTop) / 2);
            using (var context = geometry.Open())
                for (var i = 0; i < _wave.Peaks.Length; i++)
                {
                    var x = (i + 0.5) / _wave.Peaks.Length * _plot.Width; var peak = _wave.Peaks[i];
                    context.BeginFigure(new Point(x, middle - amp * peak.Maximum), false, false);
                    context.LineTo(new Point(x, middle - amp * peak.Minimum), true, false);
                }
            geometry.Freeze(); _plot.Children.Add(new System.Windows.Shapes.Path { Data = geometry, Stroke = Brushes.LightSkyBlue,
                StrokeThickness = 1, Opacity = _behind.IsChecked == true ? 0.3 : 0.8, IsHitTestVisible = false });
        }
        var left = Math.Max(0, _scroll.HorizontalOffset - 60); var right = left + Math.Max(400, _scroll.ViewportWidth) + 120;
        var minMidi = _events.Where(e => e.Kind == "note" && e.Midi.HasValue).Select(e => e.Midi!.Value).DefaultIfEmpty(48).Min() - 1;
        var maxMidi = _events.Where(e => e.Kind == "note" && e.Midi.HasValue).Select(e => e.Midi!.Value).DefaultIfEmpty(72).Max() + 1;
        foreach (var item in _events.Where(e => e.Start / Duration * _plot.Width <= right && e.End / Duration * _plot.Width >= left))
        {
            if (!EventVisible(item)) continue;
            var x = Math.Clamp(item.Start / Duration, 0, 1) * _plot.Width;
            var y = item.Kind == "word" ? chordY + 25 : item.Kind == "chord" ? chordY : item.Kind == "note" ? 22 + (maxMidi - (item.Midi ?? 60)) / Math.Max(1, maxMidi - minMidi) * Math.Max(5, noteHeight - 43) : 0;
            var label = new Border { Width = item.Kind == "beat" ? 3 : Math.Max(24, (item.End - item.Start) / Duration * _plot.Width), Height = item.Kind == "beat" ? _plot.Height : 21,
                Background = EventBrush(item, false), BorderThickness = new Thickness(_selectedIds.Contains(item.Id) ? 3 : 0), BorderBrush = Brushes.Gold, Cursor = Cursors.Hand,
                ToolTip = $"{item.Label} · {item.Start:0.000}–{item.End:0.000} s · {item.LyricText}\nClique: navegar · duplo clique ou botão direito: editar" };
            if (item.Kind != "beat") label.Child = new TextBlock { Text = item.Label, Foreground = Brushes.Black, FontSize = 11, Margin = new Thickness(1, 0, 1, 0), ClipToBounds = true };
            Canvas.SetLeft(label, x); Canvas.SetTop(label, y);
            label.MouseLeftButtonDown += (_, e) => { e.Handled = true; Focus(); EventSelected?.Invoke(item.Id); SelectionRequested?.Invoke(item.Id, (Keyboard.Modifiers & ModifierKeys.Control) != 0); Seek?.Invoke(item.Start); if (e.ClickCount == 2) EditEvent?.Invoke(item.Id); };
            var menu = new ContextMenu(); var edit = new MenuItem { Header = "Editar evento / vínculo com a letra…" };
            edit.Click += (_, _) => EditEvent?.Invoke(item.Id); menu.Items.Add(edit); label.ContextMenu = menu;
            var delete = new MenuItem { Header = "Excluir evento", IsEnabled = DeleteEvent is not null }; delete.Click += (_, _) => DeleteEvent?.Invoke(item.Id); menu.Items.Add(delete);
            var splitAt = (item.Start + item.End) / 2;
            label.ContextMenuOpening += (_, _) => { var point = Mouse.GetPosition(_plot).X / Math.Max(1, _plot.Width) * Duration; splitAt = point > item.Start && point < item.End ? point : (item.Start + item.End) / 2; };
            var divide = new MenuItem { Header = "Dividir neste ponto", IsEnabled = SplitEvent is not null }; divide.Click += (_, _) => SplitEvent?.Invoke(item.Id, splitAt); menu.Items.Add(divide);
            if (item.Kind is "word" or "note" or "chord")
            {
                var text = label.Child; label.Child = null; var cell = new Grid(); if (text is not null) cell.Children.Add(text);
                var factory = new FrameworkElementFactory(typeof(Border)); factory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
                var thumb = new Thumb { Background = Brushes.Transparent, Cursor = Cursors.SizeWE, Template = new ControlTemplate(typeof(Thumb)) { VisualTree = factory } };
                double pending = item.Start;
                thumb.PreviewMouseLeftButtonDown += (_, e) => { if(e.ClickCount==2){EditEvent?.Invoke(item.Id);e.Handled=true;return;} Focus(); SelectionRequested?.Invoke(item.Id, (Keyboard.Modifiers&ModifierKeys.Control)!=0); EventSelected?.Invoke(item.Id); Seek?.Invoke(item.Start); };
                thumb.DragStarted += (_, _) => {pending = item.Start;BeginSnapGesture();};
                thumb.DragDelta += (_, e) => { pending = Math.Clamp(pending + e.HorizontalChange / Math.Max(1, _plot.Width) * Duration, 0, Math.Max(0, Duration - (item.End - item.Start))); var display=SnapTime(item.Id,pending); Canvas.SetLeft(label, display / Duration * _plot.Width); };
                thumb.DragCompleted += (_, e) => { try{if (!e.Canceled && Math.Abs(pending - item.Start) > 0.000001) CommitBoundary(item.Id, "move", pending); else Schedule();}finally{EndSnapGesture();} };
                cell.Children.Add(thumb); label.Child = cell;
            }
            _eventVisuals.Add(new(item, label)); _plot.Children.Add(label);
        }
        foreach(var syllable in syllables.Where(s=>s.Start/Duration*_plot.Width<=right&&s.End/Duration*_plot.Width>=left))
        {
            var marker=new Border{Width=Math.Max(3,(syllable.End-syllable.Start)/Duration*_plot.Width),Height=19,Background=Brushes.Khaki,Cursor=Cursors.Hand,ToolTip=$"Sílaba sugerida: {syllable.Text} · {syllable.Start:0.000}–{syllable.End:0.000}s",Child=new TextBlock{Text=syllable.Text,Foreground=Brushes.Black,FontSize=10,ClipToBounds=true}};
            Canvas.SetLeft(marker,syllable.Start/Duration*_plot.Width);Canvas.SetTop(marker,chordY+(hasWords?49:25));
            marker.MouseLeftButtonDown+=(_,e)=>{e.Handled=true;Seek?.Invoke(syllable.Start);};_plot.Children.Add(marker);
        }
        _plot.Children.Add(_cursor); SetPosition(_position); DrawBoundaries();
        if (_pendingView is { } view) { _pendingView = null; _restoringView = true; try { _scroll.UpdateLayout(); _scroll.ScrollToHorizontalOffset(Math.Max(0, view.HorizontalOffset)); _scroll.ScrollToVerticalOffset(Math.Max(0, view.VerticalOffset)); } finally { _restoringView = false; Dispatcher.BeginInvoke(new Action(() => _restoreScrollPending = false), DispatcherPriority.ContextIdle); } }
    }
    private static Brush EventBrush(MusicReviewEvent item, bool active) => active ? Brushes.Gold : item.Kind == "word" ? Brushes.LightSalmon : item.Kind == "chord" ? Brushes.LightGreen : item.Kind == "beat" ? Brushes.Coral : Brushes.LightSkyBlue;
    internal void FollowPosition(double time)
    { var x = time / Duration * _plot.Width; if (x < _scroll.HorizontalOffset || x > _scroll.HorizontalOffset + _scroll.ViewportWidth - 10) _scroll.ScrollToHorizontalOffset(Math.Max(0, x - _scroll.ViewportWidth * 0.25)); }
    internal void SetPosition(double? source)
    {
        _position = source;
        if (!IsVisible || ResizeDeferral.IsActive(Window.GetWindow(this))) return;
        foreach (var entry in _eventVisuals)
        {
            var active = source >= entry.Item.Start && source < entry.Item.End;
            if (entry.Active != active) { entry.Active = active; entry.Visual.Background = EventBrush(entry.Item, active); }
        }
        var visibility = source.HasValue ? Visibility.Visible : Visibility.Collapsed;
        if (_cursor.Visibility != visibility) _cursor.Visibility = visibility;
        if (source.HasValue) _cursorTransform.X = Math.Clamp(source.Value / Duration, 0, 1) * _plot.Width;
    }
}
