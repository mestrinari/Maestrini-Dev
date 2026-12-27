using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

internal sealed partial class MusicEventReviewWindow
{
    private readonly Dictionary<string, InstrumentViewPreset> _presets = [];
    private readonly ComboBox _presetBox = new() { Width = 255, DisplayMemberPath = "Name", SelectedValuePath = "Id" };
    private bool _updatingPresets;
    private readonly TextBlock _presetOrigin = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
    private FrameworkElement CreatePresetPanel()
    {
        var panel = new WrapPanel(); panel.Children.Add(new TextBlock { Text = "Preset do instrumento:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }); panel.Children.Add(_presetBox); panel.Children.Add(_presetOrigin);
        var name = new TextBox { Width = 155, ToolTip = "Nome de um novo preset com os filtros atuais (notas, acordes e batidas)." }; panel.Children.Add(name);
        var save = new Button { Content = "Salvar preset…", ToolTip = "Guarda os filtros atuais como preset neste pacote .panda." }; panel.Children.Add(save);
        save.Click += (_, _) => { try { SavePreset(name.Text); name.Clear(); } catch (FormatException error) { _status.Text = error.Message; } };
        _presetBox.SelectionChanged += (_, _) =>
        {
            if (_updatingPresets || _presetBox.SelectedValue is not string id) return;
            if (id.Length > 0) ApplyPreset(id);
            else if (_tableState.PresetId is not null) { _tableState.PresetId = null; _tableState.PresetWasAutomatic = false; SyncPresetSelection(); NotifyTableViewChanged(); }
        };
        RefreshPresetChoices(); return panel;
    }
    internal void SetAvailablePresets(IEnumerable<InstrumentViewPreset> presets)
    {
        _presets.Clear(); foreach (var preset in presets) _presets[preset.Id] = preset.Clone(); RefreshPresetChoices();
    }
    private void RefreshPresetChoices()
    {
        _updatingPresets = true;
        try { _presetBox.ItemsSource = new[] { new InstrumentViewPreset { Id = "", Name = "Personalizado" } }.Concat(InstrumentViewPreset.BuiltIns).Concat(_presets.Values.OrderBy(p => p.Name)).ToArray(); }
        finally { _updatingPresets = false; }
        SyncPresetSelection();
    }
    private void SyncPresetSelection()
    {
        _updatingPresets = true;
        try { _presetOrigin.Text = _tableState.PresetWasAutomatic ? "Automático pelo nome" : "Escolha manual"; _presetBox.SelectedValue = _tableState.PresetId ?? ""; if (_presetBox.SelectedIndex < 0) _presetBox.SelectedValue = ""; }
        finally { _updatingPresets = false; }
    }
    internal void ApplyPreset(string id)
    {
        var preset = InstrumentViewPreset.BuiltIns.FirstOrDefault(p => p.Id == id) ?? _presets.GetValueOrDefault(id);
        if (preset is null) { _status.Text = "Preset não encontrado."; return; }
        if (!Commit()) { _status.Text = "Corrija a célula antes de aplicar um preset."; SyncPresetSelection(); return; }
        _tableState.Notes = preset.Notes; _tableState.Chords = preset.Chords; _tableState.Beats = preset.Beats; _tableState.PresetId = id; _tableState.PresetWasAutomatic = false;
        ApplyTableView(); SyncTableControls(); NotifyTableViewChanged(); _status.Text = "Preset aplicado à tabela, ao gráfico e às ondas desta trilha.";
    }
    internal string SavePreset(string name)
    {
        name = name.Trim(); if (name.Length == 0 || name.Length > 80) throw new FormatException("Informe um nome entre 1 e 80 caracteres para o preset.");
        if (_presets.Values.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) throw new FormatException("Já existe um preset com esse nome neste pacote. Escolha outro nome.");
        if (!Commit()) throw new FormatException("Corrija a célula antes de salvar o preset.");
        var preset = new InstrumentViewPreset { Id = "user:" + Guid.NewGuid().ToString("N"), Name = name, Notes = _tableState.Notes, Chords = _tableState.Chords, Beats = _tableState.Beats };
        _presets[preset.Id] = preset; _tableState.PresetId = preset.Id; _tableState.PresetWasAutomatic = false;
        PresetSaved?.Invoke(preset.Clone()); RefreshPresetChoices(); NotifyTableViewChanged(); _status.Text = "Preset criado. Salve o .panda para mantê-lo no pacote."; return preset.Id;
    }
}
