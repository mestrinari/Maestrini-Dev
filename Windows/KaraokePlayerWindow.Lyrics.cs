using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MaestriniDev.Services.MusicTutor;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class KaraokePlayerWindow
{
    private static readonly Brush Upcoming = MakeBrush("#D7E0EF");
    private static readonly Brush Sung = MakeBrush("#8AE3CD");
    private static readonly Brush ChordTextBrush = MakeBrush("#FFD166");
    private static readonly Brush PlayingChordBrush = MakeBrush("#8AE3CD");
    private const double InactiveOpacity = 0.48;
    private sealed record LyricVisual(ContentControl Row, List<(Run Run, double Start, double End)> Runs,
        List<(TextBlock Badge, int Index)> Badges);
    private readonly List<LyricVisual> _lyricVisuals = [];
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
    private double[] _lyricCenters = [];
    private double _scrollTarget, _scrollPosition;
    private bool _scrollRendering;
    private TimeSpan? _lastScrollFrame;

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

    private void RebuildPlayerLyrics(bool resetScroll = true)
    {
        _line = -2;
        StopScrollRendering();
        _lyricCenters = [];
        _lyricVisuals.Clear();
        LyricRows.Children.Clear();
        if (resetScroll) LyricScroll.ScrollToTop();
        _visualLines = KaraokePlaybackText.DisplayLines(_song?.Lyrics);
        if (_song is not { } song) return;
        foreach (var line in _visualLines)
        {
            var runs = new List<(Run, double, double)>();
            var badges = new List<(TextBlock, int)>();
            var row = new ContentControl
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                MinHeight = 36,
                Margin = new Thickness(4, 6, 4, 6),
                Content = BuildLine(song, line, runs, badges), Opacity = InactiveOpacity,
                Focusable = true, ToolTip = "Ir para esta frase"
            };
            row.MouseLeftButtonUp += async (_, _) => await SeekPhraseAsync(line.Start);
            row.KeyDown += async (_, args) =>
            {
                if (args.Key != Key.Enter) return;
                args.Handled = true;
                await SeekPhraseAsync(line.Start);
            };
            LyricRows.Children.Add(row);
            _lyricVisuals.Add(new(row, runs, badges));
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
            PhraseProgress.Visibility = Visibility.Hidden;
            return;
        }
        // Keep the last vocal phrase visible through an instrumental outro.
        var lyricTime = audioTime ?? (vocalTiming is { } cut && timeline > cut.Offset + cut.End - cut.Start ? cut.End : null);
        var index = lyricTime is double seconds ? LastPhraseStarted(_visualLines, seconds) : -1;
        if (_line != index)
        {
            if (_line >= 0)
            {
                var old = _lyricVisuals[_line];
                FadeLyric(old.Row, InactiveOpacity);
                foreach (var (run, _, _) in old.Runs) run.Foreground = Upcoming;
                foreach (var (badge, _) in old.Badges) badge.Foreground = ChordTextBrush;
            }
            _line = index;
            if (index >= 0) FadeLyric(_lyricVisuals[index].Row, 1);
        }

        var phrase = index < 0 ? null : _visualLines[index];
        var progress = phrase is not null && lyricTime is double time && phrase.End > phrase.Start
            ? Math.Clamp((time - phrase.Start) / (phrase.End - phrase.Start), 0, 1) : 0;
        PhraseProgress.Visibility = phrase is null ? Visibility.Hidden : Visibility.Visible;
        PhraseProgress.Value = progress;

        if (index >= 0) UpdateSungText(_lyricVisuals[index], lyricTime);
        UpdateLyricScroll(lyricTime, index);
    }

    private static void FadeLyric(ContentControl row, double target)
    {
        var previous = row.Opacity;
        row.Opacity = target;
        row.BeginAnimation(OpacityProperty, new DoubleAnimation(previous, target, TimeSpan.FromMilliseconds(240))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void UpdateSungText(LyricVisual visual, double? lyricTime)
    {
        foreach (var (run, start, end) in visual.Runs)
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
        foreach (var (badge, chord) in visual.Badges)
            badge.Foreground = chord == _chordIndex ? PlayingChordBrush : ChordTextBrush;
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

    private WrapPanel BuildLine(Song song, KaraokeLine line, List<(Run, double, double)> runs,
        List<(TextBlock, int)> badges)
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
                    if (chordLabel.Length > 0) badges.Add((badge, chord));
                    group.Children.Add(badge);
                }
                wordBlock = new TextBlock { FontSize = 29, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0) };
                group.Children.Add(wordBlock);
                panel.Children.Add(group);
            }
            previousChord = chord;
            if (word.Syllables is not { Count: > 0 } syllables)
                AddRun(wordBlock, runs, word.Text, word.Start, word.End);
            else
                foreach (var syllable in syllables)
                    AddRun(wordBlock, runs, syllable.Text, syllable.Start, syllable.End);
        }
        return panel;
    }

    private static void AddRun(TextBlock block, List<(Run, double, double)> runs, string text, double start, double end)
    {
        var run = new Run(text) { Foreground = Upcoming };
        block.Inlines.Add(run);
        runs.Add((run, start, end));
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

    private void UpdateLyricScroll(double? time, int index)
    {
        if (!LyricScroll.IsLoaded || _lyricVisuals.Count == 0) return;
        if (_lyricCenters.Length != _lyricVisuals.Count)
        {
            LyricScroll.UpdateLayout();
            _lyricCenters = _lyricVisuals.Select(visual => visual.Row.TranslatePoint(
                new Point(0, visual.Row.ActualHeight / 2), LyricRows).Y + LyricRows.Margin.Top).ToArray();
        }
        var viewport = LyricScroll.ViewportHeight;
        if (viewport <= 0) return;
        var center = index < 0 ? 0 : _lyricCenters[index];
        if (index >= 0 && index + 1 < _visualLines.Count && time is double seconds)
        {
            var start = _visualLines[index].Start;
            var nextStart = _visualLines[index + 1].Start;
            if (nextStart > start)
                center += (_lyricCenters[index + 1] - center) * Math.Clamp((seconds - start) / (nextStart - start), 0, 1);
        }
        _scrollTarget = Math.Clamp(center - viewport / 2, 0, LyricScroll.ScrollableHeight);
        if (_playback?.Output.PlaybackState != NAudio.Wave.PlaybackState.Playing)
        {
            StopScrollRendering();
            LyricScroll.ScrollToVerticalOffset(_scrollTarget);
        }
        else if (!_scrollRendering)
        {
            _scrollPosition = LyricScroll.VerticalOffset;
            _scrollRendering = true;
            CompositionTarget.Rendering += RenderLyricScroll;
        }
    }

    private void RenderLyricScroll(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs frame) return;
        var elapsed = _lastScrollFrame is { } last ? (frame.RenderingTime - last).TotalSeconds : 1.0 / 60;
        _lastScrollFrame = frame.RenderingTime;
        if (elapsed <= 0) return;
        var delta = _scrollTarget - _scrollPosition;
        if (Math.Abs(delta) < 0.05) return;
        _scrollPosition += delta * (1 - Math.Exp(-Math.Min(elapsed, 0.05) / 0.09));
        LyricScroll.ScrollToVerticalOffset(_scrollPosition);
    }

    private void StopScrollRendering()
    {
        if (!_scrollRendering) return;
        CompositionTarget.Rendering -= RenderLyricScroll;
        _scrollRendering = false;
        _lastScrollFrame = null;
    }

    private void LyricScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (LyricRows is null) return;
        LyricRows.Margin = new Thickness(0, e.NewSize.Height * 0.16, 0, e.NewSize.Height * 0.16);
        _lyricCenters = [];
        Dispatcher.BeginInvoke(() => { if (!_closing) ShowPosition(); });
    }

    private void LyricRows_SizeChanged(object sender, SizeChangedEventArgs e) => _lyricCenters = [];

    private void PlayerChords_Changed(object sender, RoutedEventArgs e)
    {
        if (LyricRows is null || _song is null) return;
        _chordIndex = -2;
        RebuildPlayerLyrics(resetScroll: false);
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
