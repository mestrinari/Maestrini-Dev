using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

internal sealed partial class MusicEventReviewWindow
{
    private EventTableViewState _tableState = new();
    internal event Action<EventTableViewState>? DisplaySettingsChanged;
    internal event Action<InstrumentViewPreset>? PresetSaved;
    private readonly CheckBox _notesFilter = new() { Content = "Notas", IsChecked = true };
    private readonly CheckBox _chordsFilter = new() { Content = "Acordes", IsChecked = true };
    private readonly CheckBox _wordsFilter = new() { Content = "Palavras", IsChecked = true };
    private readonly CheckBox _beatsFilter = new() { Content = "Batidas", IsChecked = true };
    private readonly TextBlock _tableCount = new() { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _sortRows = new();
    private bool _updatingTableControls;
    private static readonly Dictionary<string, string> SortChoices = new()
    { ["Kind"] = "Tipo", ["Start"] = "Início", ["End"] = "Fim", ["Label"] = "Nota/acorde", ["Midi"] = "Altura MIDI",
      ["PhraseText"] = "Frase", ["WordText"] = "Palavra", ["LyricText"] = "Letra/sílaba", ["LyricStart"]="Início letra",["LyricEnd"]="Fim letra",["LyricScopeLabel"] = "Vínculo", ["Confidence"] = "Confiança IA", ["Reviewed"] = "Revisado" };
    private static string ColumnKey(DataGridColumn column) => column is DataGridBoundColumn { Binding: Binding binding } ? binding.Path.Path : "Kind";
    private HashSet<string> _scoreRevealIds=[];
    internal void SelectScoreEvent(string id)=>SelectScoreEvents([id]);
    internal void SelectScoreEvents(IEnumerable<string> ids)
    {
        if(!Commit())return;_scoreRevealIds=ids.ToHashSet();_graph.RevealScoreEvents(_scoreRevealIds);
        CollectionViewSource.GetDefaultView(_events).Refresh();_grid.SelectedItems.Clear();
        foreach(var item in _events.Where(e=>_scoreRevealIds.Contains(e.Id)))_grid.SelectedItems.Add(item);
        if(_grid.SelectedItems.Count>0)_grid.ScrollIntoView(_grid.SelectedItems[0]);Draw();
    }
    private bool IsEventVisible(MusicReviewEvent item) => _scoreRevealIds.Contains(item.Id) || (item.Kind switch { "note" => _tableState.Notes, "chord" => _tableState.Chords, "beat" => _tableState.Beats, "word" => _tableState.Words, _ => true });
    private FrameworkElement CreateTablePanel()
    {
        var panel = new DockPanel(); var toolbar = new StackPanel(); DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);
        toolbar.Children.Add(CreatePresetPanel());
        var filters = new WrapPanel { Margin = new Thickness(0, 4, 0, 4), ToolTip = "Preferências de visualização desta trilha. Todos os eventos continuam preservados na revisão e no JSON." }; toolbar.Children.Add(filters);
        filters.Children.Add(new TextBlock { Text = "Mostrar:", VerticalAlignment = VerticalAlignment.Center });
        foreach (var box in new[] { _notesFilter, _chordsFilter, _beatsFilter })
        {
            box.Margin = new Thickness(6, 0, 6, 0); filters.Children.Add(box);
            box.Click += (_, _) => SetVisibleKinds(_notesFilter.IsChecked == true, _chordsFilter.IsChecked == true, _beatsFilter.IsChecked == true);
        }
        _wordsFilter.Margin = new Thickness(6, 0, 6, 0); filters.Children.Add(_wordsFilter); _wordsFilter.Click += (_, _) => SetWordsVisible(_wordsFilter.IsChecked == true);
        var columns = new Button { Content = "Colunas…", ToolTip = "Escolher as colunas visíveis da tabela." }; filters.Children.Add(columns);
        columns.Click += (_, _) =>
        {
            var menu = new ContextMenu();
            foreach (var column in _grid.Columns)
            {
                var key = ColumnKey(column); var option = new MenuItem { Header = column.Header, IsCheckable = true, IsChecked = column.Visibility == Visibility.Visible, StaysOpenOnClick = true };
                option.Click += (_, _) => { SetColumnVisible(key, option.IsChecked); option.IsChecked = column.Visibility == Visibility.Visible; }; menu.Items.Add(option);
            }
            columns.ContextMenu = menu; menu.PlacementTarget = columns; menu.IsOpen = true;
        };
        filters.Children.Add(_tableCount);
        var sortSection = new Expander { Header = "Ordenação por prioridade (ou Shift + clique nos cabeçalhos)", Margin = new Thickness(0, 0, 0, 4) };
        toolbar.Children.Add(sortSection); var sortPanel = new StackPanel(); sortSection.Content = sortPanel;
        sortPanel.Children.Add(new ScrollViewer { Content = _sortRows, MaxHeight = 145, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var sortTools = new WrapPanel(); sortPanel.Children.Add(sortTools);
        var add = new Button { Content = "Adicionar critério" }; var chronological = new Button { Content = "Ordem temporal" };
        sortTools.Children.Add(add); sortTools.Children.Add(chronological);
        sortTools.Children.Add(new TextBlock { Text = "A primeira regra tem prioridade. Tempos resolvem os empates.", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        add.Click += (_, _) =>
        {
            var next = SortChoices.Keys.FirstOrDefault(k => !_tableState.Sort.Any(s => s.Property == k));
            if (next is not null) SetTableSort(_tableState.Sort.Append(new EventTableSort { Property = next }));
        };
        chronological.Click += (_, _) => SetTableSort([new() { Property = "Start" }, new() { Property = "End" }]);
        foreach (var column in _grid.Columns) column.SortMemberPath = ColumnKey(column);
        _grid.Sorting += (_, e) =>
        {
            e.Handled = true; var key = e.Column.SortMemberPath;
            var previous = _tableState.Sort.FirstOrDefault(s => s.Property == key);
            var sorts = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? _tableState.Sort.Select(s => new EventTableSort { Property = s.Property, Descending = s.Descending }).ToList() : [];
            var found = sorts.FirstOrDefault(s => s.Property == key);
            if (found is null) sorts.Add(new() { Property = key, Descending = previous is not null && !previous.Descending }); else found.Descending = !found.Descending;
            SetTableSort(sorts);
        };
        _grid.AddingNewItem += (_, e) =>
        {
            var kind = _tableState.Notes ? "note" : _tableState.Chords ? "chord" : "beat";
            e.NewItem = new MusicReviewEvent { Kind = kind, Label = kind == "note" ? "C4" : kind == "chord" ? "C" : "Batida" };
        };
        panel.Children.Add(_grid); ApplyTableView(); RebuildSortControls(); return panel;
    }
    internal void SetVisibleKinds(bool notes, bool chords, bool beats)
    {
        if (_updatingTableControls) return;
        if (!Commit()) { SyncTableControls(); _status.Text = "Corrija a célula antes de mudar os filtros."; return; }
        _tableState.PresetId = null; _tableState.PresetWasAutomatic = false;
        _tableState.Notes = notes; _tableState.Chords = chords; _tableState.Beats = beats; ApplyTableView(); SyncTableControls(); NotifyTableViewChanged();
    }
    internal void SetWordsVisible(bool words)
    {
        if (_updatingTableControls || !Commit()) { SyncTableControls(); return; }
        _tableState.Words = words; ApplyTableView(); SyncTableControls(); NotifyTableViewChanged();
    }
    internal void SetColumnVisible(string key, bool visible)
    {
        if (!Commit()) { _status.Text = "Corrija a célula antes de ocultar colunas."; return; }
        var column = _grid.Columns.FirstOrDefault(c => ColumnKey(c) == key); if (column is null) return;
        if (!visible && column.Visibility == Visibility.Visible && _grid.Columns.Count(c => c.Visibility == Visibility.Visible) == 1) { _status.Text = "Mantenha pelo menos uma coluna visível."; return; }
        _tableState.HiddenColumns.RemoveAll(k => k == key); if (!visible) _tableState.HiddenColumns.Add(key);
        column.Visibility = visible ? Visibility.Visible : Visibility.Collapsed; NotifyTableViewChanged();
    }
    internal void SetTableSort(IEnumerable<EventTableSort> rules)
    {
        if (_updatingTableControls || !Commit()) return;
        _tableState.Sort = rules.Where(r => SortChoices.ContainsKey(r.Property)).DistinctBy(r => r.Property).Take(SortChoices.Count).Select(r => new EventTableSort { Property = r.Property, Descending = r.Descending }).ToList();
        ApplyTableView(); RebuildSortControls(); NotifyTableViewChanged();
    }
    private void ApplyTableView()
    {
        var selected = _grid.SelectedItems.OfType<MusicReviewEvent>().Where(IsEventVisible).ToArray();
        var view = CollectionViewSource.GetDefaultView(_events);
        using (view.DeferRefresh())
        {
            view.Filter = value => value is not MusicReviewEvent item || IsEventVisible(item);
            view.SortDescriptions.Clear();
            foreach (var sort in _tableState.Sort) view.SortDescriptions.Add(new(sort.Property, sort.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending));
            foreach (var key in new[] { "Start", "End", "Id" }.Where(k => !_tableState.Sort.Any(s => s.Property == k))) view.SortDescriptions.Add(new(key, ListSortDirection.Ascending));
        }
        foreach (var column in _grid.Columns) { var rule = _tableState.Sort.FirstOrDefault(s => s.Property == ColumnKey(column)); column.SortDirection = rule is null ? null : rule.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending; }
        _grid.CanUserAddRows = _tableState.Notes || _tableState.Chords || _tableState.Beats;
        _grid.SelectedItems.Clear(); foreach (var item in selected) _grid.SelectedItems.Add(item); UpdateTableCount();
    }
    private void SyncTableControls()
    {
        _updatingTableControls = true;
        try { _notesFilter.IsChecked = _tableState.Notes; _chordsFilter.IsChecked = _tableState.Chords; _beatsFilter.IsChecked = _tableState.Beats; _wordsFilter.IsChecked = _tableState.Words; }
        finally { _updatingTableControls = false; }
        _graph.SetEventVisibility(_tableState.Notes, _tableState.Chords, _tableState.Beats); _graph.SetWordVisibility(_tableState.Words); SyncPresetSelection();
    }
    private void RebuildSortControls()
    {
        _updatingTableControls = true;
        try
        {
            _sortRows.Children.Clear();
            for (var i = 0; i < _tableState.Sort.Count; i++)
            {
                var index = i; var rule = _tableState.Sort[i]; var row = new WrapPanel(); _sortRows.Children.Add(row);
                row.Children.Add(new TextBlock { Text = $"{i + 1}º", Width = 25, VerticalAlignment = VerticalAlignment.Center });
                var field = new ComboBox { Width = 155, ItemsSource = SortChoices.ToArray(), DisplayMemberPath = "Value", SelectedValuePath = "Key", SelectedValue = rule.Property }; row.Children.Add(field);
                var direction = new ComboBox { Width = 125, ItemsSource = new[] { "Crescente", "Decrescente" }, SelectedIndex = rule.Descending ? 1 : 0 }; row.Children.Add(direction);
                field.SelectionChanged += (_, _) => { if (!_updatingTableControls && field.SelectedValue is string value) { var copy = _tableState.Clone().Sort; copy[index].Property = value; SetTableSort(copy); } };
                direction.SelectionChanged += (_, _) => { if (!_updatingTableControls) { var copy = _tableState.Clone().Sort; copy[index].Descending = direction.SelectedIndex == 1; SetTableSort(copy); } };
                foreach (var (text, delta) in new[] { ("↑", -1), ("↓", 1), ("Remover", 0) })
                {
                    var button = new Button { Content = text, IsEnabled = delta == 0 || index + delta >= 0 && index + delta < _tableState.Sort.Count };
                    button.Click += (_, _) => { var copy = _tableState.Clone().Sort; if (delta == 0) copy.RemoveAt(index); else (copy[index], copy[index + delta]) = (copy[index + delta], copy[index]); SetTableSort(copy); }; row.Children.Add(button);
                }
            }
        }
        finally { _updatingTableControls = false; }
    }
    private void UpdateTableCount() { if (_grid is null) return; var visible = _grid.Items.Count - (_grid.Items.Contains(CollectionView.NewItemPlaceholder) ? 1 : 0); _tableCount.Text = $"{visible} de {_events.Count} eventos"; }
    private void NotifyTableViewChanged() { Draw(); if (!_loading) { DisplaySettingsChanged?.Invoke(_tableState.Clone()); if (IsLoaded) DraftChanged?.Invoke(); } }
    internal bool TryApplyDisplaySettings(EventTableViewState state)
    {
        if (!Commit()) { _status.Text = "Corrija a célula antes de mudar os filtros."; return false; }
        RestoreTableSettings(state); Draw(); return true;
    }
    private void RestoreTableSettings(EventTableViewState state)
    {
        _tableState = state.Clone(); _tableState.Sort = _tableState.Sort.Where(r => SortChoices.ContainsKey(r.Property)).DistinctBy(r => r.Property).Take(SortChoices.Count).ToList();
        foreach (var column in _grid.Columns) column.Visibility = _tableState.HiddenColumns.Contains(ColumnKey(column)) ? Visibility.Collapsed : Visibility.Visible;
        if (_grid.Columns.All(c => c.Visibility != Visibility.Visible)) { _grid.Columns[0].Visibility = Visibility.Visible; _tableState.HiddenColumns.Remove("Kind"); }
        ApplyTableView(); SyncTableControls(); RebuildSortControls();
    }
}
