using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow : Window
{
    private readonly DispatcherTimer _meterTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _seekTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private TrackRow[] _rows;
    private StemMixer _mixer;
    private string _sessionFileName;
    private StemTimingHistory _timingHistory;
    private readonly SemaphoreSlim _switchGate = new(1);
    private IWavePlayer? _output;
    private BufferedStemPlayback? _buffer;
    private int _request;
    private bool _playingRequested;
    private bool _closing;
    private bool _closed;
    private Task<bool>? _closeAfterPlayback;
    private long _lastMeterTick;
    private double _maxUiInterval;
    private long _startFrame;
    private bool _displayingPosition;
    private bool _draggingPosition;
    private int _displayedSecond = -1;

    internal const string SessionFilter = "Sessão da mesa Panda (*.pandamix)|*.pandamix";

    internal StemMixerWindow(IReadOnlyList<StemFileInfo> stems)
        : this(new StemMixer(stems.Select(stem => new StemMixTrack(stem.Name, stem.WindowsPath,
            !StereoGuitarSeparation.IsCandidate(stem.Name)))), stems.Count)
    {
    }

    internal StemMixerWindow(StemMixerSession session, string? recoveredName = null)
        : this(new StemMixer(session), session.Tracks.Length, session, recoveredName)
    {
    }

    private StemMixerWindow(StemMixer mixer, int count, StemMixerSession? session = null, string? recoveredName = null)
    {
        try
        {
            InitializeComponent();
            NumericFieldKeyboard.SetStep(LoopStartBox,0.01); NumericFieldKeyboard.SetStep(LoopEndBox,0.01);
            ResizeDeferral.Attach(this);
            _initialSession = session;
            _instrumentAnalyses = session?.InstrumentAnalyses ?? [];
            _detectionSettings = session?.Detection ?? new();
            _mixer = mixer;
            _sessionFileName = recoveredName ?? "mixagem.pandamix";
            _timingHistory = new StemTimingHistory(mixer);
            _rows = Enumerable.Range(0, count).Select(index => new TrackRow(index, _mixer.TrackAt(index))).ToArray();
            foreach (var row in _rows)
                row.UpdateTiming(_mixer.GetTiming(row.Index));
            RestoreInstrumentState(session);
            TracksList.ItemsSource = _rows;
            PositionSlider.Maximum = (double)_mixer.TotalFrames / _mixer.WaveFormat.SampleRate;
            PositionSlider.IsEnabled = PlayButton.IsEnabled = _mixer.TotalFrames > 0;
            StopButton.IsEnabled = false;
            if (session is not null)
            {
                MasterVolume.Value = session.MasterDb;
                PositionSlider.Value = Math.Min(session.Playhead, PositionSlider.Maximum);
                OutputMode.SelectedIndex = session.Wasapi ? 0 : 1;
                PlaybackBufferMode.SelectedValue = session.BufferMs.ToString(CultureInfo.InvariantCulture);
                DeviceLatencyMode.SelectedValue = session.DriverLatency;
                var export = session.ExportSettings;
                MixdownRangeBox.SelectedValue = export.ExportLoop ? "loop" : "full";
                MixdownNormalizeBox.SelectedValue = export.NormalizeDb?.ToString(CultureInfo.InvariantCulture) ?? "off";
                MixdownEncodingBox.SelectedValue = export.Encoding switch
                {
                    StemMixdown.Encoding.Pcm16 => "16",
                    StemMixdown.Encoding.Pcm24 => "24",
                    _ => "float"
                };
                if (session.Loop is { } loop)
                {
                    LoopEnabledBox.IsChecked = session.ShouldRepeat;
                    LoopStartBox.Text = loop.Start.ToString("R", CultureInfo.CurrentCulture);
                    LoopEndBox.Text = session.LoopEndsAtMixEnd ? "" : loop.End.ToString("R", CultureInfo.CurrentCulture);
                }
            }

            StatusText.Text = session is null
                ? "Marque as faixas que quer ouvir. As candidatas de guitarra começam desmarcadas."
                : recoveredName is null ? "Sessão da mesa carregada."
                    : "WAVs localizados. Use Salvar sessão para registrar os novos caminhos.";
            _displayedSecond = -1;
            UpdateTimeText();
            UpdateMixdownButtons();
            InitializeKaraoke(session?.KaraokeVocalsTrack);
            KaraokeOffsetSlider.Value = session?.KaraokeOffsetMs ?? 0;
            _maestroContext = session?.MaestroContext;
            _maestroReferences = session?.MaestroReferences ?? [];
            ApplyMaestroSummary(session?.MaestroSummary);
            InitializePackageTracking(session);
            InitializeLayoutTracking();
            InitializeMusicHistory();
            Loaded += async (_, _) => { InitializeSessionWorkspace(); await StartSessionAsync(session); RestoreMainLayout(); InitializeWorkspaceAutosave(); };
            _meterTimer.Tick += MeterTimer_Tick;
            _seekTimer.Tick += SeekTimer_Tick;
            PositionSlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(PositionDragStarted));
            PositionSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(PositionDragCompleted));
        }
        catch
        {
            mixer.Dispose();
            throw;
        }
    }

    private async void SaveSession_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = SessionFilter, DefaultExt = StemMixerSession.Extension, FileName = _sessionFileName };
        if (dialog.ShowDialog(DialogOwner) != true) return;

        SaveSessionButton.IsEnabled = false;
        try
        {
            var export = SelectedExportSettings;
            var repeat = LoopEnabledBox.IsChecked == true;
            var automaticEnd = string.IsNullOrWhiteSpace(LoopEndBox.Text);
            var hasMarkers = repeat || export.ExportLoop || !automaticEnd
                || !TrySeconds(LoopStartBox.Text, out var start) || start != 0;
            var loop = hasMarkers ? ReadLoop(exportRange: true) : null;
            loop?.Resolve(_mixer);
            var session = _mixer.CaptureSession(PositionSlider.Value, OutputMode.SelectedIndex == 0,
                SelectedBufferMs, DeviceLatencyMode.SelectedValue as string ?? "default") with
            {
                Loop = loop,
                RepeatLoop = repeat,
                LoopEndsAtMixEnd = loop is not null && automaticEnd,
                Export = export,
                KaraokeOffsetMs = _karaokeOffsetMs,
                KaraokeVocalsTrack = _vocalsTrackIndex >= 0 ? _vocalsTrackIndex : null,
                Detection = _detectionSettings,
                InstrumentAnalyses = new(_instrumentAnalyses), InstrumentHistory = _instrumentHistory.ToDictionary(p => p.Key, p => p.Value.ToList()),
                ChordReplacements = new(_chordReplacements), SongParts = _songParts, SongPartsStale = _songPartsStale, Review = _eventReview.Clone()
            };
            await session.SaveAsync(dialog.FileName);
            StatusText.Text = "Sessão salva. Ela guarda os ajustes aplicados e as referências aos WAVs.";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or FormatException or NotSupportedException)
        {
            StatusText.Text = $"Não foi possível salvar a sessão. {error.Message}";
        }
        finally { SaveSessionButton.IsEnabled = true; }
    }

    private int SelectedBufferMs => PlaybackBufferMode.SelectedValue switch { "120" => 120, "400" => 400, _ => 200 };

    private async void Play_Click(object sender, RoutedEventArgs e) =>
        await ChangePlaybackAsync(PositionSlider.Value < PositionSlider.Maximum ? PositionSlider.Value : 0);

    private async void Stop_Click(object sender, RoutedEventArgs e) => await ChangePlaybackAsync(null);

    private async Task ChangePlaybackAsync(double? seconds, string? finalMessage = null)
    {
        if (_closing && seconds.HasValue) return;
        if (seconds.HasValue && (_mixdownCancellation is not null || _chordCancellation is not null)) return;
        StemLoopFrames? loop = null;
        if (seconds.HasValue)
        {
            try { loop = ReadLoop()?.Resolve(_mixer); }
            catch (ArgumentException error) { StatusText.Text = error.Message; return; }
        }

        var request = ++_request;
        if (seconds.HasValue && _waveformLoad is not null) CancelWaveformLoad();
        var wasapi = OutputMode.SelectedIndex == 0;
        var bufferMs = SelectedBufferMs;
        var latency = (DeviceLatencyMode.SelectedValue as string, wasapi) switch
        {
            ("low", true) => 40,
            ("low", false) => 60,
            ("stable", true) => 150,
            ("stable", false) => 200,
            (_, true) => 80,
            _ => 100
        };
        _playingRequested = seconds.HasValue;
        _meterTimer.Stop();
        _karaokeTimer.Stop();
        _seekTimer.Stop();
        OutputMode.IsEnabled = PlaybackBufferMode.IsEnabled = DeviceLatencyMode.IsEnabled = PlayButton.IsEnabled = false;
        StopButton.IsEnabled = _playingRequested;
        UpdateTimingButtons();
        UpdateMixdownButtons();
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
            if (seconds is not double position || (loop is null && position >= PositionSlider.Maximum))
            {
                StatusText.Text = finalMessage ?? (seconds.HasValue ? "Fim da mixagem." : "Mixagem parada.");
                return;
            }
            if (position <= 0.1)
            {
                _vocalScoring.Reset();
                _sungTrail.Clear();
            }

            var requestedFrame = _mixer.FrameAt(position);
            _startFrame = await Task.Run(() => _mixer.SeekFrame(loop?.StartAt(requestedFrame) ?? requestedFrame));
            if (request != _request) return;

            _activeLoop = loop;
            ISampleProvider source = loop is { } range
                ? new LoopSampleProvider(_mixer, range.Count, () => _mixer.RewindTo(range.First), range.End - _startFrame)
                : _mixer;
            DisplayPosition((double)_startFrame / _mixer.WaveFormat.SampleRate);
            var next = _buffer = new BufferedStemPlayback(source, bufferMs);
            await next.Ready;
            if (request != _request) return;

            _output = await Task.Run<IWavePlayer>(() =>
            {
                IWavePlayer device = wasapi
                    ? new WasapiOut(AudioClientShareMode.Shared, true, latency)
                    : new WaveOutEvent { DesiredLatency = latency, NumberOfBuffers = 3 };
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
            var outputName = wasapi ? "WASAPI compartilhado" : "WaveOut";
            StatusText.Text = loop.HasValue ? $"Repetindo trecho por {outputName}." : $"Reproduzindo por {outputName}.";
            _meterTimer.Start();
            StartKaraokeTimerIfActive();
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
                OutputMode.IsEnabled = PlaybackBufferMode.IsEnabled = DeviceLatencyMode.IsEnabled = !_playingRequested && !_closing;
                PlayButton.IsEnabled = !_closing && _mixer.TotalFrames > 0;
                StopButton.IsEnabled = _playingRequested && !_closing;
            }
            _switchGate.Release();
            UpdateTimingButtons();
            UpdateMixdownButtons();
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
        if (!CanEditTiming)
        {
            StatusText.Text = "Pare a mixagem antes de aplicar o corte ou deslocamento.";
            return;
        }

        if (!TrySeconds(row.Offset, out var offset) || !TrySeconds(row.TrimStart, out var start)
            || !TrySeconds(row.TrimEnd, out var end) || !TrySeconds(row.FadeIn, out var fadeIn)
            || !TrySeconds(row.FadeOut, out var fadeOut))
        {
            StatusText.Text = "Informe a posição, os cortes e os fades em segundos.";
            return;
        }

        try
        {
            _timingHistory.Apply(row.Index, new StemTrackTiming(start, end, offset, fadeIn, fadeOut));
            UpdateAppliedTiming(row.Index);
            StatusText.Text = $"Posição, cortes e fades aplicados a {row.Track.Name}.";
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
        UpdateWaveformCursor();
        if (!_playingRequested || _draggingPosition)
            UpdateKaraokeDisplayForPosition(e.NewValue);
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
        if (ResizeDeferral.IsActive(DialogOwner)) return;
        if (_buffer is not { } buffer) return;
        var now = Stopwatch.GetTimestamp();
        _maxUiInterval = Math.Max(_maxUiInterval, Stopwatch.GetElapsedTime(_lastMeterTick, now).TotalMilliseconds);
        _lastMeterTick = now;
        if (!_draggingPosition && !_seekTimer.IsEnabled)
        {
            var played = buffer.PlayedFrames;
            var frame = _activeLoop?.PositionAfter(_startFrame, played) ?? _startFrame + played;
            DisplayPosition((double)frame / _mixer.WaveFormat.SampleRate);
        }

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
        var hasPendingWork = _output is not null || _buffer is not null || _switchGate.CurrentCount == 0
            || _mixdownTask is { IsCompleted: false } || _waveformTask is { IsCompleted: false }
            || _karaokeTask is { IsCompleted: false } || _pitchTask is { IsCompleted: false }
            || _packageSaveTask is { IsCompleted: false } || _chordTask is { IsCompleted: false }
            || _workspaceTask is { IsCompleted: false } || _hostedSessions.Any(s => !s._closed)
            || (_sessionTabs is not null && !IsEmbeddedSession && !_workspaceSavedForClose) || _packageImportTask is { IsCompleted: false } || _eventEditors.Count > 0;
        if (e.Cancel || !hasPendingWork) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        _closeAfterPlayback = CloseAfterPlaybackAsync();
    }

    internal Task<bool> RequestCloseAsync()
    {
        if (!_closed && _closeAfterPlayback is null) Close();
        return _closeAfterPlayback ?? Task.FromResult(_closed);
    }

    private async Task<bool> CloseAfterPlaybackAsync()
    {
        try
        {
            await Dispatcher.Yield();
            _workspaceCancellation?.Cancel();
            if (_workspaceTask is { } workspaceTask) { try { await workspaceTask; } catch { } }
            _mixdownCancellation?.Cancel();
            CancelWaveformLoad();
            CancelKaraokeWork();
            await ChangePlaybackAsync(null);
            if (_mixdownTask is { } mixdownTask)
            {
                try { await mixdownTask; }
                catch { }
            }
            if (_waveformTask is { } waveformTask)
            {
                try { await waveformTask; }
                catch { }
            }
            if (_karaokeTask is { } karaokeTask)
            {
                try { await karaokeTask; }
                catch { }
            }
            if (_pitchTask is { } pitchTask)
            {
                try { await pitchTask; }
                catch { }
            }
            if (_chordTask is { } chordTask)
            {
                try { await chordTask; }
                catch { }
            }
            if (_packageSaveTask is { } packageSaveTask)
            {
                try { await packageSaveTask; }
                catch { }
            }
            try
            {
                foreach (var editor in _eventEditors.Values.ToArray()) await editor.StopWorkAsync();
                CaptureEditorDrafts();
            }
            catch (FormatException error) { KaraokeStatusText.Text = error.Message; return false; }
            if (!IsEmbeddedSession && _sessionTabs is not null && !_workspaceSavedForClose)
            {
                try
                {
                    foreach (var session in _hostedSessions.ToArray()) await session.PrepareWorkspaceSnapshotAsync();
                    await PrepareWorkspaceSnapshotAsync();
                    if (_workspaceSnapshotTask is { } autosave) { try { await autosave; } catch { } }
                    await SaveWorkspaceAsync();
                    _workspaceSavedForClose = true;
                }
                catch (Exception error)
                {
                    _workspaceStatus!.Text = $"Não foi possível salvar as abas. A janela continua aberta: {error.Message}";
                    return false;
                }
            }
            foreach (var session in _hostedSessions.ToArray()) await session.RequestCloseAsync();
            Close();
            return _closed;
        }
        finally
        {
            _closeAfterPlayback = null;
            _closing = false;
            if (!_closed)
            {
                OutputMode.IsEnabled = PlaybackBufferMode.IsEnabled = DeviceLatencyMode.IsEnabled = !_playingRequested;
                PlayButton.IsEnabled = _mixer.TotalFrames > 0;
                StopButton.IsEnabled = _playingRequested;
                UpdatePackageCommands(); UpdateTimingButtons(); UpdateMixdownButtons();
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        foreach (var editor in _eventEditors.Values.ToArray()) editor.Close();
        _eventEditors.Clear();
        _workspaceAutosave.Stop();
        _maestroWindow?.Close();
        foreach (var track in _packageObservedTracks) track.PropertyChanged -= PackageTrackChanged;
        _libraryLoad?.Cancel();
        _meterTimer.Stop();
        _karaokeTimer.Stop();
        _seekTimer.Stop();
        _vocalMonitor.Dispose();
        CancelWaveformLoad();
        CancelKaraokeWork();
        var mixdown = _mixdownCancellation;
        _mixdownCancellation = null;
        mixdown?.Cancel();
        _mixer.Dispose();
        _switchGate.Dispose();
        base.OnClosed(e);
    }

    private sealed class TrackRow(int index, StemMixTrack track) : INotifyPropertyChanged
    {
        private float _peak;

        internal int Index { get; } = index;
        public StemMixTrack Track { get; } = track;
        private bool _waveformExpanded, _timingExpanded, _cardExpanded = true;
        public bool WaveformExpanded { get => _waveformExpanded; set { if (_waveformExpanded == value) return; _waveformExpanded = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WaveformExpanded))); } }
        public bool TimingExpanded { get => _timingExpanded; set { if (_timingExpanded == value) return; _timingExpanded = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TimingExpanded))); } }
        public bool CardExpanded { get => _cardExpanded; set { if (_cardExpanded == value) return; _cardExpanded = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CardExpanded))); } }
        public string Offset { get; set; } = "0";
        public string TrimStart { get; set; } = "0";
        public string TrimEnd { get; set; } = "";
        public string FadeIn { get; set; } = "0";
        public string FadeOut { get; set; } = "0";
        internal void UpdateTiming(StemTrackTiming timing)
        {
            TrimStart = timing.Start.ToString("R", CultureInfo.CurrentCulture);
            TrimEnd = timing.End.ToString("R", CultureInfo.CurrentCulture);
            Offset = timing.Offset.ToString("R", CultureInfo.CurrentCulture);
            FadeIn = timing.FadeIn.ToString("R", CultureInfo.CurrentCulture);
            FadeOut = timing.FadeOut.ToString("R", CultureInfo.CurrentCulture);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TrimStart)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TrimEnd)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Offset)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FadeIn)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FadeOut)));
        }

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
