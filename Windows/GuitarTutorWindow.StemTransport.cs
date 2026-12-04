using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;
using NAudio.Wave;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private readonly DispatcherTimer _stemProgressTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _stemSeekTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private double _stemPlaybackStart;
    private bool _updatingStemPosition;

    private void StemsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StemTimeSlider is null || StemsListBox is null) return;
        if (_audioPreview == AudioPreview.Stem) StopAudioPlayback();

        var duration = 0d;
        if (StemsListBox.SelectedItem is StemFileInfo stem)
        {
            try
            {
                using var reader = new WaveFileReader(stem.WindowsPath);
                duration = reader.TotalTime.TotalSeconds;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or FormatException)
            {
                // Playback reports the error if the user tries to open the selected file.
            }
        }

        StemTimeSlider.Value = 0;
        StemTimeSlider.Maximum = duration;
        UpdateStemTimeText();
        UpdateButtons();
    }

    private void StemTimeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateStemTimeText();
        if (_updatingStemPosition || _audioPreview != AudioPreview.Stem || !IsIdle) return;

        _stemSeekTimer.Stop();
        _stemSeekTimer.Start();
    }

    private void SeekStemTimer_Tick(object? sender, EventArgs e)
    {
        _stemSeekTimer.Stop();
        if (_audioPreview != AudioPreview.Stem || !IsIdle ||
            StemsListBox.SelectedItem is not StemFileInfo stem) return;

        if (StemTimeSlider.Value >= StemTimeSlider.Maximum)
        {
            StopAudioPlayback();
            StatusText.Text = $"Fim do stem '{stem.Name}'.";
            UpdateButtons();
            return;
        }

        StartAudioPlayback(stem.WindowsPath, $"stem '{stem.Name}'", stemStartSeconds: StemTimeSlider.Value);
    }

    private void StemProgressTimer_Tick(object? sender, EventArgs e)
    {
        if (_stemSeekTimer.IsEnabled || _audioPreview != AudioPreview.Stem ||
            _audioOutput is not WaveOutEvent output || _audioReader is not { } reader) return;

        try
        {
            SetStemPosition(_stemPlaybackStart + output.GetPosition() / (double)reader.WaveFormat.AverageBytesPerSecond);
        }
        catch (Exception error) when (error is InvalidOperationException or NAudio.MmException)
        {
            _stemProgressTimer.Stop();
        }
    }

    private void SetStemPosition(double seconds)
    {
        _updatingStemPosition = true;
        try { StemTimeSlider.Value = seconds; }
        finally { _updatingStemPosition = false; }
    }

    private void UpdateStemTimeText()
    {
        if (StemTimeText is null) return;
        StemTimeText.Text = $"{FormatStemTime(StemTimeSlider.Value)} / {FormatStemTime(StemTimeSlider.Maximum)}";
    }

    private static string FormatStemTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        return $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }
}
