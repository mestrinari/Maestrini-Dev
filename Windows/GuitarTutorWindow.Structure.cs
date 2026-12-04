using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    internal sealed record SectionChoice(StructuralSection Section, string Label);

    private async void Structure_Click(object sender, RoutedEventArgs e)
    {
        MusicAiParameterProfile profile;
        try { profile = ReadCurrentAiProfile(AudioSettingsArea.Structure); }
        catch (FormatException error) { StatusText.Text = error.Message; return; }
        await AnalyzeStructureAsync((p, tok) => AnalyzeLocalStructureAsync(p, profile.Structure, tok), profile);
    }

    private static Task<(StructureEstimate Estimate, bool Cached)> AnalyzeLocalStructureAsync(
        string path, CancellationToken token) =>
        AnalyzeLocalStructureAsync(path, null, token);

    private static async Task<(StructureEstimate Estimate, bool Cached)> AnalyzeLocalStructureAsync(
        string path, StructureParameters? parameters, CancellationToken token)
    {
        var store = CreateRhythmStore();
        var audio = await new CanonicalAudioNormalizer(store).NormalizeAsync(path, token).ConfigureAwait(false);
        return await new StructureService(store).AnalyzeAsync(audio, parameters, token).ConfigureAwait(false);
    }

    internal Task AnalyzeStructureAsync(Func<string, CancellationToken, Task<(StructureEstimate Estimate, bool Cached)>> analyze,
        MusicAiParameterProfile? profile = null)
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
                _reportStructure = estimate;

                var title = sections.Count == 1 ? "Sem divisões internas estimadas · MSAF (Foote)"
                    : $"{sections.Count} seções estimadas · MSAF (Foote)";
                return cached ? title + " · cache" : title;
            }, (path, estimate, token) => RecordAudioRunInKnowledgeAsync(path, AnalysisRunKind.Structure,
                profile ?? MusicAiParameterProfile.Default, null, null, null, estimate, null, null, token));
    }

    private void ClearStructureSections()
    {
        StructureSections.ItemsSource = null;
        StructureSummary.Text = string.Empty;
        SectionExportStatus.Text = string.Empty;
    }

    private void StructureSelection_Changed(object sender, SelectionChangedEventArgs e) => UpdateStructureButtons();

    private void UpdateStructureButtons()
    {
        if (StructureSections is null || StopSectionButton is null || PracticeSectionButton is null
            || ExportSectionLabelsButton is null || PreviousGroupSectionButton is null || NextGroupSectionButton is null
            || PrepareSectionLoopButton is null)
            return;
        PlaySectionButton.IsEnabled = IsIdle && _audioPath is not null && StructureSections.SelectedItem is SectionChoice;
        PracticeSectionButton.IsEnabled = PlaySectionButton.IsEnabled;
        PrepareSectionLoopButton.IsEnabled = PlaySectionButton.IsEnabled;
        PreviousGroupSectionButton.IsEnabled = PlaySectionButton.IsEnabled && FindGroupSection(-1) >= 0;
        NextGroupSectionButton.IsEnabled = PlaySectionButton.IsEnabled && FindGroupSection(1) >= 0;
        ExportSectionLabelsButton.IsEnabled = IsIdle && _audioPath is not null
            && StructureSections.ItemsSource is SectionChoice[] { Length: > 0 };
        StopSectionButton.IsEnabled = !_closeRequested && _audioPreview == AudioPreview.Structure;
    }

    private int FindGroupSection(int direction)
    {
        if (StructureSections.SelectedItem is not SectionChoice { Section.Group: { } group }
            || StructureSections.ItemsSource is not SectionChoice[] sections)
            return -1;

        for (var index = StructureSections.SelectedIndex + direction;
            index >= 0 && index < sections.Length; index += direction)
        {
            if (sections[index].Section.Group == group) return index;
        }

        return -1;
    }

    private void PreviousGroupSection_Click(object sender, RoutedEventArgs e) => SelectGroupSection(-1);
    private void NextGroupSection_Click(object sender, RoutedEventArgs e) => SelectGroupSection(1);

    private void SelectGroupSection(int direction)
    {
        if (!IsIdle || _audioPath is null) return;

        var index = FindGroupSection(direction);
        if (index < 0) return;

        StructureSections.SelectedIndex = index;
        StructureSections.ScrollIntoView(StructureSections.SelectedItem);
    }

    private async void ExportSectionLabels_Click(object sender, RoutedEventArgs e)
    {
        if (!ExportSectionLabelsButton.IsEnabled || _audioPath is not { } audio) return;

        var dialog = new SaveFileDialog
        {
            Filter = "Marcadores do Audacity (*.txt)|*.txt",
            DefaultExt = ".txt",
            FileName = Path.GetFileNameWithoutExtension(audio) + "-secoes.txt",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) == true)
            await ExportSectionLabelsAsync(dialog.FileName);
    }

    internal Task ExportSectionLabelsAsync(string destination)
    {
        if (!IsIdle || _audioPath is not { } audio
            || StructureSections.ItemsSource is not SectionChoice[] { Length: > 0 } choices)
            return Task.CompletedTask;

        var sections = choices.Select(choice => choice.Section).ToArray();
        var revision = _rhythmAudioRevision;
        return RunInspectionAsync(async token =>
        {
            await AudacitySectionLabels.ExportAsync(destination, audio, sections, token).ConfigureAwait(false);
            return destination;
        }, () => ReferenceEquals(revision, _rhythmAudioRevision),
            "Exportando marcadores…", "Exportação de marcadores",
            text => SectionExportStatus.Text = text, path => $"Marcadores salvos em: {path}", preserveCompletedResult: true);
    }

    private void PlaySection_Click(object sender, RoutedEventArgs e) => PlaySelectedSection();

    private async void PracticeSection_Click(object sender, RoutedEventArgs e) =>
        await PracticeSelectedSectionAsync(AnalyzeSelectedAudioRhythmAsync, PlayBeatGuideAsync);

    private async void PrepareSectionLoop_Click(object sender, RoutedEventArgs e) =>
        await PracticeSelectedSectionAsync(AnalyzeSelectedAudioRhythmAsync);

    internal async Task PracticeSelectedSectionAsync(Func<Task> analyze, Func<Task>? play = null)
    {
        if (!IsIdle || _audioPath is null || StructureSections.SelectedItem is not SectionChoice choice)
            return;

        var revision = _rhythmAudioRevision;
        if (!HasExportableBeats)
        {
            MainTabs.SelectedItem = RhythmTab;
            await analyze().ConfigureAwait(false);
        }

        await Dispatcher.InvokeAsync(async () =>
        {
            if (!ReferenceEquals(revision, _rhythmAudioRevision) || !ReferenceEquals(choice, StructureSections.SelectedItem))
                return;

            if (ScoreRhythm is { Beats.Length: 0 })
            {
                StatusText.Text = "Nenhuma batida detectada neste áudio para praticar com cliques.";
                return;
            }

            if (!PrepareSelectedSectionPractice()) return;
            if (play is null)
                StatusText.Text = "Loop da seção pronto. Clique em Ouvir com cliques para começar.";
            else
                await play();
        }).Task.Unwrap();
    }

    private bool PrepareSelectedSectionPractice()
    {
        if (!IsIdle || !HasExportableBeats || ScoreRhythm is not { } rhythm
            || StructureSections.SelectedItem is not SectionChoice choice)
            return false;

        var start = choice.Section.StartSeconds;
        var end = Math.Min(choice.Section.EndSeconds, rhythm.DurationSeconds);
        if (end - start < LoopSampleProvider.MinimumDurationSeconds)
        {
            StatusText.Text = "A seção não tem um trecho longo o suficiente no mapa de ritmo atual.";
            return false;
        }

        if (_audioPreview is AudioPreview.BeatGuide or AudioPreview.Structure) StopAudioPlayback();
        BeatPreviewStart.Value = start;
        BeatPreviewEnd.Value = end;
        BeatPreviewLoop.IsChecked = true;
        MainTabs.SelectedItem = RhythmTab;
        UpdateButtons();
        return true;
    }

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
