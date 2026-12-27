using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private bool _combinedDirty = true;
    private readonly List<(Button Button, double Start, double End)> _combinedWords = [];
    private Button? _combinedActive;
    private void CombinedLyrics_VisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    { if (e.NewValue is true && _rows is not null) RebuildCombinedLyrics(); }
    private void InvalidateCombinedLyrics()
    {
        _combinedDirty = true;
        if (CombinedLyricsPanel?.IsVisible == true && !ResizeDeferral.IsActive(DialogOwner)) RebuildCombinedLyrics();
    }
    private void RebuildCombinedLyrics()
    {
        if (!_combinedDirty || CombinedLyricsPanel is null || !CombinedLyricsPanel.IsVisible) return;
        _combinedDirty = false; _combinedWords.Clear(); _combinedActive = null; CombinedLyricsPanel.Children.Clear();
        var chords = _chordStale ? [] : ArrangementEvents(-1);
        if (_karaokeDoc is null) { CombinedLyricsPanel.Children.Add(new TextBlock { Text = "Importe uma letra para combinar com os acordes." }); return; }
        double Timeline(double t) => _vocalsTrackIndex >= 0 ? _mixer.GetTiming(_vocalsTrackIndex).ToTimeline(t, includeEnd: true) ?? double.NaN : t;
        CombinedLyricsPanel.Children.Add(ChordLyricPresentation.Legend());
        foreach (var line in _karaokeDoc.Lines)
        {
            var row = ChordLyricPresentation.Row();
            var words = line.Words.Count == 0 ? new[] { new KaraokeWord(line.Text, line.Start, line.End) } : line.Words.ToArray();
            for (var i = 0; i < words.Length; i++)
            {
                var word = words[i]; var start = Timeline(word.Start); var end = Timeline(word.End);
                var until = i + 1 < words.Length ? Timeline(words[i + 1].Start) : Timeline(line.End);
                var attached = chords.Where(c => c.StartSeconds >= (i == 0 ? Timeline(line.Start) : start) && c.StartSeconds < until);
                if (i == 0 && chords.LastOrDefault(c => c.StartSeconds < start && c.EndSeconds > start) is { } carried) attached = attached.Prepend(carried);
                var (cell, lyric) = ChordLyricPresentation.Cell(word.Text, attached.Distinct().Select(c => (DisplayChord(c.Chord), c.StartSeconds)),
                    SeekToKaraokePosition, () => SeekToKaraokeWord(word.Start));
                row.Children.Add(cell);
                _combinedWords.Add((lyric, start, end));
            }
            CombinedLyricsPanel.Children.Add(row);
        }
        UpdateCombinedPlayback(PositionSlider.Value);
    }
    private void UpdateCombinedPlayback(double time)
    {
        if (CombinedLyricsPanel?.IsVisible != true || ResizeDeferral.IsActive(DialogOwner)) return;
        var current = _combinedWords.FirstOrDefault(w => time >= w.Start && time < w.End).Button;
        if (ReferenceEquals(current, _combinedActive)) return;
        if (_combinedActive is not null) ChordLyricPresentation.Highlight(_combinedActive, false);
        _combinedActive = current;
        if (current is not null) { ChordLyricPresentation.Highlight(current, true); current.BringIntoView(); }
    }
}
