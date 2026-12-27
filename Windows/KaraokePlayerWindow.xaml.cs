using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;
using Microsoft.Win32;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MaestriniDev.Windows;

public partial class KaraokePlayerWindow : Window
{
    private static readonly Brush Upcoming = MakeBrush("#D7E0EF");
    private static readonly Brush Sung = MakeBrush("#8AE3CD");
    private static readonly Brush Singing = MakeBrush("#FFF0A6");
    private readonly ObservableCollection<QueueEntry> _queue = [];
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _timer;
    private readonly List<(Run Run, double Start, double End)> _timedRuns = [];
    private Song? _song;
    private Playback? _playback;
    private Task _operation = Task.CompletedTask;
    private Task? _closeTask;
    private int _line = -2;
    private bool _busy, _closing, _closed, _seeking, _updatingPosition, _queueOpen, _triviaEnabled = true, _compactTriviaOpen, _fullscreen;
    private WindowState _previousState;
    private WindowStyle _previousStyle;

    private sealed class QueueEntry(string path)
    {
        internal string Path { get; } = path;
        public override string ToString() => System.IO.Path.GetFileNameWithoutExtension(Path);
    }

    private sealed record Song(string Path, string Folder, StemMixerSession Session, StemMixer Mixer, KaraokeLyricsDocument? Lyrics);
    private sealed record Playback(WaveOutEvent Output, BufferedStemPlayback Buffer, VolumeSampleProvider Volume, long StartFrame);

