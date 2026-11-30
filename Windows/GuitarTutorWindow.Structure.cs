using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    internal sealed record SectionChoice(StructuralSection Section, string Label);

    private async void Structure_Click(object sender, RoutedEventArgs e) =>
        await AnalyzeStructureAsync(AnalyzeLocalStructureAsync);

    private static async Task<(StructureEstimate Estimate, bool Cached)> AnalyzeLocalStructureAsync(
        string path, CancellationToken token)
    {
        var store = CreateRhythmStore();
        var audio = await new CanonicalAudioNormalizer(store).NormalizeAsync(path, token).ConfigureAwait(false);
        return await new StructureService(store).AnalyzeAsync(audio, token).ConfigureAwait(false);
    }

    internal Task AnalyzeStructureAsync(Func<string, CancellationToken, Task<(StructureEstimate Estimate, bool Cached)>> analyze)
    {
        if (!IsIdle || _audioPath is null) return Task.CompletedTask;
        if (_audioPreview == AudioPreview.Structure) StopAudioPlayback();
        ClearStructureSections();

        return RunAudioInspectionAsync(analyze, "Detectando seções com MSAF…", "Análise de estrutura",
            text => StructureSummary.Text = text, (estimate, cached) =>
            {
                var sections = estimate.GetSections();
                StructureSections.ItemsSource = sections.Select((section, index) =>
                {
                    var group = section.Group is null ? "" : $" · grupo {section.Group}";
                    var label = $"Seção {index + 1}{group} · {section.StartSeconds:F2}s–{section.EndSeconds:F2}s";
                    return new SectionChoice(section, label);
                }).ToArray();
                StructureSections.SelectedIndex = 0;

                var title = sections.Count == 1 ? "Sem divisões internas estimadas · MSAF (Foote)"
                    : $"{sections.Count} seções estimadas · MSAF (Foote)";
                return cached ? title + " · cache" : title;
            });
    }

    private void ClearStructureSections()
    {
        StructureSections.ItemsSource = null;
        StructureSummary.Text = string.Empty;
    }

    private void StructureSelection_Changed(object sender, SelectionChangedEventArgs e) => UpdateSectionPlaybackButtons();

    private void UpdateSectionPlaybackButtons()
    {
        if (StructureSections is null || StopSectionButton is null) return;
        PlaySectionButton.IsEnabled = IsIdle && _audioPath is not null && StructureSections.SelectedItem is SectionChoice;
        StopSectionButton.IsEnabled = !_closeRequested && _audioPreview == AudioPreview.Structure;
    }

    private void PlaySection_Click(object sender, RoutedEventArgs e) => PlaySelectedSection();

    private void StructureSections_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(StructureSections, source) is ListBoxItem)
            PlaySelectedSection();
    }

    private void PlaySelectedSection()
    {
        if (!IsIdle || _audioPath is not { } path || StructureSections.SelectedItem is not SectionChoice selection)
            return;
        StartAudioPlayback(path, $"seção {StructureSections.SelectedIndex + 1}", selection.Section);
    }

    private void StopSection_Click(object sender, RoutedEventArgs e)
    {
        if (_audioPreview != AudioPreview.Structure) return;
        StopAudioPlayback();
        if (_operation is null) StatusText.Text = "Reprodução da seção interrompida.";
        UpdateButtons();
    }
}
