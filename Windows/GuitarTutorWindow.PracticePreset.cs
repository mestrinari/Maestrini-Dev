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
        return RunInspectionAsync(async token =>
        {
            await store.SaveAsync(path, preset, token).ConfigureAwait(false);
            return preset;
        }, () => ReferenceEquals(revision, _rhythmAudioRevision),
            "Salvando ajuste de estudo…", "Gravação do ajuste", text => PracticePresetStatus.Text = text,
            _ => "Ajuste salvo para este áudio.", preserveCompletedResult: true);
    }

    internal Task LoadPracticePresetAsync(PracticePresetStore store)
    {
        if (!CanEditPracticePreset || _audioPath is not { } path) return Task.CompletedTask;
        var revision = _rhythmAudioRevision;
        return RunInspectionAsync(async token => new PracticeLookup(await store.LoadAsync(path, token).ConfigureAwait(false)),
            () => ReferenceEquals(revision, _rhythmAudioRevision),
            "Carregando ajuste de estudo…", "Leitura do ajuste", text => PracticePresetStatus.Text = text,
            result => ApplyPracticePreset(result.Preset));
    }

    private sealed record PracticeLookup(PracticePreset? Preset);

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
