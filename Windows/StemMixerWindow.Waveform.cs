using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private StemWaveform? _waveform;
    private TrackRow? _waveformTrack;
    private CancellationTokenSource? _waveformLoad;

    private bool CanEditTiming => !_closing && !_playingRequested && _output is null && _buffer is null && _mixdownCancellation is null && _switchGate.CurrentCount > 0;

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
        _rows[index].UpdateTiming(_mixer.GetTiming(index));
        PositionSlider.Maximum = (double)_mixer.TotalFrames / _mixer.WaveFormat.SampleRate;
        _displayedSecond = -1;
        UpdateTimeText();
        UpdateTimingButtons();
        UpdateMixdownButtons();
        if (_waveformTrack?.Index == index) UpdateWaveformTrim();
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
            var waveform = await Task.Run(() => StemWaveform.Read(row.Track.Path, 640, token), token);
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
    }

    private void UpdateWaveformCursor()
    {
        if (_waveform is not { Duration: > 0 } || _waveformTrack is not { } row) return;
        var timing = _mixer.GetTiming(row.Index);
        var position = PositionSlider.Value - timing.Offset + timing.Start;
        WaveformCursor.Visibility = position < timing.Start || position > timing.End ? Visibility.Collapsed : Visibility.Visible;
        Canvas.SetLeft(WaveformCursor, Math.Clamp(WaveformX(position), 0, WaveformPlot.Width - WaveformCursor.Width));
    }

    private double WaveformX(double sourceTime) => Math.Clamp(sourceTime / _waveform!.Duration, 0, 1) * WaveformPlot.Width;

    private void WaveformPlot_Click(object sender, MouseButtonEventArgs e)
    {
        if (_waveform is not { Duration: > 0 } waveform || _waveformTrack is not { } row) return;
        var sourceTime = e.GetPosition(WaveformPlot).X / WaveformPlot.Width * waveform.Duration;
        var timing = _mixer.GetTiming(row.Index);
        if (sourceTime >= timing.Start && sourceTime < timing.End)
            PositionSlider.Value = timing.Offset + sourceTime - timing.Start;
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
