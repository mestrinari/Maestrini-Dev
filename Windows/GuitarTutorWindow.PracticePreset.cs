using System.IO;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor.Rhythm;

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

    private bool CanEditPracticePreset => IsIdle && HasExportableBeats && _audioPreview != AudioPreview.BeatGuide;

    internal Task SavePracticePresetAsync(PracticePresetStore store)
    {
        if (!CanEditPracticePreset || _audioPath is not { } path) return Task.CompletedTask;
        var revision = _rhythmAudioRevision;
        var preset = new PracticePreset(PracticePreset.CurrentVersion, BeatPreviewStart.Value, BeatPreviewEnd.Value,
            BeatPreviewLoop.IsChecked == true, SelectedBeatPreviewSpeed(), BeatPreviewClickVolume.Value);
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
        BeatPreviewClickVolume.Value = preset.ClickVolumePercent;
        BeatPreviewSpeed.SelectedItem = BeatPreviewSpeed.Items.OfType<ComboBoxItem>()
            .First(item => item.Tag is string value && value == preset.SpeedPercent.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return "Ajuste de estudo carregado.";
    }
}
