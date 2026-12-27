using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public sealed class InstrumentWaveformView : UserControl
{
    public static readonly DependencyProperty AudioPathProperty = DependencyProperty.Register(nameof(AudioPath), typeof(string), typeof(InstrumentWaveformView));
    public string AudioPath { get => (string)GetValue(AudioPathProperty); set => SetValue(AudioPathProperty, value); }
    internal event Action<double>? Seek;
    internal event Action? Ready;
    internal event Action<string>? EditEvent;
    private MusicReviewEvent[] _events = [];
    private readonly List<(MusicReviewEvent Event, FrameworkElement Visual)> _eventVisuals = [];
    private double? _position;
    internal void SetEvents(IEnumerable<MusicReviewEvent> events) { _events = events.Select(e => e.Clone()).ToArray(); Draw(); }
    private readonly Canvas _plot = new() { Height = 160, Background = new SolidColorBrush(Color.FromRgb(11, 18, 32)) };
    private readonly Slider _zoom = new() { Minimum = 1, Maximum = 16, Value = 1, Width = 150 };
    private readonly TextBlock _status = new();
    private readonly ScrollViewer _scroll;
    private readonly Rectangle _cursor = new() { Width = 2, Height = 160, Fill = Brushes.White, IsHitTestVisible = false };
    private StemWaveform? _wave;
    private CancellationTokenSource? _load;
    private static readonly SemaphoreSlim Readers = new(2);
    public InstrumentWaveformView()
    {
        var stack = new StackPanel(); var tools = new WrapPanel(); tools.Children.Add(new TextBlock { Text = "Zoom " }); tools.Children.Add(_zoom); tools.Children.Add(_status); stack.Children.Add(tools);
        _scroll = new ScrollViewer { Content = _plot, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        stack.Children.Add(_scroll); Content = stack;
        _zoom.ValueChanged += (_, _) => Draw(); _scroll.SizeChanged += (_, _) => Draw();
        _scroll.ScrollChanged += (_, e) => { if (e.HorizontalChange != 0) Draw(); };
        _plot.MouseLeftButtonDown += (_, e) => { if (_wave is not null) Seek?.Invoke(Math.Clamp(e.GetPosition(_plot).X / _plot.Width, 0, 1) * _wave.Duration); };
        Loaded += async (_, _) =>
        {
            if (_wave is not null || string.IsNullOrWhiteSpace(AudioPath)) return;
            using var cancellation = new CancellationTokenSource(); _load = cancellation;
            try
            {
                _status.Text = "Carregando…"; var path = AudioPath;
                await Readers.WaitAsync(cancellation.Token);
                try { _wave = await Task.Run(() => StemWaveform.Read(path, 2048, cancellation.Token), cancellation.Token); }
                finally { Readers.Release(); }
                _status.Text = $"{_wave.Duration:0.00} s · clique para navegar"; Draw(); Ready?.Invoke();
            }
            catch (OperationCanceledException) { _status.Text = "Carregamento interrompido"; }
            catch (Exception error) { _status.Text = error.Message; }
            finally { _load = null; }
        };
        Unloaded += (_, _) => _load?.Cancel();
    }
    private void Draw()
    {
        _plot.Width = Math.Max(400, _scroll.ViewportWidth) * _zoom.Value;
        if (_wave is null || _wave.Duration <= 0) return;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
            for (var i = 0; i < _wave.Peaks.Length; i++)
            {
                var x = (i + 0.5) / _wave.Peaks.Length * _plot.Width; var peak = _wave.Peaks[i];
                context.BeginFigure(new Point(x, 42 * (1 - peak.Maximum)), false, false);
                context.LineTo(new Point(x, 42 * (1 - peak.Minimum)), true, false);
            }
        geometry.Freeze(); _plot.Children.Clear(); _eventVisuals.Clear();
        var path = new System.Windows.Shapes.Path { Data = geometry, Stroke = Brushes.LightSkyBlue, StrokeThickness = 1, IsHitTestVisible = false };
        Canvas.SetTop(path, 35); _plot.Children.Add(path);
        var left = Math.Max(0, _scroll.HorizontalOffset - 100); var right = left + Math.Max(400, _scroll.ViewportWidth) + 200;
        var minMidi = _events.Where(e => e.Kind == "note" && e.Midi.HasValue).Select(e => e.Midi!.Value).DefaultIfEmpty(48).Min() - 1;
        var maxMidi = _events.Where(e => e.Kind == "note" && e.Midi.HasValue).Select(e => e.Midi!.Value).DefaultIfEmpty(72).Max() + 1;
        foreach (var item in _events.Where(e => e.Start / _wave.Duration * _plot.Width <= right && e.End / _wave.Duration * _plot.Width >= left))
        {
            var x = Math.Clamp(item.Start / _wave.Duration, 0, 1) * _plot.Width;
            var width = Math.Max(3, (item.End - item.Start) / _wave.Duration * _plot.Width);
            var label = new Border { Width = item.Kind == "beat" ? 3 : Math.Max(24, width), Height = item.Kind == "beat" ? 155 : 19,
                Background = EventBrush(item, false), Cursor = Cursors.Hand,
                ToolTip = $"{item.Label} · {item.Start:0.000}–{item.End:0.000} s · {item.LyricText}\nClique: navegar · duplo clique ou botão direito: editar" };
            if (item.Kind != "beat") label.Child = new TextBlock { Text = item.Label, Foreground = Brushes.Black, FontSize = 11, Margin = new Thickness(1, 0, 1, 0), ClipToBounds = true };
            Canvas.SetLeft(label, x);
            Canvas.SetTop(label, item.Kind == "chord" ? 130 : item.Kind == "note" ? 30 - ((item.Midi ?? 60) - minMidi) / Math.Max(1, maxMidi - minMidi) * 28 : 0);
            label.MouseLeftButtonDown += (_, e) => { e.Handled = true; Seek?.Invoke(item.Start); if (e.ClickCount == 2) EditEvent?.Invoke(item.Id); };
            var menu = new ContextMenu(); var edit = new MenuItem { Header = "Editar evento / vínculo com a letra…" };
            edit.Click += (_, _) => EditEvent?.Invoke(item.Id); menu.Items.Add(edit); label.ContextMenu = menu;
            _eventVisuals.Add((item, label)); _plot.Children.Add(label);
        }
        _plot.Children.Add(_cursor); SetPosition(_position);
    }
    private static Brush EventBrush(MusicReviewEvent item, bool active) => active ? Brushes.Gold : item.Kind == "chord" ? Brushes.LightGreen : item.Kind == "beat" ? Brushes.Coral : Brushes.LightSkyBlue;
    internal void SetPosition(double? source)
    {
        _position = source;
        foreach (var (item, visual) in _eventVisuals)
            if (visual is Border border) border.Background = EventBrush(item, source >= item.Start && source < item.End);
        _cursor.Visibility = source.HasValue ? Visibility.Visible : Visibility.Collapsed;
        if (_wave is { Duration: > 0 } && source.HasValue) Canvas.SetLeft(_cursor, Math.Clamp(source.Value / _wave.Duration, 0, 1) * _plot.Width);
    }
}
