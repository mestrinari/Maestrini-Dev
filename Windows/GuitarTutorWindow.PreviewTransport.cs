using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor.Rhythm;
using NAudio.Wave;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private readonly DispatcherTimer _beatPreviewTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private BeatPreviewPosition? _beatPreviewPosition;

    private void PauseBeatGuide_Click(object sender, RoutedEventArgs e)
    {
        if (_closeRequested || _audioPreview != AudioPreview.BeatGuide || _audioOutput is not WaveOutEvent output)
            return;

        try
        {
            if (output.PlaybackState == PlaybackState.Playing)
            {
                output.Pause();
                _beatPreviewTimer.Stop();
                RefreshBeatPreviewPosition();
                if (_operation is null) StatusText.Text = "Prévia pausada.";
            }
            else if (output.PlaybackState == PlaybackState.Paused)
            {
                output.Play();
                _beatPreviewTimer.Start();
                if (_operation is null) StatusText.Text = "Prévia retomada.";
            }
        }
        catch (Exception error) when (error is InvalidOperationException or NAudio.MmException)
        {
            StopAudioPlayback();
            if (_operation is null) StatusText.Text = $"Falha no controle da prévia: {error.Message}";
        }
        UpdateButtons();
    }

    private void BeatPreviewTimer_Tick(object? sender, EventArgs e) => RefreshBeatPreviewPosition();

    private bool CanMarkBeatPreview => !_closeRequested && _operation is null
        && _audioPreview == AudioPreview.BeatGuide && _beatPreviewPosition is not null
        && _audioOutput?.PlaybackState is PlaybackState.Playing or PlaybackState.Paused;

    private void MarkBeatPreviewStart_Click(object sender, RoutedEventArgs e) => MarkCurrentBeatPreviewPosition(markStart: true);

    private void MarkBeatPreviewEnd_Click(object sender, RoutedEventArgs e) => MarkCurrentBeatPreviewPosition(markStart: false);

    private void MarkCurrentBeatPreviewPosition(bool markStart)
    {
        if (!CanMarkBeatPreview || !TryReadBeatPreviewPosition(out var seconds, out var countInPulse)) return;
        if (countInPulse > 0)
        {
            StatusText.Text = "Aguarde o início da gravação para marcar o trecho.";
            return;
        }
        ApplyBeatPreviewMarker(markStart, seconds);
    }

    internal bool ApplyBeatPreviewMarker(bool markStart, double seconds)
    {
        if (!HasExportableBeats) return false;

        var markers = new BeatPreviewMarkers(BeatPreviewStart.Value, BeatPreviewEnd.Value, BeatPreviewLoop.IsChecked == true);
        var updated = markStart
            ? markers.MarkStart(seconds, BeatPreviewStart.Maximum)
            : markers.MarkEnd(seconds, BeatPreviewEnd.Maximum);
        if (updated is not { } result)
        {
            StatusText.Text = markStart
                ? "Marque um início válido, pelo menos 0,1 s antes do fim se a repetição estiver ativa."
                : "Marque um fim pelo menos 0,1 s depois do início.";
            return false;
        }

        BeatPreviewStart.Value = result.Start;
        BeatPreviewEnd.Value = result.End;
        BeatPreviewLoop.IsChecked = result.Repeat;
        var point = markStart ? "Início" : "Fim";
        StatusText.Text = $"{point} marcado em {FormatPreviewTime(seconds)} para a próxima prévia.";
        return true;
    }

    private void RefreshBeatPreviewPosition()
    {
        if (_beatPreviewPosition is { } position && TryReadBeatPreviewPosition(out var seconds, out var countInPulse))
            BeatPreviewPositionText.Text = countInPulse > 0
                ? $"Contagem inicial: {countInPulse}/{BeatCountInSampleProvider.Pulses}"
                : $"Posição na gravação: {FormatPreviewTime(seconds)} / {FormatPreviewTime(position.OriginalDuration)}";
    }

    private bool TryReadBeatPreviewPosition(out double seconds, out int countInPulse)
    {
        seconds = 0;
        countInPulse = 0;
        if (_beatPreviewPosition is not { } position || _audioOutput is not WaveOutEvent output)
            return false;

        try
        {
            var playedBytes = output.GetPosition();
            seconds = position.OriginalSecondsAt(playedBytes);
            countInPulse = position.CountInPulseAt(playedBytes);
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or NAudio.MmException)
        {
            _beatPreviewTimer.Stop();
            BeatPreviewPositionText.Text = "Posição da prévia indisponível.";
            return false;
        }
    }

    private static string FormatPreviewTime(double seconds) =>
        TimeSpan.FromSeconds(seconds).ToString(@"m\:ss\.f", CultureInfo.CurrentCulture);
}
