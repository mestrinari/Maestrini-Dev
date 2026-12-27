using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MaestriniDev.Services.MusicTutor;
namespace MaestriniDev.Windows;
public partial class StemMixerWindow
{
    private (double Start, double End)? _selectedPitchRange;
    private double _pitchWindowStart, _pitchWindowEnd;
    private void ReviewVoice_Click(object sender, RoutedEventArgs e)
    {
        if (_vocalsTrackIndex < 0) { KaraokeStatusText.Text = "Selecione uma sessão com trilha de voz."; return; }
        OpenEventReview(_rows[_vocalsTrackIndex].Track.Id, _mixer.GetTiming(_vocalsTrackIndex).ToSource(PositionSlider.Value));
    }
    private void ReviewInstrument_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TrackRow row }) OpenEventReview(row.Track.Id, _mixer.GetTiming(row.Index).ToSource(PositionSlider.Value));
    }
    private void VocalPitchPlot_Click(object sender, MouseButtonEventArgs e)
    {
        if (_vocalsTrackIndex < 0 || _pitchWindowEnd <= _pitchWindowStart) return;
        var source = _pitchWindowStart + Math.Clamp(e.GetPosition(KaraokePitchCanvas).X / Math.Max(1, KaraokePitchCanvas.ActualWidth), 0, 1) * (_pitchWindowEnd - _pitchWindowStart);
        OpenEventReview(_rows[_vocalsTrackIndex].Track.Id, source); e.Handled = true;
    }
    private void SelectWordPitchRange(double source)
    {
        var word = _karaokeDoc?.Lines.SelectMany(line => line.Words).FirstOrDefault(word => Math.Abs(word.Start - source) < 0.001);
        _selectedPitchRange = word is null ? null : (word.Start, word.End);
    }
}
