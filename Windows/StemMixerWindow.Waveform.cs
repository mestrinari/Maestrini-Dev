using System.Globalization;
using System.IO;
using System.Windows.Shapes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private void WaveformSection_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Expander expander) return;
        ResizableSections.Enable(expander, 260);
        var key = expander.DataContext is TrackRow row ? "wave:" + row.Track.Id : expander.Name;
        RestoreLayoutSection(_viewLayout, key, expander);
        if (expander.Tag is string) return; expander.Tag = key;
        var originalLayout = _viewLayout;
        if (expander.DataContext is TrackRow) expander.Unloaded += (_, _) => SaveLayoutSection(originalLayout, key, expander);
        expander.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent, new System.Windows.Controls.Primitives.DragCompletedEventHandler((_, _) => SaveLayoutSection(_viewLayout, key, expander)));
    }
    private readonly HashSet<InstrumentWaveformView> _inlineWaveforms = [];
    private void InlineWaveform_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not InstrumentWaveformView view || view.DataContext is not TrackRow row) return;
        _inlineWaveforms.Add(view);
        if (_viewLayout.Waves.TryGetValue(row.Track.Id, out var savedView)) view.RestoreView(savedView);
        SynchronizeWaveDisplay(row.Track.Id, view);
        var connected = view.Tag is not null;
        view.Tag = row;
        view.SetEvents(EnsureEventReview(row.Track.Id).Events.Select(e => { var copy = e.Clone(); if (copy.Kind == "chord") copy.Label = DisplayChord(copy.Label); return copy; }));
        if (connected) return;
        ConfigureWaveSnap(row.Track.Id,view,EnsureEventReview(row.Track.Id).TimeBase);
        var originalViewLayout = _viewLayout;
        view.WordVisibilityChanged += words => { if (view.Tag is TrackRow current) WaveWordVisibilityChanged(current.Track.Id, view, words); };
        view.DeleteEvent += id => { if (view.Tag is TrackRow current) { OpenEventReview(current.Track.Id, null, id); if (_eventEditors.TryGetValue(current.Track.Id, out var editor)) editor.DeleteSelectedEvents(); } };
        view.EventVisibilityChanged += (notes, chords, beats) => { if (view.Tag is TrackRow current) WaveEventVisibilityChanged(current.Track.Id, view, notes, chords, beats); };
        view.ViewChanged += () => { if (view.Tag is TrackRow current) { _viewLayout.Waves[current.Track.Id] = view.CaptureView(); MarkPackageChanged(); } };
        view.Unloaded += (_, _) => { if (view.Tag is TrackRow current) originalViewLayout.Waves[current.Track.Id] = view.CaptureView(); _inlineWaveforms.Remove(view); };
        view.Seek += seconds => { if (view.Tag is TrackRow current && _mixer.GetTiming(current.Index).ToTimeline(seconds) is double position) SeekToKaraokePosition(position); };
        view.EditEvent += id =>
        {
            if (view.Tag is not TrackRow current) return;
            var item = EnsureEventReview(current.Track.Id).Events.FirstOrDefault(e => e.Id == id);
            OpenEventReview(current.Track.Id, item?.Start, id);
        };
    }
    private void ToggleInlineWaveform_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button) return;
        if (button.DataContext is TrackRow row) { row.CardExpanded = true; row.WaveformExpanded = !row.WaveformExpanded; }
    }
    private static IEnumerable<InstrumentWaveformView> FindInlineWaves(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is InstrumentWaveformView view) yield return view;
            else foreach (var nested in FindInlineWaves(child)) yield return nested;
        }
    }
    private StemWaveform? _waveform;
    private TrackRow? _waveformTrack;
    private CancellationTokenSource? _waveformLoad;
    private Task? _waveformTask;

    private bool CanEditTiming => !_closing && !_playingRequested && _output is null && _buffer is null && _mixdownCancellation is null && _chordCancellation is null && _switchGate.CurrentCount > 0;

    private void UpdateTimingButtons()
    {
        UndoTimingButton.IsEnabled = CanEditTiming && _timingHistory.CanUndo;
        RedoTimingButton.IsEnabled = CanEditTiming && _timingHistory.CanRedo;
    }

    private void UndoTiming_Click(object sender, RoutedEventArgs e)
    {
        if (!CanEditTiming || !_timingHistory.CanUndo) return;
        UpdateAppliedTiming(_timingHistory.Undo());
        StatusText.Text = "Edição de faixa desfeita.";
    }

    private void RedoTiming_Click(object sender, RoutedEventArgs e)
    {
        if (!CanEditTiming || !_timingHistory.CanRedo) return;
        UpdateAppliedTiming(_timingHistory.Redo());
        StatusText.Text = "Edição de faixa refeita.";
    }

    private void UpdateAppliedTiming(int index)
    {
        if (_songParts is not null) _songPartsStale = true;
        MarkPackageChanged();
        InvalidateTimelineHarmony();
        _rows[index].UpdateTiming(_mixer.GetTiming(index));
        PositionSlider.Maximum = (double)_mixer.TotalFrames / _mixer.WaveFormat.SampleRate;
        _displayedSecond = -1;
        UpdateTimeText();
        UpdateTimingButtons();
        UpdateMixdownButtons();
        if (_waveformTrack?.Index == index) UpdateWaveformTrim();
        else UpdateWaveformLoopMarkers();
    }

    private async void ShowWaveform_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TrackRow row }) return;
        if (ReferenceEquals(_waveformTrack, row) && _waveform is not null)
        {
            WaveformPanel.Visibility = Visibility.Visible;
            UpdateWaveformTrim();
            return;
        }
        if (!CanEditTiming)
        {
            StatusText.Text = "Pare a mixagem para carregar a forma de onda de outra faixa.";
            return;
        }

        CancelWaveformLoad();
        var request = _waveformLoad = new CancellationTokenSource();
        _waveform = null;
        _waveformTrack = row;
        WaveformPanel.Visibility = Visibility.Visible;
        WaveformView.Visibility = Visibility.Collapsed;
        WaveformTitle.Text = row.Track.Name;
        WaveformLegend.Text = "Lendo os picos do WAV…";
        try
        {
            var token = request.Token;
            var loadTask = Task.Run(() => StemWaveform.Read(row.Track.Path, 640, token), token);
            _waveformTask = loadTask;
            var waveform = await loadTask;
            if (!ReferenceEquals(_waveformLoad, request)) return;
            _waveform = waveform;
            if (waveform.Peaks.Length == 0)
            {
                WaveformLegend.Text = "Este WAV não contém amostras.";
                return;
            }
            DrawWaveform(waveform);
            WaveformView.Visibility = Visibility.Visible;
            UpdateWaveformTrim();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or InvalidDataException or ArgumentException)
        {
            if (ReferenceEquals(_waveformLoad, request)) WaveformLegend.Text = error.Message;
        }
        finally
        {
            if (ReferenceEquals(_waveformLoad, request)) _waveformLoad = null;
            request.Dispose();
        }
    }

    private void DrawWaveform(StemWaveform waveform)
    {
        var geometry = new StreamGeometry();
        var half = WaveformPlot.Height / 2;
        using (var context = geometry.Open())
        {
            for (var i = 0; i < waveform.Peaks.Length; i++)
            {
                var x = (i + 0.5) / waveform.Peaks.Length * WaveformPlot.Width;
                var peak = waveform.Peaks[i];
                context.BeginFigure(new Point(x, half * (1 - peak.Maximum)), false, false);
                context.LineTo(new Point(x, half * (1 - peak.Minimum)), true, false);
            }
        }
        geometry.Freeze();
        WaveformPath.Data = geometry;
    }

    private void UpdateWaveformTrim()
    {
        if (_waveform is not { Duration: > 0 } || _waveformTrack is not { } row) return;
        var timing = _mixer.GetTiming(row.Index);
        Canvas.SetLeft(WaveformTrim, WaveformX(timing.Start));
        WaveformTrim.Width = Math.Max(0, WaveformX(timing.End) - WaveformX(timing.Start));
        Canvas.SetLeft(WaveformFadeIn, WaveformX(timing.Start));
        WaveformFadeIn.Width = Math.Max(0, WaveformX(timing.Start + timing.FadeIn) - WaveformX(timing.Start));
        Canvas.SetLeft(WaveformFadeOut, WaveformX(timing.End - timing.FadeOut));
        WaveformFadeOut.Width = Math.Max(0, WaveformX(timing.End) - WaveformX(timing.End - timing.FadeOut));
        WaveformLegend.Text = $"Trecho ativo no WAV {timing.Start:0.###}–{timing.End:0.###} s · Posição na mesa {timing.Offset:0.###} s"
            + (timing.FadeIn > 0 || timing.FadeOut > 0 ? $" · Fades {timing.FadeIn:0.###} / {timing.FadeOut:0.###} s" : "");
        UpdateWaveformCursor();
        UpdateWaveformLoopMarkers();
    }

    private void UpdateWaveformCursor()
    {
        var audible = CurrentKaraokeTimelinePosition();
        _masterWaveView?.SetPosition(audible);
        foreach (var view in _inlineWaveforms)
            if (view.Tag is TrackRow track) view.SetPosition(_mixer.GetTiming(track.Index).ToSource(audible));
        if (_waveform is not { Duration: > 0 } || _waveformTrack is not { } row) return;
        var timing = _mixer.GetTiming(row.Index);
        SetWaveformMarker(WaveformCursor, timing.ToSource(PositionSlider.Value));
    }

    private double WaveformX(double sourceTime) => Math.Clamp(sourceTime / _waveform!.Duration, 0, 1) * WaveformPlot.Width;

    private void WaveformPlot_Click(object sender, MouseButtonEventArgs e)
    {
        if (_waveform is not { Duration: > 0 } waveform || _waveformTrack is not { } row) return;
        var fraction = Math.Clamp(e.GetPosition(WaveformPlot).X / WaveformPlot.Width, 0, 1);
        var sourceTime = fraction * waveform.Duration;
        var timing = _mixer.GetTiming(row.Index);
        var tool = WaveformToolBox.SelectedValue as string;

        if (tool is null or "seek")
        {
            if (timing.ToTimeline(sourceTime) is double position) PositionSlider.Value = position;
            return;
        }

        if (!CanEditTiming)
        {
            StatusText.Text = "Pare a mixagem antes de editar os marcadores.";
            return;
        }

        try
        {
            if (tool is "trim-start" or "trim-end")
            {
                _timingHistory.Apply(row.Index, timing.WithCut(sourceTime, start: tool == "trim-start"));
                UpdateAppliedTiming(row.Index);
                StatusText.Text = "Corte aplicado pela forma de onda.";
                return;
            }

            if (timing.ToTimeline(sourceTime, includeEnd: true) is not double timelineTime)
            {
                StatusText.Text = "Marque o loop dentro do trecho ativo da faixa.";
                return;
            }

            var start = tool == "loop-start";
            var region = ReadLoop(exportRange: true, startOverride: start ? timelineTime : null,
                endOverride: start ? null : timelineTime)!;
            region.Resolve(_mixer);
            var box = start ? LoopStartBox : LoopEndBox;
            box.Text = timelineTime.ToString("R", CultureInfo.CurrentCulture);
            StatusText.Text = start ? "Início do loop marcado." : "Fim do loop marcado.";
        }
        catch (ArgumentException error)
        {
            StatusText.Text = error.Message.Split(Environment.NewLine)[0];
        }
    }

    private void WaveformLoopMarker_Changed(object sender, TextChangedEventArgs e) => UpdateWaveformLoopMarkers();

    private void UpdateWaveformLoopMarkers()
    {
        if (_waveform is not { Duration: > 0 } || _waveformTrack is not { } row) return;
        var timing = _mixer.GetTiming(row.Index);
        SetWaveformMarker(WaveformLoopStart, TrySeconds(LoopStartBox.Text, out var start) ? timing.ToSource(start) : null);
        SetWaveformMarker(WaveformLoopEnd, TrySeconds(LoopEndBox.Text, out var end) ? timing.ToSource(end) : null);
    }

    private void SetWaveformMarker(Rectangle marker, double? sourceTime)
    {
        marker.Visibility = sourceTime.HasValue ? Visibility.Visible : Visibility.Collapsed;
        if (sourceTime is double position)
            Canvas.SetLeft(marker, Math.Clamp(WaveformX(position), 0, WaveformPlot.Width - marker.Width));
    }

    private void CloseWaveform_Click(object sender, RoutedEventArgs e)
    {
        CancelWaveformLoad();
        WaveformPanel.Visibility = Visibility.Collapsed;
    }

    private void CancelWaveformLoad()
    {
        if (_waveformLoad is not { } request) return;
        _waveformLoad = null;
        request.Cancel();
        WaveformLegend.Text = "Forma de onda interrompida. Abra a faixa com a reprodução parada.";
    }
}
