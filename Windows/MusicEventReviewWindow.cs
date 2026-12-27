using System.Collections.ObjectModel;
using System.Globalization;
using System.ComponentModel;
using System.Windows.Input;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

internal sealed partial class MusicEventReviewWindow : Window
{
    internal TrackEventReview Result { get; private set; }
    internal string? RequestedTrackId { get; private set; }
    private readonly ObservableCollection<MusicReviewEvent> _events;
    private readonly DataGrid _grid;
    private readonly InstrumentWaveformView _graph = new();
    private bool _graphDirty = true;
    private string _baselineJson = "";
    private string? _baselineAnalysisId;
    private bool _invalidated;
    private CancellationTokenSource? _waveWork;
    internal event Action<TrackEventReview>? Applied;
    internal event Action<string>? TrackRequested;
    internal event Action? DraftChanged;
    private bool _loading;
    private readonly List<TrackEventReview> _undo = [], _redo = [];
    private TrackEventReview _historyCurrent = new();
    private bool _historyQueued;
    private readonly Button _undoButton = new() { Content = "Desfazer", IsEnabled = false, ToolTip = "Desfaz uma alteração do rascunho. Aplique a revisão para atualizar a mesa." };
    private readonly Button _redoButton = new() { Content = "Refazer", IsEnabled = false };
    private readonly List<Expander> _layoutSections = [];
    private string? _timeEdge;
    private CancellationTokenSource? _analysisWork;
    private Task? _pendingAnalysis;
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private bool _busy;
    private readonly Func<double,double?> _toLyricTime;
    private Func<double, double?>? _fromLyricTime;
    private Action<TrackEventReview>? _validateReview;
    private Func<KaraokeDetectionSettings>? _getDetectionSettings;
    internal void ConfigureLyricToReview(Func<double, double?> fromLyricTime, Func<KaraokeDetectionSettings> getDetectionSettings)
    {
        _fromLyricTime = fromLyricTime;
        _getDetectionSettings = getDetectionSettings;
    }
    internal event Action? PrepareReviewRequested;
    internal MusicEventReviewWindow(string title, TrackEventReview review, KaraokeLyricsDocument? lyrics,
        string originalJson, double? selectedTime, Func<double, double?> toLyricTime,
        Func<string, Window, CancellationToken, Task<TrackEventReview?>> reanalyze, IEnumerable<TrackEventReview> previous, string? selectedEventId = null,
        IReadOnlyDictionary<string, string>? trackChoices = null, Action<TrackEventReview>? validate = null)
    {
        _lyrics = lyrics; _validateReview = validate; _toLyricTime=toLyricTime;
        Result = review.Clone(); _events = new(Result.Events.OrderBy(e => e.Start)); _historyCurrent = Snapshot();
        _baselineJson = JsonSerializer.Serialize(review.Events.OrderBy(e => e.Start)); _baselineAnalysisId = review.AnalysisId;
        _events.CollectionChanged += (_, _) => { _graphDirty = true; if (!_loading) { DraftChanged?.Invoke(); QueueHistory(); } };
        Title = "Corrigir acordes / notas · " + title; Width = 1180; Height = Math.Min(1000, SystemParameters.WorkArea.Height * 0.9); MinHeight = 580; MinWidth = 760; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml", UriKind.Relative) });
        Style = (Style)Resources["NativeWindowStyle"];
        var root = new DockPanel { Margin = new Thickness(12) }; Content = root;
        _undoButton.Click += (_, _) => UndoEdit(); _redoButton.Click += (_, _) => RedoEdit();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, (_, _) => UndoEdit(), (_, e) => e.CanExecute = !_busy && _undo.Count > 0));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, (_, _) => RedoEdit(), (_, e) => e.CanExecute = !_busy && _redo.Count > 0));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Undo, Key.Z, ModifierKeys.Control)); InputBindings.Add(new KeyBinding(ApplicationCommands.Redo, Key.Y, ModifierKeys.Control));
        var navigation = new WrapPanel(); DockPanel.SetDock(navigation, Dock.Top); root.Children.Add(navigation);
        var actions = new WrapPanel(); DockPanel.SetDock(actions, Dock.Top); root.Children.Add(actions); actions.Children.Add(_undoButton); actions.Children.Add(_redoButton);
        var footer = new StackPanel(); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer); footer.Children.Add(_status);
        var apply = new Button { Content = "Aplicar revisão" }; footer.Children.Add(apply);
        if (trackChoices is not null)
        {
            var choices = trackChoices.ToArray();
            var sources = new ComboBox { Width = 230, ItemsSource = choices, DisplayMemberPath = "Value", SelectedValuePath = "Key", SelectedValue = review.TrackId };
            navigation.Children.Add(new TextBlock { Text = "Instrumento:", VerticalAlignment = VerticalAlignment.Center }); navigation.Children.Add(sources);
            var previousTrack = new Button { Content = "◀ Anterior" }; var nextTrack = new Button { Content = "Próximo ▶" };
            navigation.Children.Add(previousTrack); navigation.Children.Add(nextTrack);
            void Switch(string id) { if (id != Result.TrackId && !_busy) { try { GetDraft(); TrackRequested?.Invoke(id); sources.SelectedValue = Result.TrackId; } catch (FormatException error) { _status.Text = error.Message; sources.SelectedValue = Result.TrackId; } } }
            sources.SelectionChanged += (_, _) => { if (sources.SelectedValue is string id) Switch(id); };
            previousTrack.Click += (_, _) => { var i = Array.FindIndex(choices, p => p.Key == Result.TrackId); Switch(choices[(i - 1 + choices.Length) % choices.Length].Key); };
            nextTrack.Click += (_, _) => { var i = Array.FindIndex(choices, p => p.Key == Result.TrackId); Switch(choices[(i + 1) % choices.Length].Key); };

        }
        var cancelAnalysis = new Button { Content = "Cancelar reanálise", IsEnabled = false }; footer.Children.Add(cancelAnalysis);
        cancelAnalysis.Click += (_, _) => _analysisWork?.Cancel();
        var tabs = new TabControl(); root.Children.Add(tabs);
        var eventPanel = new Grid();
        eventPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        eventPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        eventPanel.RowDefinitions.Add(new RowDefinition());
        var graphHelp = new TextBlock { Text = "Selecione uma nota no gráfico ou na tabela. Edite os tempos e o nome; marque Revisado após conferir. Os tempos são " + (review.TimeBase == "source" ? "do áudio original." : "da mixagem.") };
        var graphPanel = new DockPanel(); DockPanel.SetDock(graphHelp, Dock.Top); graphPanel.Children.Add(graphHelp); graphPanel.Children.Add(_graph);
        var graphSection = ResizableSections.Wrap("Gráfico de notas e forma de onda", graphPanel, 280); eventPanel.Children.Add(graphSection); _layoutSections.Add(graphSection);
        _graph.EditEvent += id => SelectEvent(id, null);
        _graph.SelectionRequested += (id, extend) => SelectGraphEvent(id, extend);
        _graph.PointSelected += time => SelectEvent(null, time);
        _graph.BoundaryChanged += AdjustBoundary;
        _graph.DeleteEvent += id => { if (_events.Any(e => e.Id == id && IsEventVisible(e))) { SelectGraphEvent(id, false); DeleteSelectedEvents(); } };
        _graph.SplitEvent += (id, time) => { try { if (!_events.Any(e => e.Id == id && IsEventVisible(e))) return; SelectGraphEvent(id, false); SplitSelected(time); } catch (FormatException error) { _status.Text = error.Message; } };
        _graph.WordVisibilityChanged += SetWordsVisible;
        _graph.EventVisibilityChanged += (notes, chords, beats) => { SetVisibleKinds(notes, chords, beats); _graph.SetEventVisibility(_tableState.Notes, _tableState.Chords, _tableState.Beats); };
        _graph.ViewChanged += () => { if (!_loading && IsLoaded) DraftChanged?.Invoke(); };
        _grid = new DataGrid { ItemsSource = _events, AutoGenerateColumns = false, CanUserSortColumns = true, SelectionMode = DataGridSelectionMode.Extended, SelectionUnit = DataGridSelectionUnit.FullRow, CanUserAddRows = true, CanUserDeleteRows = true, EnableRowVirtualization = true, EnableColumnVirtualization = true };
        _grid.Items.SortDescriptions.Add(new SortDescription("Start", ListSortDirection.Ascending));
        _grid.Items.SortDescriptions.Add(new SortDescription("End", ListSortDirection.Ascending));
        _grid.CurrentCellChanged += (_, _) => { _timeEdge = (_grid.CurrentCell.Column?.Header as string) switch { "Início (s)" => "start", "Fim (s)" => "end", _ => null }; UpdateBoundarySelection(); };
        var rowStyle = new Style(typeof(DataGridRow), (Style)FindResource(typeof(DataGridRow)));
        var selectedStyle = new Trigger { Property = DataGridRow.IsSelectedProperty, Value = true };
        selectedStyle.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(30, 80, 125))));
        selectedStyle.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White)); rowStyle.Triggers.Add(selectedStyle); _grid.RowStyle = rowStyle;
        _grid.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = new SolidColorBrush(Color.FromRgb(30, 80, 125));
        _grid.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = Brushes.White;
        var mergeLabel = new TextBox { Width = 100, ToolTip = "Nota/acorde resultante. Em branco mantém o nome se todos forem iguais." };
        var merge = new Button { Content = "Juntar selecionados", ToolTip = "Ctrl/Shift seleciona vários eventos. A junção cobre do início ao fim, inclusive intervalos entre eles." };
        actions.Children.Add(new TextBlock { Text = "Resultado:", VerticalAlignment = VerticalAlignment.Center }); actions.Children.Add(mergeLabel); actions.Children.Add(merge);
        merge.Click += (_, _) => { try { MergeSelected(mergeLabel.Text); } catch (FormatException error) { _status.Text = error.Message; } };
        _grid.Columns.Add(new DataGridComboBoxColumn { Header = "Tipo", ItemsSource = new Dictionary<string, string> { ["note"] = "Nota", ["chord"] = "Acorde", ["beat"] = "Batida", ["word"] = "Palavra" },
            DisplayMemberPath = "Value", SelectedValuePath = "Key", SelectedValueBinding = new Binding("Kind") });
        foreach (var (label, path) in new[] { ("Início (s)", "Start"), ("Fim (s)", "End"), ("Nota/acorde", "Label"), ("Frase", "PhraseText"), ("Palavra", "WordText"), ("Letra/sílaba/trecho", "LyricText"), ("Início letra (s)", "LyricStart"), ("Fim letra (s)", "LyricEnd") })
            _grid.Columns.Add(new DataGridTextColumn { Header = label, IsReadOnly = path is "PhraseText" or "WordText" or "LyricText",
                Binding = new Binding(path) { ValidatesOnExceptions = true, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus } });
        _grid.Columns.Add(new DataGridTextColumn { Header = "Vínculo", Binding = new Binding("LyricScopeLabel"), IsReadOnly = true });
        _grid.Columns.Add(new DataGridTextColumn { Header = "Confiança IA", Binding = new Binding("Confidence"), IsReadOnly = true });
        var reviewCheckStyle = new Style(typeof(CheckBox), (Style)FindResource(typeof(CheckBox)));
        reviewCheckStyle.Setters.Add(new Setter(UIElement.IsHitTestVisibleProperty, true)); reviewCheckStyle.Setters.Add(new Setter(UIElement.FocusableProperty, true));
        reviewCheckStyle.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center));
        reviewCheckStyle.Setters.Add(new EventSetter(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => { if (!_loading) { _graphDirty = true; QueueHistory(); DraftChanged?.Invoke(); } })));
        _grid.Columns.Add(new DataGridCheckBoxColumn { Header = "Revisado", Binding = new Binding("Reviewed") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, ElementStyle = reviewCheckStyle, EditingElementStyle = reviewCheckStyle });
        _grid.CellEditEnding += (_, e) => { if (e.Column.Header as string != "Revisado" && e.Row.Item is MusicReviewEvent item) { item.Reviewed = false; _graphDirty = true; Dispatcher.BeginInvoke(new Action(Draw)); } };
        _grid.CellEditEnding += (_, e) => { if (!_loading && e.EditAction == DataGridEditAction.Commit) { DraftChanged?.Invoke(); QueueHistory(); } };
        AddEditingTools(actions);
        var tableSection = new Expander { Header = "Tabela de eventos", IsExpanded = true, Content = CreateTablePanel(), VerticalContentAlignment = VerticalAlignment.Stretch }; Grid.SetRow(tableSection, 2); eventPanel.Children.Add(tableSection); _layoutSections.Add(tableSection); tabs.Items.Add(new TabItem { Header = "Eventos e vínculos", Content = eventPanel });
        var links = new WrapPanel();
        var linksSection = ResizableSections.Wrap("Vincular frase, palavra, sílaba ou letra / dividir evento", new ScrollViewer { Content = links, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 140, false);
        Grid.SetRow(linksSection, 1); eventPanel.Children.Add(linksSection); _layoutSections.Add(linksSection);
        links.Children.Add(new TextBlock { Text = "Frase:" }); var phrases = new ComboBox { Width = 240, ItemsSource = _lyrics?.Lines.Select(l => l.Text).ToArray() }; links.Children.Add(phrases);
        _phrasesCombo = phrases;
        links.Children.Add(new TextBlock { Text = "Palavra:" }); var words = new ComboBox { Width = 130 }; links.Children.Add(words);
        var scope = new ComboBox { Width = 100, ItemsSource = new Dictionary<string, string> { ["word"] = "Palavra", ["syllable"] = "Sílaba", ["phrase"] = "Frase", ["letter"] = "Letra" },
            DisplayMemberPath = "Value", SelectedValuePath = "Key", SelectedValue = "word" }; links.Children.Add(scope);
        links.Children.Add(new TextBlock { Text = "Caractere inicial (0):" }); var character = new TextBox { Width = 45, Text = "0" }; links.Children.Add(character);
        links.Children.Add(new TextBlock { Text = "Quantidade:" }); var length = new TextBox { Width = 45, Text = "1" }; links.Children.Add(length);
        var bind = new Button { Content = "Vincular ao selecionado", IsEnabled = _lyrics is not null }; links.Children.Add(bind);
        var unbind = new Button { Content = "Remover vínculo" }; links.Children.Add(unbind);
        var suggestSyllables=new Button{Content="Sugerir sílabas por tempo (não revisadas)"};links.Children.Add(suggestSyllables);
        suggestSyllables.Click+=(_,_)=>{if(_lyrics is null||!Commit())return;RecordHistory();var count=0;foreach(var note in _events.Where(n=>n.Kind=="note"&&!n.Reviewed&&n.LyricScope!="syllable")){if(_toLyricTime(note.Start) is double start&&_toLyricTime(note.End) is double end&&KaraokeSyllableAlignment.Suggest(note,_lyrics,start,end))count++;}_graphDirty=true;_grid.Items.Refresh();Draw();RecordHistory();DraftChanged?.Invoke();_status.Text=$"{count} vínculo(s) silábico(s) sugeridos; confira antes de aprovar.";};
        var fitMonophonic = new Button { Content = "Melodia única + encaixar na letra", ToolTip = "Separa as notas da voz sem sobrepor (remove arranjos/notas simultâneas) e encaixa cada nota nas sílabas ou palavras da letra." };
        links.Children.Add(fitMonophonic);
        fitMonophonic.Click += (_, _) => ApplyMonophonicLyricFit();
        var splitTime = new TextBox { Text = (selectedTime ?? 0).ToString("0.000", CultureInfo.InvariantCulture), Width = 80 }; links.Children.Add(splitTime);
        links.Children.Add(new TextBlock { Text = "Dividir palavra após caractere:" }); links.Children.Add(_splitCharacter);
        NumericFieldKeyboard.SetStep(character,1);NumericFieldKeyboard.SetStep(length,1);NumericFieldKeyboard.SetStep(splitTime,0.01);NumericFieldKeyboard.SetStep(_splitCharacter,1);
        var split = new Button { Content = "Dividir evento neste tempo" }; links.Children.Add(split);
        split.Click += (_, _) =>
        {
            try
            {
                SplitSelected(double.Parse(splitTime.Text.Replace(',', '.'), CultureInfo.InvariantCulture));
            }
            catch (Exception error) when (error is FormatException or OverflowException) { _status.Text = error.Message; }
        };
        phrases.SelectionChanged += (_, _) => { words.ItemsSource = phrases.SelectedIndex < 0 ? null : _lyrics!.Lines[phrases.SelectedIndex].Words.Select(w => w.Text).ToArray(); };
        _grid.SelectionChanged += (_, _) =>
        {
            if (_grid.SelectedItem is not MusicReviewEvent item) { Draw(); return; }
            if (_lyrics is not null && item.LyricsRevision is not null && !MusicEventReview.MatchesLyricsRevision(item.LyricsRevision, _lyrics))
                _status.Text = "A letra foi alterada. Refaça este vínculo antes de aprovar para exportação.";
            var time = toLyricTime(item.Start);
            if (_lyrics is not null && time is double t)
            {
                var line = _lyrics.Lines.ToList().FindIndex(l => t >= l.Start && t <= l.End);
                if (line >= 0)
                {
                    phrases.SelectedIndex = item.LineIndex ?? line;
                    words.SelectedIndex = item.WordIndex ?? Math.Max(0, _lyrics.Lines[line].Words.ToList().FindIndex(w => t >= w.Start && t <= w.End));
                }
            }
            scope.SelectedValue = item.LyricScope; character.Text = (item.CharacterStart ?? 0).ToString(); length.Text = (item.CharacterLength ?? 1).ToString(); Draw();
        };
        bind.Click += (_, _) =>
        {
            try
            {
                if (_grid.SelectedItem is not MusicReviewEvent item || _lyrics is null) return;
                MusicEventReview.Bind(item, _lyrics, phrases.SelectedIndex, words.SelectedIndex, (string)scope.SelectedValue,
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
                using var cancellation = new CancellationTokenSource(); _analysisWork = cancellation; cancelAnalysis.IsEnabled = true;
                try { var job = reanalyze(kind, this, cancellation.Token); _pendingAnalysis = job; var result = await job; if (result is not null) { if (Result.WordsIncluded && !result.WordsIncluded) { result.WordsIncluded = true; result.SourceLyricsRevision = Result.SourceLyricsRevision; result.WordSourceIds = Result.WordSourceIds.ToList(); result.Events.AddRange(_events.Where(e => e.Kind == "word").Select(e => e.Clone())); } Load(result); _status.Text = "Nova análise preparada. Revise os eventos antes de aplicar."; } }
                catch (OperationCanceledException) { _status.Text = "Análise cancelada."; }
                catch (Exception error) { _status.Text = error.Message; }
                finally { _analysisWork = null; cancelAnalysis.IsEnabled = false; _busy = false; actions.IsEnabled = apply.IsEnabled = _grid.IsEnabled = links.IsEnabled = !_invalidated; UpdateHistoryButtons(); }
            };
        }
        apply.Click += (_, _) => ApplyReviewNow();
        Closing += (_, e) =>
        {
            if (_busy) { e.Cancel = true; _analysisWork?.Cancel(); _status.Text = "Cancelando a análise…"; return; }
            try { if (!_invalidated) GetDraft(); }
            catch (FormatException error) { e.Cancel = true; _status.Text = error.Message; }
            if (!e.Cancel) _waveWork?.Cancel();
        };
        RoutedEventHandler layoutChanged = (_, _) => { if (!_loading && IsLoaded) DraftChanged?.Invoke(); };
        root.AddHandler(Expander.ExpandedEvent, layoutChanged); root.AddHandler(Expander.CollapsedEvent, layoutChanged);
        root.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent, new System.Windows.Controls.Primitives.DragCompletedEventHandler((_, _) => { if (!_loading && IsLoaded) DraftChanged?.Invoke(); }));
        root.SizeChanged += (_, _) => { if (!_loading && IsLoaded && !ResizeDeferral.IsActive(this)) DraftChanged?.Invoke(); };
        ResizeDeferral.Attach(this);
        if (selectedEventId is not null) _grid.SelectedItem = _events.FirstOrDefault(e => e.Id == selectedEventId);
        else if (selectedTime is double at)
        {
            _grid.SelectedItem = _events.FirstOrDefault(e => at >= e.Start && at < e.End);
            if (_grid.SelectedItem is null) _status.Text = "Nenhum evento neste ponto. Selecione um evento na tabela ou adicione uma nova linha.";
        }
    }
    internal bool HasEditedWords()
    {
        string Words(IEnumerable<MusicReviewEvent> events) => JsonSerializer.Serialize(events.Where(e => e.Kind == "word").OrderBy(e => e.Id).Select(e => new { e.Id, e.Label, e.Start, e.End, e.SourceWordId, e.JoinWithPrevious }));
        return Words(_events) != Words(JsonSerializer.Deserialize<MusicReviewEvent[]>(_baselineJson) ?? []);
    }
    internal bool ApplyReviewNow()
    {
        try
        {
            if (_busy || !Commit()) throw new FormatException("Corrija os campos destacados antes de aplicar.");
            PrepareReviewRequested?.Invoke();
            Result.Events = _events.Select(e => e.Clone()).OrderBy(e => e.Start).ToList();
            MusicEventReview.Validate(Result); _validateReview?.Invoke(Result);
            Result.Edited = Result.Edited || Result.AnalysisId != _baselineAnalysisId || JsonSerializer.Serialize(Result.Events) != _baselineJson;
            Result.UpdatedAt = DateTimeOffset.UtcNow; Applied?.Invoke(Result.Clone());
            _status.Text = "Revisão aplicada à mesa, às ondas e à partitura. Salve o .panda para preservar.";
            return true;
        }
        catch (Exception error) when (error is FormatException or InvalidOperationException) { _status.Text = error.Message; return false; }
    }
    private bool Commit() => _grid.CommitEdit(DataGridEditingUnit.Cell, true) && _grid.CommitEdit(DataGridEditingUnit.Row, true);
    private void Refresh(MusicReviewEvent item) { Commit(); _graphDirty = true; _grid.Items.Refresh(); _grid.SelectedItem = item; _grid.ScrollIntoView(item); Draw(); RecordHistory(); DraftChanged?.Invoke(); }
    private void Load(TrackEventReview review, bool record = true) { _loading = true; try { Result = review.Clone(); _events.Clear(); foreach (var item in Result.Events.OrderBy(e => e.Start)) _events.Add(item); _graphDirty = true; } finally { _loading = false; } Draw(); if (record) RecordHistory(); }
    private void Draw()
    {
        if (_graphDirty) { _graph.SetEvents(_events); _graphDirty = false; }
        UpdateTableCount();
        _graph.SelectEvents(_grid.SelectedItems.OfType<MusicReviewEvent>().Select(e => e.Id));
        UpdateBoundarySelection();
    }
    internal void SelectEvent(string? id, double? time)
    {
        Commit();
        _grid.SelectedItem = id is not null ? _events.FirstOrDefault(e => e.Id == id) :
            time.HasValue ? _events.FirstOrDefault(e => time >= e.Start && time < e.End) : null;
        if (_grid.SelectedItem is MusicReviewEvent selected && !IsEventVisible(selected)) { _grid.SelectedItem = null; _status.Text = "Este tipo está oculto na tabela. Altere os filtros para selecioná-lo."; }
        if (_grid.SelectedItem is not null) _grid.ScrollIntoView(_grid.SelectedItem);
        Draw();
    }
    internal void SelectGraphEvent(string id, bool extend)
    {
        if (!Commit()) return;
        var item = _events.FirstOrDefault(e => e.Id == id); if (item is null) return;
        if (!IsEventVisible(item)) { _status.Text = "Este tipo está oculto na tabela. Altere os filtros para selecioná-lo."; return; }
        if (!extend) _grid.SelectedItems.Clear();
        if (extend && _grid.SelectedItems.Contains(item)) _grid.SelectedItems.Remove(item); else if (!_grid.SelectedItems.Contains(item)) _grid.SelectedItems.Add(item);
        _grid.CurrentCell = new DataGridCellInfo(item, _grid.Columns[0]); _grid.ScrollIntoView(item); Draw();
    }
    internal void SplitSelected(double time)
    {
        if (!Commit()) throw new FormatException("Corrija os campos destacados."); RecordHistory();
        if (_grid.SelectedItem is not MusicReviewEvent item) return;
        MusicReviewEvent after;
        if (item.Kind == "word")
        {
            var offsets = StringInfo.ParseCombiningCharacters(item.Label); if (offsets.Length < 2) throw new FormatException("A palavra precisa ter ao menos dois caracteres para dividir.");
            var character = int.TryParse(_splitCharacter.Text, out var chosen) ? chosen : offsets[Math.Clamp((int)Math.Round((time - item.Start) / (item.End - item.Start) * offsets.Length), 1, offsets.Length - 1)];
            after = MusicEventReview.SplitWord(item, time, character);
        }
        else after = MusicEventReview.Split(item, time);
        _events.Add(after); Refresh(after);
    }
    internal void MergeSelected(string? label)
    {
        if (!Commit()) throw new FormatException("Corrija os campos destacados.");
        RecordHistory();
        var selected = _grid.SelectedItems.OfType<MusicReviewEvent>().ToArray();
        var merged = MusicEventReview.Merge(selected, label);
        foreach (var item in selected) _events.Remove(item); _events.Add(merged); Refresh(merged);
        _status.Text = "Eventos unidos. Confira o intervalo e os vínculos antes de aplicar a revisão.";
    }
    private TrackEventReview Snapshot() { var state = Result.Clone(); state.Events = _events.OrderBy(e => e.Start).ThenBy(e => e.End).Select(e => e.Clone()).ToList(); return state; }
    private void QueueHistory()
    {
        if (_loading || _historyQueued) return; _historyQueued = true;
        Dispatcher.BeginInvoke(new Action(() => { _historyQueued = false; if (!_loading) { foreach (var word in _events.Where(e => e.Kind == "word")) word.WordText = word.LyricText = word.Label; RecordHistory(); if (_grid.Items is IEditableCollectionView { IsEditingItem: false, IsAddingNew: false }) _grid.Items.Refresh(); _graphDirty = true; Draw(); } }));
    }
    private void RecordHistory()
    {
        if (_loading) return; var next = Snapshot();
        if (next.AnalysisId == _historyCurrent.AnalysisId && next.TimeBase == _historyCurrent.TimeBase && JsonSerializer.Serialize(next.Events) == JsonSerializer.Serialize(_historyCurrent.Events)) return;
        _undo.Add(_historyCurrent); if (_undo.Count > 40) _undo.RemoveAt(0); _redo.Clear(); _historyCurrent = next; UpdateHistoryButtons();
    }
    private void UpdateHistoryButtons() { _undoButton.IsEnabled = _undo.Count > 0 && !_busy; _redoButton.IsEnabled = _redo.Count > 0 && !_busy; CommandManager.InvalidateRequerySuggested(); }
    internal void UndoEdit() => NavigateHistory(_undo, _redo);
    internal void RedoEdit() => NavigateHistory(_redo, _undo);
    private void NavigateHistory(List<TrackEventReview> from, List<TrackEventReview> to)
    {
        if (_busy || !Commit()) return; RecordHistory(); if (from.Count == 0) return;
        var selected = (_grid.SelectedItem as MusicReviewEvent)?.Id;
        to.Add(Snapshot()); var target = from[^1]; from.RemoveAt(from.Count - 1); Load(target, false); _historyCurrent = Snapshot();
        _grid.SelectedItem = _events.FirstOrDefault(e => e.Id == selected) ?? _events.FirstOrDefault(); Draw(); UpdateHistoryButtons(); DraftChanged?.Invoke();
        _status.Text = "Rascunho restaurado. Aplique a revisão para atualizar a mesa.";
    }
    private void UpdateBoundarySelection() => _graph.SetBoundaryEditing((_grid.SelectedItem as MusicReviewEvent)?.Id, _timeEdge);
    internal void ConfigureSnap(Func<(double Bpm,double Origin)> timing,Func<IEnumerable<double>>? lyrics=null)=>_graph.ConfigureSnap(timing,lyrics);
    internal void ConfigureSyllables(Func<IEnumerable<(string Text,double Start,double End)>> lyrics)=>_graph.ConfigureSyllables(lyrics);
    internal void AdjustBoundary(string id, string edge, double time)
    {
        try
        {
            if (!Commit()) throw new FormatException("Corrija os campos destacados.");
            RecordHistory();
            var item = _events.FirstOrDefault(e => e.Id == id); if (item is null) return;
            var candidate = item.Clone(); if (edge == "start") candidate.Start = time; else if (edge == "move") { candidate.Start = time; candidate.End = time + item.End - item.Start; } else candidate.End = time;
            MusicEventReview.Validate(new TrackEventReview { Events = [candidate] });
            item.Start = candidate.Start; item.End = candidate.End; item.Reviewed = false;
            if(item.Kind=="note"&&_lyrics is not null&&_toLyricTime(item.Start) is double lyricStart&&_toLyricTime(item.End) is double lyricEnd)
                KaraokeSyllableAlignment.Suggest(item,_lyrics,lyricStart,lyricEnd);
            Refresh(item);
        }
        catch (FormatException error) { _status.Text = error.Message; _graphDirty = true; Draw(); }
    }
    internal void CaptureLayout(KaraokeViewLayout layout, string key)
    {
        layout.Waves[key] = _graph.CaptureView();
        layout.Tables[key] = _tableState.Clone();
        foreach (var (id, preset) in _presets) layout.Presets[id] = preset.Clone();
        foreach (var section in _layoutSections) StemMixerWindow.SaveLayoutSection(layout, key + ":" + section.Header, section);
        if (double.IsFinite(Width)) layout.Sizes[key + ":width"] = Width; if (double.IsFinite(Height)) layout.Sizes[key + ":height"] = Height;
    }
    internal void RestoreLayout(KaraokeViewLayout layout, string key)
    {
        _loading = true;
        try {
        SetAvailablePresets(layout.Presets.Values);
        if (layout.Waves.TryGetValue(key, out var view)) _graph.RestoreView(view);
        if (layout.Tables.TryGetValue(key, out var table)) RestoreTableSettings(table);
        else if (view is not null) { var migrated = _tableState.Clone(); migrated.Notes = view.Notes; migrated.Chords = view.Chords; migrated.Beats = view.Beats; RestoreTableSettings(migrated); }
        foreach (var section in _layoutSections) StemMixerWindow.RestoreLayoutSection(layout, key + ":" + section.Header, section);
        if (layout.Sizes.TryGetValue(key + ":width", out var width)) Width = Math.Clamp(width, MinWidth, Math.Max(MinWidth, SystemParameters.WorkArea.Width));
        if (layout.Sizes.TryGetValue(key + ":height", out var height)) Height = Math.Clamp(height, MinHeight, Math.Max(MinHeight, SystemParameters.WorkArea.Height));
        } finally { _loading = false; }
    }
    internal TrackEventReview GetOverlayDraft(){var draft=Result.Clone();draft.Events=_events.Select(e=>e.Clone()).ToList();return draft;}
    internal TrackEventReview GetDraft()
    {
        if (!Commit()) throw new FormatException("Corrija os campos destacados antes de fechar ou salvar a sessão.");
        var draft = Result.Clone(); draft.Events = _events.Select(e => e.Clone()).OrderBy(e => e.Start).ToList();
        draft.Edited = draft.Edited || draft.AnalysisId != _baselineAnalysisId || JsonSerializer.Serialize(draft.Events) != _baselineJson;
        return draft;
    }
    internal void MergeIncomingAnalysis(TrackEventReview review)
    {
        if (!Commit()) return;
        var selected = (_grid.SelectedItem as MusicReviewEvent)?.Id;
        RecordHistory(); Load(review); SelectEvent(selected, null); DraftChanged?.Invoke();
    }
    internal void AcceptApplied(TrackEventReview review)
    {
        var selected = (_grid.SelectedItem as MusicReviewEvent)?.Id;
        if (Result.WordsIncluded && Result.SourceLyricsRevision != review.SourceLyricsRevision) { _undo.Clear(); _redo.Clear(); UpdateHistoryButtons(); }
        Load(review, false); _historyCurrent = Snapshot(); _baselineJson = JsonSerializer.Serialize(review.Events); _baselineAnalysisId = review.AnalysisId;
        SelectEvent(selected, null);
    }
    internal void InvalidateContext()
    {
        _invalidated = true; IsEnabled = false; _waveWork?.Cancel(); _analysisWork?.Cancel();
        Title += " · sessão substituída";
    }
    internal void SetAudioPath(string path) => _graph.AudioPath = path;
    internal async Task StopWorkAsync()
    {
        _analysisWork?.Cancel(); _waveWork?.Cancel();
        if (_pendingAnalysis is { } task) { try { await task; } catch { } }
    }
    internal void LoadWaveform(Func<CancellationToken, Task<StemWaveform?>> loader)
    {
        Loaded += async (_, _) =>
        {
            using var cancellation = new CancellationTokenSource(); _waveWork = cancellation;
            try { var wave = await loader(cancellation.Token); if (!cancellation.IsCancellationRequested && wave is not null) _graph.SetWaveform(wave); }
            catch (OperationCanceledException) { }
            catch (Exception error) { _status.Text = $"Forma de onda indisponível: {error.Message}"; }
            finally { if (ReferenceEquals(_waveWork, cancellation)) _waveWork = null; }
        };
    }
}
