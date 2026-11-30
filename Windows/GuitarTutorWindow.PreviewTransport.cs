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

    private void RefreshBeatPreviewPosition()
    {
        if (_beatPreviewPosition is not { } position || _audioOutput is not WaveOutEvent output)
            return;

        try
        {
            var seconds = position.OriginalSecondsAt(output.GetPosition());
            BeatPreviewPositionText.Text = $"Posição na gravação: {FormatPreviewTime(seconds)} / {FormatPreviewTime(position.OriginalDuration)}";
        }
        catch (Exception error) when (error is InvalidOperationException or NAudio.MmException)
        {
            _beatPreviewTimer.Stop();
            BeatPreviewPositionText.Text = "Posição da prévia indisponível.";
        }
    }

    private static string FormatPreviewTime(double seconds) =>
        TimeSpan.FromSeconds(seconds).ToString(@"m\:ss\.f", CultureInfo.CurrentCulture);
}
