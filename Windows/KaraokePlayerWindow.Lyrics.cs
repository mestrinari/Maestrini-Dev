using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Services.MusicTutor;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class KaraokePlayerWindow
{
    private static readonly Brush Upcoming = MakeBrush("#D7E0EF");
    private static readonly Brush Sung = MakeBrush("#8AE3CD");
    private static readonly Brush DimLyrics = MakeBrush("#AAB8CC");
    private static readonly Brush ChordTextBrush = MakeBrush("#FFD166");
    private static readonly Brush PlayingChordBrush = MakeBrush("#8AE3CD");
    private readonly List<(Run Run, double Start, double End)> _timedRuns = [];
    private readonly List<(TextBlock Badge, int Index)> _chordBadges = [];
    private readonly LinearGradientBrush _syllableFill = new(
        new GradientStopCollection
        {
            new(Color.FromRgb(255, 240, 166), 0), new(Color.FromRgb(255, 240, 166), 0),
            new(Color.FromRgb(215, 224, 239), 0), new(Color.FromRgb(215, 224, 239), 1)
        }, 0);
    private KaraokeChordTimeline _playerChords = new([]);
    private IReadOnlyList<KaraokeLine> _visualLines = [];
    private bool _chordsUseTimeline;
    private int _line = -2, _chordIndex = -2;
    private double? _scrollTarget;

    private void ConfigurePlayerHarmony(StemMixerSession session)
    {
        var context = session.MaestroContext ?? session.MaestroSummary?.KnownSong;
        var harmony = context?.Harmony ?? context?.Analysis?.Harmony;
        if (session.Review.Tracks.TryGetValue("master", out var edited) && (edited.Edited || harmony is null))
        {
            _playerChords = new(edited.Stale ? [] : edited.Events.Where(e => e.Kind == "chord")
                .Select(e => new SummarizedChordSegment(e.Label, null, e.Start, e.End)));
            _chordsUseTimeline = edited.TimeBase == "timeline";
        }
        else
        {
            _playerChords = new(context?.HarmonyStale == true ? [] : harmony?.Chords ?? []);
            _chordsUseTimeline = context?.HarmonyTimeBase == "timeline";
        }
        _chordIndex = -2;
    }

    private void RebuildPlayerLyrics()
    {
        _line = -2;
        _scrollTarget = null;
        _timedRuns.Clear();
        _chordBadges.Clear();
        LyricRows.Children.Clear();
        LyricScroll.ScrollToTop();
        _visualLines = KaraokePlaybackText.DisplayLines(_song?.Lyrics);
        if (_song is not { } song) return;
        foreach (var line in _visualLines)
        {
            var row = new ContentControl
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                MinHeight = 36,
                Margin = new Thickness(4, 6, 4, 6),
                Content = InactivePhrase(song, line), Focusable = true, ToolTip = "Ir para esta frase"
            };
            row.MouseLeftButtonUp += async (_, _) => await SeekPhraseAsync(line.Start);
            row.KeyDown += async (_, args) =>
            {
                if (args.Key != Key.Enter) return;
                args.Handled = true;
                await SeekPhraseAsync(line.Start);
            };
            LyricRows.Children.Add(row);
        }
    }

    private async Task SeekPhraseAsync(double sourceTime)
    {
        if (_busy || _closing || _song is not { } song) return;
        var timeline = song.Session.KaraokeVocalsTrack is int voice
            ? song.Mixer.GetTiming(voice).ToTimeline(sourceTime) : sourceTime;
        if (timeline is null) return;
        SetPosition(timeline.Value - song.Session.KaraokeOffsetMs / 1000.0);
        await CommitSeekAsync();
    }

    private FrameworkElement InactivePhrase(Song song, KaraokeLine line)
    {
        var text = new TextBlock
        {
            Text = line.Text, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            Foreground = DimLyrics, FontSize = 23, Margin = new Thickness(0, 4, 0, 4)
        };
        if (ChordsToggle.IsChecked != true || _playerChords.Segments.Length == 0) return text;
        IEnumerable<double> wordStarts = line.Words.Count == 0 ? [line.Start] : line.Words.Select(word => word.Start);
        var names = new List<string>();
        var previous = -1;
        foreach (var start in wordStarts)
        {
            var index = ChordAtWord(song, start);
            if (index >= 0 && index != previous && PlayerChordLabel(song, index) is { Length: > 0 } name)
                names.Add(name);
            previous = index;
        }
        if (names.Count == 0) return text;
        var row = new StackPanel();
        row.Children.Add(new TextBlock { Text = string.Join("  ·  ", names), TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap, Foreground = ChordTextBrush, Margin = new Thickness(0) });
        row.Children.Add(text);
        return row;
    }

    private void ShowPosition()
    {
        static string Clock(double seconds) => $"{(int)(seconds / 60)}:{(int)seconds % 60:00}";
        TimeLabel.Text = $"{Clock(Position.Value)} / {Clock(Position.Maximum)}";
        if (_song is not { } song) return;

        var timeline = Position.Value + song.Session.KaraokeOffsetMs / 1000.0;
        var vocalTiming = song.Session.KaraokeVocalsTrack is int voice
            ? song.Mixer.GetTiming(voice) : (StemTrackTiming?)null;
        var audioTime = vocalTiming is { } timing ? timing.ToSource(timeline) : timeline;
        UpdatePlayerChord(song, _chordsUseTimeline ? timeline : audioTime);
        if (_visualLines.Count == 0)
        {
            PhraseProgress.Visibility = Visibility.Collapsed;
            return;
        }
        // Keep the last vocal phrase visible through an instrumental outro.
        var lyricTime = audioTime ?? (vocalTiming is { } cut && timeline > cut.Offset + cut.End - cut.Start ? cut.End : null);
        var index = lyricTime is double seconds ? LastPhraseStarted(_visualLines, seconds) : -1;
        if (_line != index)
        {
            if (_line >= 0) ((ContentControl)LyricRows.Children[_line]).Content = InactivePhrase(song, _visualLines[_line]);
            _line = index;
            _timedRuns.Clear();
            _chordBadges.Clear();
            if (index >= 0) ((ContentControl)LyricRows.Children[index]).Content = BuildLine(song, _visualLines[index]);
            CenterPhrase();
        }

        var phrase = index < 0 ? null : _visualLines[index];
        var progress = phrase is not null && lyricTime is double time && phrase.End > phrase.Start
            ? Math.Clamp((time - phrase.Start) / (phrase.End - phrase.Start), 0, 1) : 0;
        PhraseProgress.Visibility = phrase is null ? Visibility.Collapsed : Visibility.Visible;
        PhraseProgress.Value = progress;

        foreach (var (run, start, end) in _timedRuns)
        {
            Brush color;
            if (lyricTime is not double at || at < start) color = Upcoming;
            else if (at >= end) color = Sung;
            else
            {
                var fraction = Math.Clamp((at - start) / (end - start), 0, 1);
                _syllableFill.GradientStops[1].Offset = fraction;
                _syllableFill.GradientStops[2].Offset = fraction;
                color = _syllableFill;
            }
            if (!ReferenceEquals(run.Foreground, color)) run.Foreground = color;
        }
        foreach (var (badge, chord) in _chordBadges)
            badge.Foreground = chord == _chordIndex ? PlayingChordBrush : ChordTextBrush;
        ScrollTowardPhrase();
    }

    private static int LastPhraseStarted(IReadOnlyList<KaraokeLine> lines, double seconds)
    {
        var low = 0;
        var high = lines.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (lines[middle].Start <= seconds) low = middle + 1;
            else high = middle;
        }
        return low - 1;
    }

    private WrapPanel BuildLine(Song song, KaraokeLine line)
    {
        var panel = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        if (line.Words.Count == 0 && string.IsNullOrWhiteSpace(line.Text)) return panel;
        var words = line.Words.Count > 0 ? line.Words : [new KaraokeWord(line.Text, line.Start, line.End)];
        var showChords = ChordsToggle.IsChecked == true && _playerChords.Segments.Length > 0;
        var previousChord = -1;
        TextBlock? wordBlock = null;
        foreach (var word in words)
        {
            var chord = showChords ? ChordAtWord(song, word.Start) : -1;
            var chordLabel = chord >= 0 && chord != previousChord ? PlayerChordLabel(song, chord) : "";
            if (wordBlock is null || !word.JoinWithPrevious || chordLabel.Length > 0)
            {
                var group = new StackPanel { Margin = word.JoinWithPrevious ? new Thickness(0, 1, 1, 1) : new Thickness(5, 1, 5, 1) };
                if (showChords)
                {
                    var badge = new TextBlock { Text = chordLabel, Foreground = ChordTextBrush, FontWeight = FontWeights.SemiBold,
                        FontSize = 15, Height = 21, Margin = new Thickness(0) };
                    if (chordLabel.Length > 0) _chordBadges.Add((badge, chord));
                    group.Children.Add(badge);
                }
                wordBlock = new TextBlock { FontSize = 29, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0) };
                group.Children.Add(wordBlock);
                panel.Children.Add(group);
            }
            previousChord = chord;
            if (word.Syllables is not { Count: > 0 } syllables)
                AddRun(wordBlock, word.Text, word.Start, word.End);
            else
                foreach (var syllable in syllables)
                    AddRun(wordBlock, syllable.Text, syllable.Start, syllable.End);
        }
        return panel;
    }

    private void AddRun(TextBlock block, string text, double start, double end)
    {
        var run = new Run(text) { Foreground = Upcoming };
        block.Inlines.Add(run);
        _timedRuns.Add((run, start, end));
    }

    private string PlayerChordLabel(Song song, int index)
    {
        var name = _playerChords.Segments[index].Chord;
        return name is "N" or "N.C." ? "" : song.Session.ChordReplacements.GetValueOrDefault(name, name);
    }

    private int ChordAtWord(Song song, double sourceTime) =>
        _playerChords.Find(_chordsUseTimeline && song.Session.KaraokeVocalsTrack is int voice
            ? song.Mixer.GetTiming(voice).ToTimeline(sourceTime, includeEnd: true) : sourceTime);

    private void UpdatePlayerChord(Song song, double? seconds)
    {
        var index = ChordsToggle.IsChecked == true ? _playerChords.Find(seconds) : -1;
        if (index == _chordIndex) return;
        _chordIndex = index;
        var text = index >= 0 ? PlayerChordLabel(song, index) : "";
        PlayerChordNow.Text = text.Length > 0 ? text : "—";
        PlayerChordNow.Visibility = ChordsToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CenterPhrase()
    {
        if (!LyricScroll.IsLoaded || _line >= LyricRows.Children.Count) return;
        LyricScroll.UpdateLayout();
        var viewport = LyricScroll.ViewportHeight;
        if (viewport <= 0) return;
        if (_line < 0) { _scrollTarget = 0; return; }
        var row = (FrameworkElement)LyricRows.Children[_line];
        var y = row.TranslatePoint(new Point(0, row.ActualHeight / 2), LyricScroll).Y + LyricScroll.VerticalOffset;
        _scrollTarget = Math.Clamp(y - viewport / 2, 0, LyricScroll.ScrollableHeight);
    }

    private void ScrollTowardPhrase()
    {
        if (_scrollTarget is not double target) return;
        var offset = LyricScroll.VerticalOffset;
        if (_playback?.Output.PlaybackState != NAudio.Wave.PlaybackState.Playing || Math.Abs(offset - target) < 0.7)
        {
            LyricScroll.ScrollToVerticalOffset(target);
            _scrollTarget = null;
        }
        else LyricScroll.ScrollToVerticalOffset(offset + (target - offset) * 0.22);
    }

    private void LyricScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (LyricRows is null) return;
        LyricRows.Margin = new Thickness(0, e.NewSize.Height * 0.16, 0, e.NewSize.Height * 0.16);
        Dispatcher.BeginInvoke(() => { CenterPhrase(); ScrollTowardPhrase(); });
    }

    private void PlayerChords_Changed(object sender, RoutedEventArgs e)
    {
        if (LyricRows is null || _song is null) return;
        _chordIndex = -2;
        RebuildPlayerLyrics();
        ShowPosition();
    }

    private async void PlayerLyrics_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _song is not { } song) return;
        var dialog = new OpenFileDialog { Filter = "Letra silábica Panda (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        await RunAsync(async () =>
        {
            var voice = song.Session.KaraokeVocalsTrack is int index ? song.Session.Tracks[index].Path : null;
            var document = await KaraokeSyllableAlignment.LoadForPlaybackAsync(dialog.FileName, voice, _lifetime.Token);
            if (_closing || !ReferenceEquals(song, _song)) return;
            _song = song with { Lyrics = document };
            EmptyLyricsPanel.Visibility = Visibility.Collapsed;
            RebuildPlayerLyrics();
            ShowPosition();
            Status.Text = "Letra silábica carregada para esta reprodução. Para incluir no .panda, importe e salve pela mesa.";
        });
    }
}
