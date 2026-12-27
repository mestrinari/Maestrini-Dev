using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private Dictionary<string, List<JsonElement>> _instrumentHistory = [];
    private Dictionary<string, string> _chordReplacements = [];
    private JsonElement? _songParts;
    private bool _songPartsStale;
    private async Task<JsonElement> AnalyzeSongPartsAsync(CancellationToken token)
    {
        var temporary = Path.Combine(Path.GetTempPath(), "panda-parts-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            var session = CapturePackageSession();
            await Task.Run(() => StemMixdown.Export(session, temporary, token), token);
            var store = new StageArtifactStore(Path.Combine(KaraokeWorkspaceStore.DefaultDirectory, "structure-cache"));
            var audio = await new CanonicalAudioNormalizer(store).NormalizeAsync(temporary, token);
            var result = await new StructureService(store).AnalyzeAsync(audio, token);
            return JsonSerializer.SerializeToElement(result.Estimate, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private void RestoreInstrumentState(StemMixerSession? session)
    {
        _viewLayout = session?.ViewLayout.Clone() ?? new();
        _instrumentAnalyses = new(session?.InstrumentAnalyses ?? []);
        _instrumentHistory = (session?.InstrumentHistory ?? []).ToDictionary(p => p.Key, p => p.Value.ToList());
        _songParts = session?.SongParts; _songPartsStale = session?.SongPartsStale ?? false; _chordReplacements = new(session?.ChordReplacements ?? []);
        _eventReview = session?.Review?.Clone() ?? new();
        foreach (var reference in _eventReview.VoiceReferences) LinkVoiceReference(reference.Key, reference.Value);
        _eventReview.VoiceReferences.Clear();
        _selectedPitchRange = null;
        foreach (var row in _rows)
        {
            row.CardExpanded = _viewLayout.Expanded.GetValueOrDefault("track:" + row.Track.Id, true); row.WaveformExpanded = _viewLayout.Expanded.GetValueOrDefault("wave:" + row.Track.Id); row.TimingExpanded = _viewLayout.Expanded.GetValueOrDefault("timing:" + row.Track.Id);
            var legacy = row.Index.ToString(); var id = row.Track.Id;
            if (_instrumentAnalyses.Remove(legacy, out var old)) _instrumentAnalyses.TryAdd(id, old);
            if (!_instrumentHistory.ContainsKey(id) && _instrumentAnalyses.TryGetValue(id, out var latest)) _instrumentHistory[id] = [latest];
        }
    }

    private static string? ResolveRhythmCheckpoint()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Panda", "MusicTutor");
        var settings = new BeatCheckpointSettings(root);
        var saved = settings.Resolve(Environment.GetEnvironmentVariable(BeatCheckpointSettings.EnvironmentVariable));
        if (BeatCheckpointSettings.IsAvailable(saved)) return saved;
        var installed = @"D:\Laboratorio\03-Inteligencia-Artificial\Modelos\BeatThis\final0.ckpt";
        if (BeatCheckpointSettings.IsAvailable(installed)) { settings.Save(installed); return installed; }
        return null;
    }

    private string DisplayChord(string chord) => _chordReplacements.GetValueOrDefault(chord, chord);
    private void ReplaceChordUniversally(string old, string replacement)
    {
        var value = KaraokeAnalysisEditing.ValidateChords([new(replacement, null, 0, 1)])[0].Chord;
        var undo = CaptureMusicEdit();
        var originals = _chordReplacements.Where(p => p.Value == old).Select(p => p.Key).Append(old)
            .Distinct().Where(key => DisplayChord(key) == old).ToArray();
        foreach (var key in originals) _chordReplacements[key] = value;
        MarkPackageChanged(); UpdateKaraokeHarmonyCard(); RecordMusicEdit(undo);
    }
    private SummarizedChordSegment[] ArrangementEvents(int trackIndex)
    {
        IEnumerable<SummarizedChordSegment> events;
        int? sourceTrack;
        if (trackIndex < 0) { events = _chordTimeline.Segments; sourceTrack = _chordTimeBase == "timeline" || _vocalsTrackIndex < 0 ? null : _vocalsTrackIndex; }
        else
        {
            sourceTrack = trackIndex;
            if (_eventReview.Tracks.TryGetValue(_rows[trackIndex].Track.Id, out var reviewed) && (reviewed.Edited || reviewed.Events.Any(e => e.Kind == "chord")))
            {
                events = reviewed.Events.Where(e => e.Kind == "chord").Select(e => new SummarizedChordSegment(e.Label, null, e.Start, e.End)).ToArray();
                if (reviewed.TimeBase == "timeline") sourceTrack = null;
            }
            else try
            {
                var data = _instrumentAnalyses.GetValueOrDefault(_rows[trackIndex].Track.Id);
                if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("results", out var results)
                    || !results.TryGetProperty("chords", out var chords) || !chords.TryGetProperty("result", out var result)) return [];
                var analysis = result.Deserialize<MusicAnalysisResult>();
                events = analysis is null ? [] : MusicSessionSummarizer.BuildPayload(analysis).Harmony?.Chords ?? [];
            }
            catch (JsonException) { return []; }
        }
        if (sourceTrack is not int index) return events.ToArray();
        var timing = _mixer.GetTiming(index);
        return events.Select(c => (Chord: c, Start: timing.ToTimeline(Math.Max(c.StartSeconds, timing.Start)), End: timing.ToTimeline(Math.Min(c.EndSeconds, timing.End), includeEnd: true)))
            .Where(c => c.Start.HasValue && c.End > c.Start).Select(c => c.Chord with { StartSeconds = c.Start!.Value, EndSeconds = c.End!.Value }).ToArray();
    }

    private sealed record ArrangementSection(StructuralSection Section, string Text);
    private void Arrangement_Click(object sender, RoutedEventArgs e) => CreateArrangementWindow().ShowDialog();
    private Window CreateArrangementWindow()
    {
        var window = new Window { Owner = DialogOwner, Title = "Partes, acordes e letra", Width = 1000, Height = 720, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml", UriKind.Relative) });
        ResizeDeferral.Attach(window);
        var tabs = new TabControl(); window.Content = tabs;
        var chordsPanel = new DockPanel(); var tools = new WrapPanel(); DockPanel.SetDock(tools, Dock.Top); chordsPanel.Children.Add(tools);
        var all = new ComboBox { Width = 140 }; var replacement = new TextBox { Width = 100 }; var replace = new Button { Content = "Trocar em toda a sessão" };
        tools.Children.Add(all); tools.Children.Add(replacement); tools.Children.Add(replace);
        var palette = new WrapPanel(); DockPanel.SetDock(palette, Dock.Top); chordsPanel.Children.Add(palette);
        var origin = new ComboBox { Width = 160, ItemsSource = new[] { "Mixagem" }.Concat(_rows.Select(r => r.Track.Name)).ToArray(), SelectedIndex = 0 }; tools.Children.Add(origin);
        var now = new TextBlock { Margin = new Thickness(8), Text = "Acorde atual: —" }; tools.Children.Add(now);
        var chordList = new ListBox(); chordsPanel.Children.Add(chordList);
        var lyrics = new StackPanel();
        var parts = new StackPanel(); var analyze = new Button { Content = "Analisar partes da mixagem (Tutor)" }; parts.Children.Add(analyze);
        var transport = new WrapPanel();
        var play = new Button { Content = "Reproduzir" }; play.Click += async (_, _) => await ChangePlaybackAsync(PositionSlider.Value < PositionSlider.Maximum ? PositionSlider.Value : 0);
        var stop = new Button { Content = "Parar" }; stop.Click += async (_, _) => await ChangePlaybackAsync(null);
        transport.Children.Add(play); transport.Children.Add(stop); tools.Children.Add(transport);
        var partList = new ListBox { DisplayMemberPath = nameof(ArrangementSection.Text) }; parts.Children.Add(partList);
        var partStatus = new TextBlock { TextWrapping = TextWrapping.Wrap }; parts.Children.Add(partStatus);
        tabs.Items.Add(new TabItem { Header = "Acordes", Content = chordsPanel });
        tabs.Items.Add(new TabItem { Header = "Partes da música", Content = new ScrollViewer { Content = parts } });
        tabs.Items.Add(new TabItem { Header = "Letra e acordes", Content = new ScrollViewer { Content = lyrics } });
        var lyricButtons = new List<(Button Button, double Start, double End)>();
        var displayed = Array.Empty<SummarizedChordSegment>();
        var refreshing = false;
        void Refresh()
        {
            refreshing = true;
            var segments = displayed = ArrangementEvents(origin.SelectedIndex - 1);
            all.ItemsSource = Enumerable.Range(-1, _rows.Length + 1).SelectMany(ArrangementEvents).Select(c => DisplayChord(c.Chord)).Distinct().Order().ToArray();
            palette.Children.Clear();
            foreach (var name in (string[])all.ItemsSource)
            {
                var chord = new Button { Content = name };
                chord.Click += (_, _) => { all.SelectedItem = name; replacement.Text = name; };
                palette.Children.Add(chord);
            }
            var sections = _songParts is { } raw ? raw.Deserialize<StructureEstimate>(new JsonSerializerOptions(JsonSerializerDefaults.Web))?.GetSections() : null;
            partStatus.Text = _songPartsStale ? "A mixagem mudou. Analise novamente as partes para reorganizar os acordes." : "As partes detectadas organizam os acordes por tempo; os grupos A/B indicam semelhança musical.";
            if (_songPartsStale) sections = null;
            chordList.ItemsSource = segments.Select(c =>
            {
                var part = sections?.FirstOrDefault(s => c.StartSeconds >= s.StartSeconds && c.StartSeconds < s.EndSeconds);
                return $"{(part is null ? "Sem seção" : part.Group ?? $"Parte {sections!.ToList().IndexOf(part) + 1}")} · {c.StartSeconds:0.00}–{c.EndSeconds:0.00}  {DisplayChord(c.Chord)}";
            }).ToArray();
            lyrics.Children.Clear(); lyricButtons.Clear();
            foreach (var line in _karaokeDoc?.Lines ?? [])
            {
                var row = new WrapPanel();
                var words = line.Words.Count == 0 ? new[] { new KaraokeWord(line.Text, line.Start, line.End) } : line.Words;
                double Timeline(double time) => _vocalsTrackIndex >= 0 ? _mixer.GetTiming(_vocalsTrackIndex).ToTimeline(time) ?? double.NaN : time;
                var lineStart = Timeline(line.Start); var lineEnd = Timeline(line.End);
                foreach (var word in words)
                {
                    var column = new StackPanel { Margin = new Thickness(4) };
                    var anchor = words.ToList().IndexOf(word);
                    var attached = segments.Where(c => c.StartSeconds >= lineStart && c.StartSeconds < lineEnd
                        && Math.Max(0, words.ToList().FindLastIndex(w => Timeline(w.Start) <= c.StartSeconds)) == anchor);
                    if (anchor == 0 && segments.LastOrDefault(c => c.StartSeconds < lineStart && c.EndSeconds > lineStart) is { } carried) attached = attached.Prepend(carried);
                    var chordButtons = new WrapPanel();
                    foreach (var chord in attached)
                    {
                        var label = new Button { Content = DisplayChord(chord.Chord), FontWeight = FontWeights.Bold };
                        label.Click += (_, _) => SeekToKaraokePosition(chord.StartSeconds); chordButtons.Children.Add(label);
                    }
                    column.Children.Add(chordButtons);
                    var button = new Button { Content = word.Text }; button.Click += (_, _) => SeekToKaraokeWord(word.Start); column.Children.Add(button); row.Children.Add(column);
                    lyricButtons.Add((button, Timeline(word.Start), Timeline(word.End)));
                }
                lyrics.Children.Add(row);
            }
            partList.ItemsSource = sections?.Select((s, i) => new ArrangementSection(s, $"Parte {i + 1}{(s.Group is null ? "" : $" · {s.Group}")} · {s.StartSeconds:0.00}–{s.EndSeconds:0.00} s")).ToArray(); refreshing = false;
        }
        replace.Click += (_, _) =>
        {
            if (all.SelectedItem is not string old) return;
            try
            {
                ReplaceChordUniversally(old, replacement.Text); Refresh();
            }
            catch (FormatException error) { MessageBox.Show(window, error.Message); }
        };
        origin.SelectionChanged += (_, _) => Refresh();
        chordList.SelectionChanged += (_, _) => { if (!refreshing && chordList.SelectedIndex >= 0) SeekToKaraokePosition(displayed[chordList.SelectedIndex].StartSeconds); };
        partList.SelectionChanged += (_, _) => { if (partList.SelectedItem is ArrangementSection section) SeekToKaraokePosition(section.Section.StartSeconds); };
        CancellationTokenSource? structureWork = null;
        var cancelStructure = new Button { Content = "Cancelar análise", IsEnabled = false }; parts.Children.Add(cancelStructure);
        cancelStructure.Click += (_, _) => structureWork?.Cancel();
        window.Closing += (_, args) => { if (structureWork is not null) { args.Cancel = true; structureWork.Cancel(); } };
        analyze.Click += async (_, _) =>
        {
            using var cancellation = new CancellationTokenSource(); structureWork = cancellation; cancelStructure.IsEnabled = true;
            analyze.IsEnabled = false;
            try
            {
                _songParts = await AnalyzeSongPartsAsync(cancellation.Token); _songPartsStale = false; MarkPackageChanged(); Refresh();
            }
            catch (OperationCanceledException) { now.Text = "Análise das partes cancelada."; }
            catch (Exception error) { MessageBox.Show(window, error.Message); }
            finally { structureWork = null; cancelStructure.IsEnabled = false; analyze.IsEnabled = true; }
        };
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) =>
        {
            if (ResizeDeferral.IsActive(window)) return;
            var position = CurrentKaraokeTimelinePosition();
            var current = displayed.LastOrDefault(c => position >= c.StartSeconds && position < c.EndSeconds);
            now.Text = "Acorde atual: " + (current is null ? "—" : DisplayChord(current.Chord));
            foreach (var item in lyricButtons) { var weight = position >= item.Start && position < item.End ? FontWeights.Bold : FontWeights.Normal; if (item.Button.FontWeight != weight) item.Button.FontWeight = weight; }
        };
        window.Loaded += (_, _) => timer.Start(); window.Closed += (_, _) => timer.Stop(); Refresh(); return window;
    }
}