    public KaraokePlayerWindow()
    {
        InitializeComponent();
        var icon = Path.Combine(AppContext.BaseDirectory, "assets", "Cantando.ico");
        if (File.Exists(icon)) Icon = BitmapFrame.Create(new Uri(icon, UriKind.Absolute));
        QueueList.ItemsSource = _queue;
        _queue.CollectionChanged += (_, _) => UpdateControls();
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background,
            (_, _) => UpdatePosition(), Dispatcher);
        _timer.Stop();
        UpdateControls();
    }

    internal static KaraokePlayerWindow OpenOrFocus()
    {
        var window = Application.Current.Windows.OfType<KaraokePlayerWindow>()
            .FirstOrDefault(player => !player._closing) ?? new KaraokePlayerWindow();
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        return window;
    }

    internal async Task OpenPackageAsync(string path)
    {
        await _operation;
        if (!_closing) await RunAsync(() => LoadSongAsync(path));
    }

    private Task RunAsync(Func<Task> action)
    {
        if (_busy || _closing) return Task.CompletedTask;
        _busy = true;
        UpdateControls();
        return _operation = ExecuteAsync(action);
    }

    private async Task ExecuteAsync(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) when (_closing) { }
        catch (Exception error) { Status.Text = error.Message; }
        finally
        {
            _busy = false;
            UpdateControls();
        }
    }

    private async Task LoadSongAsync(string path)
    {
        Status.Text = $"Abrindo {Path.GetFileName(path)}…";
        var token = _lifetime.Token;
        var folder = Path.Combine(Path.GetTempPath(), $"panda-player-{Guid.NewGuid():N}");
        StemMixer? mixer = null;
        try
        {
            var session = await KaraokePackageImporter.ImportAsync(path, folder, token);
            var lyrics = session.SavedKaraoke?.Lyrics;
            if (lyrics is null && session.KaraokeVocalsTrack is int voice)
                lyrics = await KaraokeSynchronizer.TryLoadForSourceAsync(session.Tracks[voice].Path, packaged: true, token);
            mixer = await Task.Run(() => new StemMixer(session), token);
            if (mixer.TotalFrames == 0) throw new InvalidDataException("O pacote não contém áudio reproduzível.");
            token.ThrowIfCancellationRequested();

            await ReleasePlaybackAsync();
            token.ThrowIfCancellationRequested();
            ReleaseSong();
            _song = new Song(path, folder, session, mixer, lyrics);
            mixer = null;
            ShowSong();
        }
        finally
        {
            mixer?.Dispose();
            if (_song?.Folder != folder) RemoveFolder(folder);
        }
    }

    private void ShowSong()
    {
        var song = _song!;
        var summary = song.Session.MaestroSummary;
        SongTitle.Text = FirstText(song.Session.MaestroContext?.Title, summary?.Title, Path.GetFileNameWithoutExtension(song.Path));
        Artist.Text = FirstText(song.Session.MaestroContext?.Artist, summary?.Artist);
        TriviaText.Text = summary?.Topics.Trivia ?? string.Empty;
        Position.Maximum = (double)song.Mixer.TotalFrames / song.Mixer.WaveFormat.SampleRate;
        _line = -2;
        _timedRuns.Clear();
        CurrentLine.Children.Clear();
        PreviousLine.Text = NextLine.Text = string.Empty;
        var draft = FirstText(song.Session.LyricsDraft, song.Session.SavedKaraoke?.Draft);
        EmptyLyrics.Text = string.IsNullOrWhiteSpace(draft) ? "Instrumental" : draft;
        var hasTiming = song.Lyrics?.Lines.Count > 0;
        EmptyLyricsPanel.Visibility = hasTiming ? Visibility.Collapsed : Visibility.Visible;
        Status.Text = !hasTiming && !string.IsNullOrWhiteSpace(draft) ? "Letra sem sincronização." : string.Empty;
        SetPosition(0);
        UpdateControls();
    }

    private async Task StartPlaybackAsync()
    {
        if (_song is not { } song || _closing) return;
        if (_playback is { } paused)
        {
            paused.Output.Play();
            _timer.Start();
            UpdateControls();
            return;
        }

        var start = Position.Value >= Position.Maximum ? 0 : Position.Value;
        var frame = await Task.Run(() => song.Mixer.Seek(start));
        var buffer = new BufferedStemPlayback(song.Mixer, song.Session.BufferMs);
        var volume = new VolumeSampleProvider(buffer) { Volume = (float)Volume.Value };
        var output = new WaveOutEvent { DesiredLatency = 100, NumberOfBuffers = 3 };
        var playback = new Playback(output, buffer, volume, frame);
        try
        {
            await buffer.Ready;
            _lifetime.Token.ThrowIfCancellationRequested();
            output.Init(volume.ToWaveProvider());
            output.PlaybackStopped += (_, args) => Dispatcher.BeginInvoke(() => PlaybackStopped(playback, args));
            _playback = playback;
            output.Play();
            _timer.Start();
        }
        catch
        {
            _playback = null;
            await DisposePlaybackAsync(playback);
            throw;
        }
    }

    private async void PlaybackStopped(Playback playback, StoppedEventArgs args)
    {
        if (!ReferenceEquals(_playback, playback) || _closing) return;
        var error = args.Exception ?? playback.Buffer.Error;
        if (_busy)
        {
            await _operation;
            if (!ReferenceEquals(_playback, playback) || _closing) return;
        }
        await RunAsync(async () =>
        {
            var position = error is null ? Position.Maximum : AudiblePosition(playback);
            await ReleasePlaybackAsync();
            SetPosition(position);
            if (error is not null) Status.Text = $"Falha na reprodução. {error.Message}";
            else await AdvanceAsync();
        });
    }

    private async Task AdvanceAsync()
    {
        var failures = new List<string>();
        while (_queue.Count > 0)
        {
            var entry = _queue[0];
            _queue.RemoveAt(0);
            try { await LoadSongAsync(entry.Path); }
            catch (Exception error) when (!_closing && !_lifetime.IsCancellationRequested)
            {
                failures.Add($"{entry}: {error.Message}");
                continue;
            }
            await StartPlaybackAsync();
            break;
        }
        if (failures.Count > 0) Status.Text = string.Join(Environment.NewLine, failures);
    }

    private double AudiblePosition(Playback playback)
    {
        var format = playback.Buffer.WaveFormat;
        var frames = Math.Min(playback.Buffer.PlayedFrames, playback.Output.GetPosition() / format.BlockAlign);
        return (double)(playback.StartFrame + frames) / format.SampleRate;
    }

    private void UpdatePosition()
    {
        if (!_seeking && _playback is { } playback) SetPosition(AudiblePosition(playback));
    }

    private void SetPosition(double seconds)
    {
        _updatingPosition = true;
        Position.Value = Math.Clamp(seconds, 0, Position.Maximum);
        _updatingPosition = false;
        ShowPosition();
    }

    private void ShowPosition()
    {
        static string Clock(double seconds) => $"{(int)(seconds / 60)}:{(int)seconds % 60:00}";
        TimeLabel.Text = $"{Clock(Position.Value)} / {Clock(Position.Maximum)}";
        if (_song is not { Lyrics: { } lyrics } song || lyrics.Lines.Count == 0) return;

        var timeline = Position.Value + song.Session.KaraokeOffsetMs / 1000.0;
        var time = song.Session.KaraokeVocalsTrack is int voice
            ? song.Mixer.GetTiming(voice).ToSource(timeline) : timeline;
        var lines = lyrics.Lines;
        var index = -1;
        if (time is double seconds)
        {
            var low = 0;
            var high = lines.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (lines[middle].Start <= seconds) low = middle + 1;
                else high = middle;
            }
            index = low - 1;
        }
        if (_line != index)
        {
            _line = index;
            PreviousLine.Text = index > 0 ? lines[index - 1].Text : string.Empty;
            NextLine.Text = index + 1 < lines.Count ? lines[index + 1].Text : string.Empty;
            CurrentLine.Children.Clear();
            _timedRuns.Clear();
            if (index >= 0) BuildLine(lines[index]);
        }
        foreach (var (run, start, end) in _timedRuns)
        {
            var brush = time is not double at || at < start ? Upcoming : at < end ? Singing : Sung;
            if (!ReferenceEquals(run.Foreground, brush)) run.Foreground = brush;
        }
    }

    private void BuildLine(KaraokeLine line)
    {
        var words = line.Words.Count > 0 ? line.Words : [new KaraokeWord(line.Text, line.Start, line.End)];
        TextBlock? wordBlock = null;
        foreach (var word in words)
        {
            if (wordBlock is null || !word.JoinWithPrevious)
            {
                wordBlock = new TextBlock { FontSize = 34, FontWeight = FontWeights.SemiBold, Margin = new Thickness(5, 1, 5, 1), TextWrapping = TextWrapping.Wrap };
                CurrentLine.Children.Add(wordBlock);
            }
            var syllables = word.Syllables;
            if (syllables is not { Count: > 0 })
            {
                AddRun(wordBlock, word.Text, word.Start, word.End);
                continue;
            }
            var cursor = 0;
            foreach (var syllable in syllables.OrderBy(s => s.CharacterStart))
            {
                if (syllable.CharacterStart > cursor)
                    AddRun(wordBlock, word.Text[cursor..syllable.CharacterStart], word.Start, syllable.Start);
                AddRun(wordBlock, syllable.Text, syllable.Start, syllable.End);
                cursor = syllable.CharacterStart + syllable.CharacterLength;
            }
            if (cursor < word.Text.Length) AddRun(wordBlock, word.Text[cursor..], word.Start, word.End);
        }
    }

    private void AddRun(TextBlock block, string text, double start, double end)
    {
        var run = new Run(text) { Foreground = Upcoming };
        block.Inlines.Add(run);
        _timedRuns.Add((run, start, end));
    }

    private async Task ReleasePlaybackAsync()
    {
        _timer.Stop();
        var playback = _playback;
        _playback = null;
        if (playback is not null) await DisposePlaybackAsync(playback);
    }

    private static async Task DisposePlaybackAsync(Playback playback)
    {
        try { playback.Output.Dispose(); }
        finally { await playback.Buffer.DisposeAsync(); }
    }

    private void ReleaseSong()
    {
        if (_song is not { } song) return;
        _song = null;
        song.Mixer.Dispose();
        RemoveFolder(song.Folder);
    }

    private static void RemoveFolder(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _closed) return;
        e.Cancel = true;
        await RequestCloseAsync();
    }

    internal async Task<bool> RequestCloseAsync()
    {
        await (_closeTask ??= CloseCoreAsync());
        return _closed;
    }

    private async Task CloseCoreAsync()
    {
        _closing = true;
        _lifetime.Cancel();
        try
        {
            await _operation;
            await ReleasePlaybackAsync();
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning("Encerramento do player: {0}", error.Message);
        }
        finally
        {
            ReleaseSong();
            _lifetime.Dispose();
            _closed = true;
            await Dispatcher.InvokeAsync(Close);
        }
    }

    private void UpdateControls()
    {
        PlayButton.IsEnabled = Position.IsEnabled = EditMenu.IsEnabled = !_busy && !_closing && _song is not null;
        NextButton.IsEnabled = !_busy && !_closing && _queue.Count > 0;
        PlayButton.Content = _playback?.Output.PlaybackState == PlaybackState.Playing ? "Pausar" : "Reproduzir";
        QueueButton.Content = _queue.Count == 0 ? "Fila" : $"Fila ({_queue.Count})";
        UpdatePanels();
    }

    private void UpdatePanels()
    {
        if (TriviaPanel is null) return;
        var compact = ActualWidth < 850;
        var hasTrivia = _triviaEnabled && !string.IsNullOrWhiteSpace(TriviaText.Text);
        var showTrivia = hasTrivia && (!compact || _compactTriviaOpen);
        var showNext = _queue.Count > 0;
        CompactTriviaButton.Visibility = compact && hasTrivia ? Visibility.Visible : Visibility.Collapsed;
        TriviaContent.Visibility = showTrivia ? Visibility.Visible : Visibility.Collapsed;
        NextSongContent.Visibility = showNext ? Visibility.Visible : Visibility.Collapsed;
        NextSong.Text = showNext ? _queue[0].ToString() : string.Empty;
        TriviaPanel.Width = compact ? 210 : 290;
        QueuePanel.Width = TriviaPanel.Width;
        TriviaPanel.Visibility = !_queueOpen && (showTrivia || !compact && showNext) ? Visibility.Visible : Visibility.Collapsed;
        QueuePanel.Visibility = _queueOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string FirstText(params string?[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
    private static Brush MakeBrush(string color)
    {
        var brush = (Brush)new BrushConverter().ConvertFromString(color)!;
        brush.Freeze();
        return brush;
    }

    private string[] PickPackages(bool multiple)
    {
        var dialog = new OpenFileDialog { Filter = "Pacote Panda (*.panda)|*.panda", Multiselect = multiple };
        return dialog.ShowDialog(this) == true ? dialog.FileNames : [];
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy && PickPackages(false) is [var path]) await OpenPackageAsync(path);
    }

    private async void Play_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_playback is { Output.PlaybackState: PlaybackState.Playing } playing)
        {
            playing.Output.Pause();
            _timer.Stop();
            UpdatePosition();
        }
        else await StartPlaybackAsync();
    });

    private async void Next_Click(object sender, RoutedEventArgs e) => await RunAsync(AdvanceAsync);
    private void Add_Click(object sender, RoutedEventArgs e) => EnqueuePackages(PickPackages(true));
    internal void EnqueuePackages(IEnumerable<string> paths)
    {
        foreach (var path in paths) _queue.Add(new QueueEntry(path));
    }
    private void Queue_Click(object sender, RoutedEventArgs e) { _queueOpen = !_queueOpen; UpdatePanels(); }
    private void CompactTrivia_Click(object sender, RoutedEventArgs e)
    {
        _compactTriviaOpen = _queueOpen || !_compactTriviaOpen;
        _queueOpen = false;
        UpdatePanels();
    }
    private void Trivia_Changed(object sender, RoutedEventArgs e)
    {
        _triviaEnabled = ((MenuItem)sender).IsChecked;
        if (_triviaEnabled)
        {
            _queueOpen = false;
            _compactTriviaOpen = IsLoaded;
        }
        UpdatePanels();
    }
    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => UpdatePanels();
    private void Up_Click(object sender, RoutedEventArgs e) => MoveQueued(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => MoveQueued(1);
    private void MoveQueued(int direction)
    {
        var index = QueueList.SelectedIndex;
        var target = index + direction;
        if (index < 0 || target < 0 || target >= _queue.Count) return;
        _queue.Move(index, target);
        QueueList.SelectedIndex = target;
    }
    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedIndex is var index && index >= 0) _queue.RemoveAt(index);
    }
    private async void PlayQueued_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is not QueueEntry entry) return;
        await RunAsync(async () =>
        {
            await LoadSongAsync(entry.Path);
            _queue.Remove(entry);
            await StartPlaybackAsync();
        });
    }
    private async void Edit_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_song is not { } song) return;
        UpdatePosition();
        await ReleasePlaybackAsync();
        await KaraokeWindow.OpenInEditorAsync(song.Path, _lifetime.Token);
    });
    private async void OpenEditor_Click(object sender, RoutedEventArgs e) =>
        await RunAsync(async () =>
        {
            UpdatePosition();
            await ReleasePlaybackAsync();
            await KaraokeWindow.OpenEditorOrFocusAsync();
        });
    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_playback is { } playback) playback.Volume.Volume = (float)e.NewValue;
    }
    private void Position_MouseDown(object sender, MouseButtonEventArgs e) => _seeking = true;
    private async void Position_MouseUp(object sender, MouseButtonEventArgs e) => await CommitSeekAsync();
    private async void Position_LostCapture(object sender, MouseEventArgs e)
    {
        if (_seeking && Mouse.LeftButton == MouseButtonState.Released) await CommitSeekAsync();
    }
    private static bool PositionKey(Key key) => key is Key.Left or Key.Right or Key.Up or Key.Down
        or Key.Home or Key.End or Key.PageUp or Key.PageDown;
    private void Position_KeyDown(object sender, KeyEventArgs e)
    {
        if (PositionKey(e.Key)) _seeking = true;
    }
    private async void Position_KeyUp(object sender, KeyEventArgs e)
    {
        if (PositionKey(e.Key)) await CommitSeekAsync();
    }
    private void Position_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updatingPosition && TimeLabel is not null) ShowPosition();
    }
    private Task CommitSeekAsync()
    {
        _seeking = false;
        var target = Position.Value;
        return RunAsync(async () =>
        {
            var resume = _playback?.Output.PlaybackState == PlaybackState.Playing;
            await ReleasePlaybackAsync();
            SetPosition(target);
            if (resume && target < Position.Maximum) await StartPlaybackAsync();
        });
    }
    private void Fullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();
    private void ToggleFullscreen()
    {
        if (_fullscreen)
        {
            WindowStyle = _previousStyle;
            WindowState = _previousState;
        }
        else
        {
            _previousStyle = WindowStyle;
            _previousState = WindowState;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
        }
        _fullscreen = !_fullscreen;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F11 || e.Key == Key.Escape && _fullscreen)
        {
            ToggleFullscreen();
            e.Handled = true;
        }
        else if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Open_Click(this, e);
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    private static string[] DroppedPackages(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] paths
            ? paths.Where(path => Path.GetExtension(path).Equals(".panda", StringComparison.OrdinalIgnoreCase)).ToArray() : [];
    private void Package_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedPackages(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    private async void Package_Drop(object sender, DragEventArgs e)
    {
        var paths = DroppedPackages(e);
        e.Handled = true;
        if (paths.Length == 0) return;
        var open = _song is null && !_busy;
        EnqueuePackages(paths.Skip(open ? 1 : 0));
        if (open) await OpenPackageAsync(paths[0]);
    }
}
