using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow : Window
{
    private readonly DispatcherTimer _meterTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _seekTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private readonly TrackRow[] _rows;
    private readonly StemMixer _mixer;
    private readonly SemaphoreSlim _switchGate = new(1);
    private IWavePlayer? _output;
    private BufferedStemPlayback? _buffer;
    private int _request;
    private bool _playingRequested;
    private bool _closing;
    private long _lastMeterTick;
    private double _maxUiInterval;
    private long _startFrame;
    private bool _displayingPosition;
    private bool _draggingPosition;
    private int _displayedSecond = -1;

    internal StemMixerWindow(IReadOnlyList<StemFileInfo> stems)
    {
        InitializeComponent();
        _rows = stems.Select((stem, index) => new TrackRow(index, new StemMixTrack(stem.Name, stem.WindowsPath,
            !StereoGuitarSeparation.IsCandidate(stem.Name)))).ToArray();
        _mixer = new StemMixer(_rows.Select(row => row.Track));
        foreach (var row in _rows)
            row.TrimEnd = _mixer.DurationOf(row.Index).ToString("R", CultureInfo.CurrentCulture);
        TracksList.ItemsSource = _rows;
        PositionSlider.Maximum = (double)_mixer.TotalFrames / _mixer.WaveFormat.SampleRate;
        PositionSlider.IsEnabled = PlayButton.IsEnabled = _mixer.TotalFrames > 0;
        StopButton.IsEnabled = false;
        StatusText.Text = "Marque as faixas que quer ouvir. As candidatas de guitarra começam desmarcadas.";
        _displayedSecond = -1;
        UpdateTimeText();
        _meterTimer.Tick += MeterTimer_Tick;
        _seekTimer.Tick += SeekTimer_Tick;
        PositionSlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(PositionDragStarted));
        PositionSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(PositionDragCompleted));
    }

    private async void Play_Click(object sender, RoutedEventArgs e) =>
        await ChangePlaybackAsync(PositionSlider.Value < PositionSlider.Maximum ? PositionSlider.Value : 0);

    private async void Stop_Click(object sender, RoutedEventArgs e) => await ChangePlaybackAsync(null);

    private async Task ChangePlaybackAsync(double? seconds, string? finalMessage = null)
    {
        var request = ++_request;
        var wasapi = OutputMode.SelectedIndex == 0;
        _playingRequested = seconds.HasValue;
        _meterTimer.Stop();
        _seekTimer.Stop();
        OutputMode.IsEnabled = PlayButton.IsEnabled = false;
        StopButton.IsEnabled = _playingRequested;
        StatusText.Text = _playingRequested ? "Preparando reprodução…" : "Parando mixagem…";
        await _switchGate.WaitAsync();
        try
        {
            if (request != _request) return;
            var output = _output;
            var buffer = _buffer;
            _output = null;
            _buffer = null;
            await ReleaseAsync(output, buffer);
            if (request != _request) return;

            MasterMeter.Value = 0;
            foreach (var row in _rows) row.Peak = 0;
            if (seconds is not double position || position >= PositionSlider.Maximum)
            {
                StatusText.Text = finalMessage ?? (seconds.HasValue ? "Fim da mixagem." : "Mixagem parada.");
                return;
            }

            _startFrame = await Task.Run(() => _mixer.Seek(position));
            if (request != _request) return;
            var next = _buffer = new BufferedStemPlayback(_mixer);
            await next.Ready;
            if (request != _request) return;

            _output = await Task.Run<IWavePlayer>(() =>
            {
                IWavePlayer device = wasapi
                    ? new WasapiOut(AudioClientShareMode.Shared, true, 80)
                    : new WaveOutEvent { DesiredLatency = 100, NumberOfBuffers = 3 };
                try
                {
                    device.Init(next.ToWaveProvider());
                    return device;
                }
                catch
                {
                    device.Dispose();
                    throw;
                }
            });
            if (request != _request) return;
            var startedOutput = _output;
            startedOutput.PlaybackStopped += (_, args) =>
                Dispatcher.BeginInvoke(() => PlaybackEnded(request, startedOutput, next, args));
            await Task.Run(startedOutput.Play);
            if (request != _request) return;

            ClippingText.Text = string.Empty;
            DiagnosticsText.Text = string.Empty;
            _maxUiInterval = 0;
            _lastMeterTick = Stopwatch.GetTimestamp();
            StatusText.Text = wasapi ? "Reproduzindo por WASAPI compartilhado." : "Reproduzindo por WaveOut.";
            _meterTimer.Start();
        }
        catch (Exception error)
        {
            var output = _output;
            var buffer = _buffer;
            _output = null;
            _buffer = null;
            var message = error.Message;
            try { await ReleaseAsync(output, buffer); }
            catch (Exception releaseError) { message += $" Encerramento: {releaseError.Message}"; }
            if (request == _request) StatusText.Text = $"Falha na reprodução. {message}";
        }
        finally
        {
            if (request == _request)
            {
                _playingRequested = _output is not null;
                OutputMode.IsEnabled = !_playingRequested && !_closing;
                PlayButton.IsEnabled = !_closing && _mixer.TotalFrames > 0;
                StopButton.IsEnabled = _playingRequested && !_closing;
            }
            _switchGate.Release();
        }
    }

    private static Task ReleaseAsync(IWavePlayer? output, BufferedStemPlayback? buffer) =>
        output is null && buffer is null ? Task.CompletedTask : Task.Run(async () =>
        {
            try { output?.Dispose(); }
            finally
            {
                if (buffer is not null) await buffer.DisposeAsync();
            }
        });

    private async void PlaybackEnded(int request, IWavePlayer output, BufferedStemPlayback source, StoppedEventArgs args)
    {
        if (request != _request || !ReferenceEquals(_output, output) || _closing) return;
        var error = args.Exception ?? source.Error;
        if (error is null && (_draggingPosition || _seekTimer.IsEnabled)) return;
        ShowDiagnostics(source);
        if (error is null) DisplayPosition(PositionSlider.Maximum);
        await ChangePlaybackAsync(null, error?.Message ?? "Fim da mixagem.");
    }

    private void ApplyTrackTiming_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TrackRow row }) return;
        if (_output is not null || _buffer is not null || _switchGate.CurrentCount == 0)
        {
            StatusText.Text = "Pare a mixagem antes de aplicar o corte ou deslocamento.";
            return;
        }

        if (!TrySeconds(row.Offset, out var offset) || !TrySeconds(row.TrimStart, out var start)
            || !TrySeconds(row.TrimEnd, out var end))
        {
            StatusText.Text = "Informe a posição, o início e o fim em segundos.";
            return;
        }

        try
        {
            _mixer.SetTiming(row.Index, start, end, offset);
            PositionSlider.Maximum = (double)_mixer.TotalFrames / _mixer.WaveFormat.SampleRate;
            _displayedSecond = -1;
            UpdateTimeText();
            StatusText.Text = $"Posição e cortes aplicados a {row.Track.Name}.";
        }
        catch (ArgumentOutOfRangeException error)
        {
            StatusText.Text = $"{error.Message.Split(Environment.NewLine)[0]} Duração do WAV: {_mixer.DurationOf(row.Index):0.###} s.";
        }
    }

    private static bool TrySeconds(string input, out double value) =>
        double.TryParse(input.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private void MasterVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_mixer is not null) _mixer.MasterDb = (float)e.NewValue;
    }

    private void PositionSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateTimeText();
        if (_displayingPosition || _draggingPosition || !_playingRequested) return;
        _seekTimer.Stop();
        _seekTimer.Start();
    }

    private void PositionDragStarted(object sender, DragStartedEventArgs e)
    {
        _draggingPosition = true;
        _seekTimer.Stop();
    }

    private void PositionDragCompleted(object sender, DragCompletedEventArgs e)
    {
        _draggingPosition = false;
        if (_playingRequested) _seekTimer.Start();
    }

    private async void SeekTimer_Tick(object? sender, EventArgs e) =>
        await ChangePlaybackAsync(PositionSlider.Value);

    private void MeterTimer_Tick(object? sender, EventArgs e)
    {
        if (_buffer is not { } buffer) return;
        var now = Stopwatch.GetTimestamp();
        _maxUiInterval = Math.Max(_maxUiInterval, Stopwatch.GetElapsedTime(_lastMeterTick, now).TotalMilliseconds);
        _lastMeterTick = now;
        if (!_draggingPosition && !_seekTimer.IsEnabled)
            DisplayPosition((double)(_startFrame + buffer.PlayedFrames) / _mixer.WaveFormat.SampleRate);

        var peak = _mixer.TakePeak();
        MasterMeter.Value = DisplayPeak(peak);
        if (peak > 1 && ClippingText.Text.Length == 0) ClippingText.Text = "Saturação";
        foreach (var row in _rows) row.Peak = DisplayPeak(row.Track.TakePeak());
        ShowDiagnostics(buffer);
    }

    private void ShowDiagnostics(BufferedStemPlayback buffer)
    {
        var (count, missing, callback, fill) = buffer.Diagnostics;
        DiagnosticsText.Text = $"Faltas no buffer {count} ({missing:0} ms) · "
            + $"Picos em ms: saída {callback:0.0}, WAV {_mixer.PeakReadMs:0.0}, "
            + $"preenchimento {fill:0.0}, intervalo da interface {_maxUiInterval:0}";
    }

    private static float DisplayPeak(float peak) => MathF.Round(Math.Min(1, peak) * 100) / 100;

    private void DisplayPosition(double value)
    {
        _displayingPosition = true;
        try { PositionSlider.Value = value; }
        finally { _displayingPosition = false; }
    }

    private void UpdateTimeText()
    {
        if (TimeText is null || PositionSlider is null) return;
        var second = (int)PositionSlider.Value;
        if (_displayedSecond == second) return;
        _displayedSecond = second;
        TimeText.Text = $"{FormatTime(second)} / {FormatTime(PositionSlider.Maximum)}";
    }

    private static string FormatTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        return $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || (_output is null && _buffer is null && _switchGate.CurrentCount > 0)) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        CloseAfterPlaybackAsync();
    }

    private async void CloseAfterPlaybackAsync()
    {
        await ChangePlaybackAsync(null);
        await Dispatcher.Yield();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _meterTimer.Stop();
        _seekTimer.Stop();
        _mixer.Dispose();
        _switchGate.Dispose();
        base.OnClosed(e);
    }

    private sealed class TrackRow(int index, StemMixTrack track) : INotifyPropertyChanged
    {
        private float _peak;

        internal int Index { get; } = index;
        public StemMixTrack Track { get; } = track;
        public string Offset { get; set; } = "0";
        public string TrimStart { get; set; } = "0";
        public string TrimEnd { get; set; } = "";
        public float Peak
        {
            get => _peak;
            set
            {
                if (_peak == value) return;
                _peak = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Peak)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
