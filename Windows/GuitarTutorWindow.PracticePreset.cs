using System.IO;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor.Rhythm;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private static PracticePresetStore CreatePracticePresetStore() => new(Path.Combine(RhythmDataDirectory, "PracticePresets"));

    private int SelectedBeatPreviewSpeed() => BeatPreviewSpeed.SelectedItem is ComboBoxItem { Tag: string value }
        && int.TryParse(value, out var percent) ? percent : 100;

    private async void SavePracticePreset_Click(object sender, RoutedEventArgs e) =>
        await SavePracticePresetAsync(CreatePracticePresetStore());

    private async void LoadPracticePreset_Click(object sender, RoutedEventArgs e) =>
        await LoadPracticePresetAsync(CreatePracticePresetStore());

    private async void ListPracticePresets_Click(object sender, RoutedEventArgs e) =>
        await ListPracticePresetsAsync(CreatePracticePresetStore());

    internal Task ListPracticePresetsAsync(PracticePresetStore store)
    {
        if (!CanTransferPracticePresets || _audioPath is not { } audio) return Task.CompletedTask;

        var revision = _rhythmAudioRevision;
        return RunInspectionAsync(token => store.ListAsync(audio, token),
            () => ReferenceEquals(revision, _rhythmAudioRevision),
            "Consultando ajustes de estudo…", "Consulta de ajustes", text => PracticePresetStatus.Text = text,
            entries =>
            {
                ShowPracticeNames(entries, PracticePresetNames.Text);
                return entries.Length == 0 ? "Ainda não há ajuste salvo para este áudio."
                    : $"{entries.Length} ajuste(s) disponível(is) para este áudio.";
            });
    }

    private bool CanEditPracticePreset => IsIdle && HasExportableBeats && _audioPreview != AudioPreview.BeatGuide;

    internal Task SavePracticePresetAsync(PracticePresetStore store)
    {
        if (!CanEditPracticePreset || _audioPath is not { } path) return Task.CompletedTask;
        var revision = _rhythmAudioRevision;
        var preset = new PracticePreset(PracticePreset.CurrentVersion, BeatPreviewStart.Value, BeatPreviewEnd.Value,
            BeatPreviewLoop.IsChecked == true, SelectedBeatPreviewSpeed(), BeatPreviewClickVolume.Value)
        {
            CountIn = BeatPreviewCountIn.IsChecked == true
        };
        var name = PracticePresetNames.Text;
        return RunInspectionAsync(token => store.SaveAsync(path, preset, token, name),
            () => ReferenceEquals(revision, _rhythmAudioRevision),
            "Salvando ajuste de estudo…", "Gravação do ajuste", text => PracticePresetStatus.Text = text,
            entries =>
            {
                var savedName = PracticePresetStore.NormalizeName(name);
                ShowPracticeNames(entries, savedName);
                return $"Ajuste salvo: {savedName}.";
            }, preserveCompletedResult: true);
    }

    internal Task LoadPracticePresetAsync(PracticePresetStore store)
    {
        if (!CanEditPracticePreset || _audioPath is not { } path) return Task.CompletedTask;
        var revision = _rhythmAudioRevision;
        var name = PracticePresetNames.Text;
        return RunInspectionAsync(async token =>
        {
            var requested = PracticePresetStore.NormalizeName(name);
            var entries = await store.ListAsync(path, token).ConfigureAwait(false);
            var match = entries.FirstOrDefault(entry => StringComparer.OrdinalIgnoreCase.Equals(entry.Name, requested));
            if (match is null && entries.Length == 1 && requested == PracticePresetStore.DefaultName)
                match = entries[0];
            return (Entries: entries, Name: requested, Match: match);
        }, () => ReferenceEquals(revision, _rhythmAudioRevision),
            "Carregando ajuste de estudo…", "Leitura do ajuste", text => PracticePresetStatus.Text = text,
            result =>
            {
                ShowPracticeNames(result.Entries, result.Match?.Name ?? result.Name);
                if (result.Entries.Length > 0 && result.Match is null)
                    return "Escolha um ajuste da lista e clique em Carregar.";
                return ApplyPracticePreset(result.Match?.Preset);
            });
    }

    private void PracticePresetNames_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdatePracticeManagementButtons();

    private void UpdatePracticeManagementButtons()
    {
        if (RenamePracticePresetButton is null || ImportPracticeBackupButton is null || ListPracticePresetsButton is null) return;
        var available = CanEditPracticePreset && PracticePresetNames.SelectedItem is string;
        RenamePracticePresetButton.IsEnabled = available;
        DeletePracticePresetButton.IsEnabled = available;
        ListPracticePresetsButton.IsEnabled = CanTransferPracticePresets;
        ExportPracticeBackupButton.IsEnabled = CanTransferPracticePresets;
        ImportPracticeBackupButton.IsEnabled = CanTransferPracticePresets;
    }

    private async void RenamePracticePreset_Click(object sender, RoutedEventArgs e)
    {
        if (!CanEditPracticePreset || PracticePresetNames.SelectedItem is not string name) return;

        var newName = PromptPracticePresetName(name);
        if (newName is not null)
            await RenamePracticePresetAsync(CreatePracticePresetStore(), name, newName);
    }

    private async void DeletePracticePreset_Click(object sender, RoutedEventArgs e)
    {
        if (!CanEditPracticePreset || PracticePresetNames.SelectedItem is not string name) return;
        var answer = ShowOwnedMessageBox($"Excluir o ajuste “{name}” deste áudio?", "Excluir ajuste de estudo",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes)
            await DeletePracticePresetAsync(CreatePracticePresetStore(), name);
    }

    internal Task RenamePracticePresetAsync(PracticePresetStore store, string name, string newName)
    {
        if (!CanEditPracticePreset || _audioPath is not { } path) return Task.CompletedTask;
        var revision = _rhythmAudioRevision;
        return RunInspectionAsync(token => store.RenameAsync(path, name, newName, token),
            () => ReferenceEquals(revision, _rhythmAudioRevision), "Renomeando ajuste…", "Alteração do nome",
            text => PracticePresetStatus.Text = text, entries =>
            {
                var renamed = PracticePresetStore.NormalizeName(newName);
                ShowPracticeNames(entries, renamed);
                return $"Ajuste renomeado: {renamed}.";
            }, preserveCompletedResult: true);
    }

    internal Task DeletePracticePresetAsync(PracticePresetStore store, string name)
    {
        if (!CanEditPracticePreset || _audioPath is not { } path) return Task.CompletedTask;
        var revision = _rhythmAudioRevision;
        return RunInspectionAsync(token => store.DeleteAsync(path, name, token),
            () => ReferenceEquals(revision, _rhythmAudioRevision), "Excluindo ajuste…", "Exclusão do ajuste",
            text => PracticePresetStatus.Text = text, entries =>
            {
                ShowPracticeNames(entries, entries.FirstOrDefault()?.Name ?? PracticePresetStore.DefaultName);
                return $"Ajuste excluído: {name}.";
            }, preserveCompletedResult: true);
    }

    private bool CanTransferPracticePresets => IsIdle && _audioPath is not null && _audioPreview != AudioPreview.BeatGuide;

    private async void ExportPracticeBackup_Click(object sender, RoutedEventArgs e)
    {
        if (!CanTransferPracticePresets || _audioPath is not { } audio) return;
        var dialog = new SaveFileDialog
        {
            Filter = "Backup de ajustes do Panda (*.json)|*.json", DefaultExt = ".json",
            FileName = Path.GetFileNameWithoutExtension(audio) + "-ajustes.json", OverwritePrompt = true
        };
        if (ShowFileDialog(dialog) == true)
            await ExportPracticeBackupAsync(CreatePracticePresetStore(), dialog.FileName);
    }

    private async void ImportPracticeBackup_Click(object sender, RoutedEventArgs e)
    {
        if (!CanTransferPracticePresets) return;
        var dialog = new OpenFileDialog { Filter = "Backup de ajustes do Panda (*.json)|*.json", CheckFileExists = true };
        if (ShowFileDialog(dialog) == true)
            await ImportPracticeBackupAsync(CreatePracticePresetStore(), dialog.FileName);
    }

    internal Task ExportPracticeBackupAsync(PracticePresetStore store, string destination)
    {
        if (!CanTransferPracticePresets || _audioPath is not { } audio) return Task.CompletedTask;
        var revision = _rhythmAudioRevision;
        return RunInspectionAsync(token => store.ExportBackupAsync(audio, destination, token),
            () => ReferenceEquals(revision, _rhythmAudioRevision), "Exportando ajustes…", "Exportação do backup",
            text => PracticePresetStatus.Text = text, count => $"Backup salvo com {count} ajuste(s).",
            preserveCompletedResult: true);
    }

    internal Task ImportPracticeBackupAsync(PracticePresetStore store, string source)
    {
        if (!CanTransferPracticePresets || _audioPath is not { } audio) return Task.CompletedTask;
        var revision = _rhythmAudioRevision;
        var selected = PracticePresetNames.SelectedItem as string;
        return RunInspectionAsync(token => store.ImportBackupAsync(audio, source, token),
            () => ReferenceEquals(revision, _rhythmAudioRevision), "Importando ajustes…", "Importação do backup",
            text => PracticePresetStatus.Text = text, result =>
            {
                ShowPracticeNames(result.Entries, selected ?? result.Entries.FirstOrDefault()?.Name ?? PracticePresetStore.DefaultName);
                return $"{result.Added} ajuste(s) importado(s) · {result.Skipped} já existia(m).";
            }, preserveCompletedResult: true);
    }

    private string? PromptPracticePresetName(string currentName)
    {
        var input = new TextBox { Text = currentName, MaxLength = 48, MinWidth = 260 };
        var label = new Label { Content = "_Novo nome do ajuste", Target = input };
        var accept = new Button { Content = "Renomear", IsDefault = true };
        var cancel = new Button { Content = "Cancelar", IsCancel = true };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(accept);
        actions.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(label);
        panel.Children.Add(input);
        panel.Children.Add(actions);

        var dialog = new Window
        {
            Title = "Renomear ajuste de estudo",
            WindowStartupLocation = ActiveDialogOwner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Content = panel
        };
        AssignOwner(dialog);
        accept.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
        return dialog.ShowDialog() == true ? input.Text : null;
    }

    private void ShowPracticeNames(NamedPracticePreset[] entries, string name)
    {
        PracticePresetNames.ItemsSource = entries.Select(entry => entry.Name).ToArray();
        PracticePresetNames.SelectedItem = name;
        PracticePresetNames.Text = name;
    }

    private string ApplyPracticePreset(PracticePreset? preset)
    {
        if (preset is null) return "Ainda não há ajuste salvo para este áudio.";
        if (preset.StartSeconds > BeatPreviewStart.Maximum || preset.EndSeconds > BeatPreviewEnd.Maximum)
            return "O ajuste salvo está fora da duração da análise atual.";

        BeatPreviewStart.Value = preset.StartSeconds;
        BeatPreviewEnd.Value = preset.EndSeconds;
        BeatPreviewLoop.IsChecked = preset.Repeat;
        BeatPreviewCountIn.IsChecked = preset.CountIn;
        BeatPreviewClickVolume.Value = preset.ClickVolumePercent;
        BeatPreviewSpeed.SelectedItem = BeatPreviewSpeed.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => item.Tag is string value && value == preset.SpeedPercent.ToString(System.Globalization.CultureInfo.InvariantCulture))
            ?? BeatPreviewSpeed.Items.OfType<ComboBoxItem>().FirstOrDefault();
        return "Ajuste de estudo carregado.";
    }
}
