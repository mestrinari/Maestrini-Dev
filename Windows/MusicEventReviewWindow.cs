using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

internal sealed class MusicEventReviewWindow : Window
{
    internal TrackEventReview Result { get; private set; }
    internal string? RequestedTrackId { get; private set; }
    private readonly ObservableCollection<MusicReviewEvent> _events;
    private readonly DataGrid _grid;
    private readonly Canvas _graph = new() { Height = 200, Background = Brushes.MidnightBlue, ClipToBounds = true };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private bool _busy;
    internal MusicEventReviewWindow(string title, TrackEventReview review, KaraokeLyricsDocument? lyrics,
        string originalJson, double? selectedTime, Func<double, double?> toLyricTime,
        Func<string, Window, CancellationToken, Task<TrackEventReview?>> reanalyze, IEnumerable<TrackEventReview> previous, string? selectedEventId = null,
        IReadOnlyDictionary<string, string>? trackChoices = null, Action<TrackEventReview>? validate = null)
    {
        Result = review.Clone(); _events = new(Result.Events);
        var originalEvents = JsonSerializer.Serialize(review.Events.OrderBy(e => e.Start));
        Title = "Corrigir acordes / notas · " + title; Width = 1180; Height = 1780; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml", UriKind.Relative) });
        var root = new DockPanel { Margin = new Thickness(12) }; Content = root;
        var actions = new WrapPanel(); DockPanel.SetDock(actions, Dock.Top); root.Children.Add(actions);
        var footer = new StackPanel(); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer); footer.Children.Add(_status);
        var apply = new Button { Content = "Aplicar revisão" }; footer.Children.Add(apply);
        if (trackChoices is not null)
        {
            var sources = new ComboBox { Width = 190, ItemsSource = trackChoices.Where(t => t.Key != review.TrackId).ToArray(), DisplayMemberPath = "Value", SelectedValuePath = "Key" };
            var change = new Button { Content = "Aplicar e abrir trilha" }; actions.Children.Add(sources); actions.Children.Add(change);
            change.Click += (_, _) => { if (sources.SelectedValue is string id && !_busy) { RequestedTrackId = id; apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); } };
        }
        CancellationTokenSource? analysisWork = null;
        var cancelAnalysis = new Button { Content = "Cancelar reanálise", IsEnabled = false }; footer.Children.Add(cancelAnalysis);
        cancelAnalysis.Click += (_, _) => analysisWork?.Cancel();
        var tabs = new TabControl(); root.Children.Add(tabs);
        var eventPanel = new DockPanel();
        var graphHelp = new TextBlock { Text = "Selecione uma nota no gráfico ou na tabela. Edite os tempos e o nome; marque Revisado após conferir. Os tempos são " + (review.TimeBase == "source" ? "do áudio original." : "da mixagem.") };
        var graphPanel = new StackPanel(); graphPanel.Children.Add(graphHelp); graphPanel.Children.Add(_graph); DockPanel.SetDock(graphPanel, Dock.Top); eventPanel.Children.Add(graphPanel);
        _grid = new DataGrid { ItemsSource = _events, AutoGenerateColumns = false, CanUserAddRows = true, CanUserDeleteRows = true, EnableRowVirtualization = true };
        _grid.Columns.Add(new DataGridComboBoxColumn { Header = "Tipo", ItemsSource = new Dictionary<string, string> { ["note"] = "Nota", ["chord"] = "Acorde", ["beat"] = "Batida" },
            DisplayMemberPath = "Value", SelectedValuePath = "Key", SelectedValueBinding = new Binding("Kind") });
        foreach (var (label, path) in new[] { ("Início (s)", "Start"), ("Fim (s)", "End"), ("Nota/acorde", "Label"), ("Frase", "PhraseText"), ("Palavra", "WordText"), ("Letra/sílaba/trecho", "LyricText") })
            _grid.Columns.Add(new DataGridTextColumn { Header = label, IsReadOnly = path is "PhraseText" or "WordText" or "LyricText",
                Binding = new Binding(path) { ValidatesOnExceptions = true, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus } });
        _grid.Columns.Add(new DataGridTextColumn { Header = "Vínculo", Binding = new Binding("LyricScopeLabel"), IsReadOnly = true });
        _grid.Columns.Add(new DataGridTextColumn { Header = "Confiança IA", Binding = new Binding("Confidence"), IsReadOnly = true });
        _grid.Columns.Add(new DataGridCheckBoxColumn { Header = "Revisado", Binding = new Binding("Reviewed") });
        _grid.CellEditEnding += (_, e) => { if (e.Column.Header as string != "Revisado" && e.Row.Item is MusicReviewEvent item) item.Reviewed = false; };
        eventPanel.Children.Add(_grid); tabs.Items.Add(new TabItem { Header = "Eventos e vínculos", Content = eventPanel });
        var links = new WrapPanel(); DockPanel.SetDock(links, Dock.Top); eventPanel.Children.Insert(1, links);
        links.Children.Add(new TextBlock { Text = "Frase:" }); var phrases = new ComboBox { Width = 240, ItemsSource = lyrics?.Lines.Select(l => l.Text).ToArray() }; links.Children.Add(phrases);
        links.Children.Add(new TextBlock { Text = "Palavra:" }); var words = new ComboBox { Width = 130 }; links.Children.Add(words);
        var scope = new ComboBox { Width = 100, ItemsSource = new Dictionary<string, string> { ["word"] = "Palavra", ["syllable"] = "Sílaba", ["phrase"] = "Frase", ["letter"] = "Letra" },
            DisplayMemberPath = "Value", SelectedValuePath = "Key", SelectedValue = "word" }; links.Children.Add(scope);
        links.Children.Add(new TextBlock { Text = "Caractere inicial (0):" }); var character = new TextBox { Width = 45, Text = "0" }; links.Children.Add(character);
        links.Children.Add(new TextBlock { Text = "Quantidade:" }); var length = new TextBox { Width = 45, Text = "1" }; links.Children.Add(length);
        var bind = new Button { Content = "Vincular ao selecionado", IsEnabled = lyrics is not null }; links.Children.Add(bind);
        var unbind = new Button { Content = "Remover vínculo" }; links.Children.Add(unbind);
        var splitTime = new TextBox { Text = (selectedTime ?? 0).ToString("0.000", CultureInfo.InvariantCulture), Width = 80 }; links.Children.Add(splitTime);
        var split = new Button { Content = "Dividir evento neste tempo" }; links.Children.Add(split);
        split.Click += (_, _) =>
        {
            try
            {
                if (_grid.SelectedItem is not MusicReviewEvent item) return;
                var time = double.Parse(splitTime.Text.Replace(',', '.'), CultureInfo.InvariantCulture);
                var after = MusicEventReview.Split(item, time); _events.Add(after); Refresh(after);
            }
            catch (Exception error) when (error is FormatException or OverflowException) { _status.Text = error.Message; }
        };
        phrases.SelectionChanged += (_, _) => { words.ItemsSource = phrases.SelectedIndex < 0 ? null : lyrics!.Lines[phrases.SelectedIndex].Words.Select(w => w.Text).ToArray(); };
        _grid.SelectionChanged += (_, _) =>
        {
            if (_grid.SelectedItem is not MusicReviewEvent item) return;
            if (lyrics is not null && item.LyricsRevision is not null && item.LyricsRevision != MusicEventReview.LyricsRevision(lyrics))
                _status.Text = "A letra foi alterada. Refaça este vínculo antes de aprovar para exportação.";
            var time = toLyricTime(item.Start);
            if (lyrics is not null && time is double t)
            {
                var line = lyrics.Lines.ToList().FindIndex(l => t >= l.Start && t <= l.End);
                if (line >= 0)
                {
                    phrases.SelectedIndex = item.LineIndex ?? line;
                    words.SelectedIndex = item.WordIndex ?? Math.Max(0, lyrics.Lines[line].Words.ToList().FindIndex(w => t >= w.Start && t <= w.End));
                }
            }
            scope.SelectedValue = item.LyricScope; character.Text = (item.CharacterStart ?? 0).ToString(); length.Text = (item.CharacterLength ?? 1).ToString(); Draw();
        };
        bind.Click += (_, _) =>
        {
            try
            {
                if (_grid.SelectedItem is not MusicReviewEvent item || lyrics is null) return;
                MusicEventReview.Bind(item, lyrics, phrases.SelectedIndex, words.SelectedIndex, (string)scope.SelectedValue,
                    int.Parse(character.Text, CultureInfo.InvariantCulture), int.Parse(length.Text, CultureInfo.InvariantCulture));
                Refresh(item); _status.Text = "Vínculo preparado. Confira e marque Revisado antes de aplicar.";
            }
            catch (Exception error) when (error is FormatException or OverflowException) { _status.Text = error.Message; }
        };
        unbind.Click += (_, _) =>
        {
            if (_grid.SelectedItem is not MusicReviewEvent item) return;
            item.LyricText = item.WordText = item.PhraseText = ""; item.LineIndex = item.WordIndex = item.CharacterStart = item.CharacterLength = null; item.LyricsRevision = null; item.Reviewed = false; Refresh(item);
        };
        var original = new TextBox { IsReadOnly = true, Text = originalJson, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        tabs.Items.Add(new TabItem { Header = "Originais / referências carregadas", Content = original });
        var json = new TextBox { IsReadOnly = true, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        tabs.Items.Add(new TabItem { Header = "JSON da revisão", Content = json });
        tabs.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, tabs) && tabs.SelectedIndex == 2) { Commit(); json.Text = JsonSerializer.Serialize(_events.OrderBy(e => e.Start), new JsonSerializerOptions { WriteIndented = true }); } };
        var old = previous.ToArray();
        var revisions = new ComboBox { Width = 200, ItemsSource = old.Select((r, i) => $"Revisão {i + 1} · {r.UpdatedAt:g}").ToArray() }; actions.Children.Add(revisions);
        var restore = new Button { Content = "Carregar revisão anterior" }; actions.Children.Add(restore);
        restore.Click += (_, _) => { if (revisions.SelectedIndex >= 0 && !_busy) Load(old[revisions.SelectedIndex]); };
        foreach (var (label, kind) in new[] { ("Refazer notas…", "notes"), ("Refazer acordes…", "chords"), ("Refazer ritmo…", "rhythm") })
        {
            var button = new Button { Content = label, IsEnabled = review.TrackId != "master" || kind == "chords",
                ToolTip = review.TrackId == "master" && kind != "chords" ? "Use Revisar voz ou Revisar eventos no card de um instrumento." : "Escolher configuração e gerar nova execução preservando os originais." }; actions.Children.Add(button);
            button.Click += async (_, _) =>
            {
                if (_busy) return;
                if (MessageBox.Show(this, "Os originais e as revisões aplicadas serão preservados. Descartar o rascunho desta janela e preparar uma nova análise?", "Refazer análise", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                _busy = true; actions.IsEnabled = apply.IsEnabled = _grid.IsEnabled = links.IsEnabled = false;
                using var cancellation = new CancellationTokenSource(); analysisWork = cancellation; cancelAnalysis.IsEnabled = true;
                try { var result = await reanalyze(kind, this, cancellation.Token); if (result is not null) { Load(result); _status.Text = "Nova análise preparada. Revise os eventos antes de aplicar."; } }
                catch (OperationCanceledException) { _status.Text = "Análise cancelada."; }
                catch (Exception error) { _status.Text = error.Message; }
                finally { analysisWork = null; cancelAnalysis.IsEnabled = false; _busy = false; actions.IsEnabled = apply.IsEnabled = _grid.IsEnabled = links.IsEnabled = true; }
            };
        }
        apply.Click += (_, _) =>
        {
            try
            {
                if (!Commit()) throw new FormatException("Corrija os campos destacados.");
                Result.Events = _events.Select(e => e.Clone()).OrderBy(e => e.Start).ToList();
                MusicEventReview.Validate(Result); validate?.Invoke(Result);
                Result.Edited = Result.Edited || Result.AnalysisId != review.AnalysisId || JsonSerializer.Serialize(Result.Events) != originalEvents;
                Result.UpdatedAt = DateTimeOffset.UtcNow; DialogResult = true;
            }
            catch (FormatException error) { _status.Text = error.Message; }
        };
        Closing += (_, e) => { if (_busy) { e.Cancel = true; analysisWork?.Cancel(); _status.Text = "Cancelando a análise…"; } };
        _graph.SizeChanged += (_, _) => Draw();
        if (selectedEventId is not null) _grid.SelectedItem = _events.FirstOrDefault(e => e.Id == selectedEventId);
        else if (selectedTime is double at)
        {
            _grid.SelectedItem = _events.FirstOrDefault(e => at >= e.Start && at < e.End);
            if (_grid.SelectedItem is null) _status.Text = "Nenhum evento neste ponto. Selecione um evento na tabela ou adicione uma nova linha.";
        }
    }
    private bool Commit() => _grid.CommitEdit(DataGridEditingUnit.Cell, true) && _grid.CommitEdit(DataGridEditingUnit.Row, true);
    private void Refresh(MusicReviewEvent item) { Commit(); _grid.Items.Refresh(); _grid.SelectedItem = item; Draw(); }
    private void Load(TrackEventReview review) { Result = review.Clone(); _events.Clear(); foreach (var item in Result.Events) _events.Add(item); Draw(); }
    private void Draw()
    {
        _graph.Children.Clear(); var selected = _grid.SelectedItem as MusicReviewEvent;
        var start = Math.Max(0, (selected?.Start ?? _events.FirstOrDefault()?.Start ?? 0) - 1);
        var end = Math.Max(start + 5, (selected?.End ?? start) + 1); var width = Math.Max(300, _graph.ActualWidth);
        var notes = _events.Where(e => e.Kind == "note" && e.End > start && e.Start < end && e.Midi.HasValue).ToArray();
        var min = notes.Length == 0 ? 48 : notes.Min(e => e.Midi!.Value) - 2;
        var max = notes.Length == 0 ? 72 : notes.Max(e => e.Midi!.Value) + 2;
        foreach (var t in new[] { start, (start + end) / 2, end })
        {
            var caption = new TextBlock { Text = $"{t:0.00} s", Foreground = Brushes.LightGray, FontSize = 10 };
            Canvas.SetLeft(caption, Math.Clamp((t - start) / (end - start) * width, 0, width - 55)); Canvas.SetTop(caption, 78); _graph.Children.Add(caption);
        }
        foreach (var item in notes)
        {
            var button = new Button { Content = item.Label, Padding = new Thickness(1), Height = 22,
                Width = Math.Max(25, (Math.Min(item.End, end) - Math.Max(item.Start, start)) / (end - start) * width),
                Background = ReferenceEquals(item, selected) ? Brushes.DarkGoldenrod : Brushes.SteelBlue, ToolTip = $"{item.Start:0.000}–{item.End:0.000} s · {item.LyricText}" };
            Canvas.SetLeft(button, Math.Max(0, (item.Start - start) / (end - start) * width));
            Canvas.SetTop(button, 72 - (item.Midi!.Value - min) / (max - min) * 65);
            button.Click += (_, _) => { _grid.SelectedItem = item; _grid.ScrollIntoView(item); }; _graph.Children.Add(button);
        }
    }
}
