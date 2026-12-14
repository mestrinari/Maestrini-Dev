using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private readonly MusicAiParametersViewModel _aiParams = new();
    private readonly MusicAiProfileStore _aiProfileStore = new(RhythmDataDirectory);
    private readonly ObservableCollection<AnalysisRunRecord> _currentSongRuns = [];
    private IReadOnlyList<MusicAiParameterProfile> _aiProfiles = [];
    private bool _suppressAiProfileSelection;

    internal MusicAiParametersViewModel AiParameters => _aiParams;

    private void InitializeAiLab()
    {
        DataContext = _aiParams;
        AiCatalogGrid.ItemsSource = _aiParams.Catalog;
        SongRunsListBox.ItemsSource = _currentSongRuns;
        ReloadAiProfiles(MusicAiParameterProfile.Default.Name);
        InitializeKnowledgeBase();
    }

    private void ReloadAiProfiles(string? selectedName = null)
    {
        _suppressAiProfileSelection = true;
        try
        {
            _aiProfiles = _aiProfileStore.LoadAll();
            AiProfileCombo.ItemsSource = _aiProfiles;
            var match = _aiProfiles.FirstOrDefault(p => string.Equals(p.Name, selectedName, StringComparison.OrdinalIgnoreCase))
                ?? _aiProfiles.FirstOrDefault();
            AiProfileCombo.SelectedItem = match;
            if (match is not null)
                _aiParams.LoadFrom(match);
        }
        finally
        {
            _suppressAiProfileSelection = false;
        }
    }

    private MusicAiParameterProfile ReadCurrentAiProfile(AudioSettingsArea areas)
    {
        var name = (AiProfileCombo.SelectedItem as MusicAiParameterProfile)?.Name ?? "Personalizado";
        return _aiParams.BuildValidatedProfile(name, areas);
    }

    private void AiProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressAiProfileSelection || AiProfileCombo.SelectedItem is not MusicAiParameterProfile profile)
            return;

        _aiParams.LoadFrom(profile);
        StatusText.Text = $"Perfil IA '{profile.Name}' aplicado aos parâmetros.";
    }

    private void ResetAiParameters_Click(object sender, RoutedEventArgs e)
    {
        _aiParams.ResetDefaults();
        ReloadAiProfiles(MusicAiParameterProfile.Default.Name);
        StatusText.Text = "Todos os parâmetros das IAs restaurados para os valores padrão.";
    }

    private void SaveAiProfile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var suggested = AiProfileNameBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(suggested))
                suggested = $"Experimento {DateTime.Now:dd-MM HHmm}";
            var profile = _aiParams.BuildValidatedProfile(suggested);
            _aiProfileStore.SaveCustom(profile);
            AiProfileNameBox.Clear();
            ReloadAiProfiles(profile.Name);
            StatusText.Text = $"Perfil '{profile.Name}' salvo localmente.";
        }
        catch (FormatException ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void AiCatalogFilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var query = (AiCatalogFilterBox.Text ?? "").Trim();
        AiCatalogGrid.ItemsSource = string.IsNullOrEmpty(query)
            ? _aiParams.Catalog
            : _aiParams.Catalog.Where(item =>
                item.Engine.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Parameter.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Description.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    internal void RefreshCurrentSongRuns(string? songId)
    {
        _currentSongId = songId;
        _currentSongRuns.Clear();
        if (!string.IsNullOrWhiteSpace(songId))
        {
            foreach (var run in _knowledgeStore.LoadRuns(songId).OrderByDescending(r => r.CreatedAtUtc))
                _currentSongRuns.Add(run);
        }

        RefreshFusionSelectors();
        UpdateKnowledgeButtons();
    }

    private void RefreshFusionSelectors()
    {
        void Bind(ComboBox box, Func<AnalysisRunRecord, bool> predicate)
        {
            var matching = _currentSongRuns.Where(predicate).ToArray();
            box.ItemsSource = matching;
            box.SelectedIndex = matching.Length > 0 ? 0 : -1;
        }

        Bind(FusionTunerRunBox, r => r.Analysis?.Tuner?.Engines.Count > 0);
        Bind(FusionHarmonyRunBox, r => r.Analysis?.Chords?.Engines.Count > 0);
        Bind(FusionTranscriptionRunBox, r => r.Analysis?.Transcription is not null);
        Bind(FusionRhythmRunBox, r => r.Rhythm is not null);
        Bind(FusionStructureRunBox, r => r.Structure is not null);
        Bind(FusionLoudnessRunBox, r => r.IntegratedLufs is not null || r.SamplePeakDbfs is not null);

        if (MergeAnalysisRunsButton is not null)
            MergeAnalysisRunsButton.IsEnabled = IsIdle && _currentSongRuns.Count > 0;
    }

    private void MergeAnalysisRuns_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            MergeSelectedRuns();
        }
        catch (Exception error)
        {
            StatusText.Text = $"Falha ao fundir análises: {error.Message}";
        }
    }

    internal CompositeAnalysisResult? MergeSelectedRuns()
    {
        if (!IsIdle || _currentSongId is null)
            return null;

        var song = _knowledgeStore.LoadSong(_currentSongId);
        if (song is null)
            return null;

        StopAudioPlayback();
        var selectedRhythm = FusionRhythmRunBox.SelectedItem as AnalysisRunRecord;
        var selectedBeatSource = selectedRhythm?.Rhythm?.Beats.Length > 0 ? _reportBeatSource : MaestriniDev.Services.MusicTutor.Rhythm.BeatSource.Direct;
        if (FusionAllRhythmRunsBox.IsChecked == true)
        {
            var rhythmRuns = _currentSongRuns.Where(run => run.Rhythm is not null && run.Kind != AnalysisRunKind.Merged).ToArray();
            if (rhythmRuns.Length > 0)
            {
                var profile = selectedRhythm?.Profile ?? rhythmRuns[0].Profile;
                var fusedRhythm = RhythmFusionEngine.Merge(rhythmRuns.Select(run => run.Rhythm!).ToArray(), song.DurationSeconds,
                    profile.Tempo.FixedPulsesPerBar);
                selectedRhythm = rhythmRuns[0] with
                {
                    Kind = AnalysisRunKind.Rhythm,
                    ProfileName = $"Fusão de {rhythmRuns.Length} ritmos",
                    Rhythm = fusedRhythm,
                    MetricsSummary = AnalysisRunRecord.DescribeMetrics(null, null, fusedRhythm, null, null)
                };
            }
        }

        var merged = AnalysisFusionEngine.Merge(
            song.SongId,
            song.PrimaryFileName,
            song.PrimaryAudioSha256,
            song.DurationSeconds,
            _lastAnalysis?.SampleRate ?? 44100,
            FusionTunerRunBox.SelectedItem as AnalysisRunRecord,
            FusionHarmonyRunBox.SelectedItem as AnalysisRunRecord,
            FusionTranscriptionRunBox.SelectedItem as AnalysisRunRecord,
            selectedRhythm,
            FusionStructureRunBox.SelectedItem as AnalysisRunRecord,
            FusionLoudnessRunBox.SelectedItem as AnalysisRunRecord,
            SelectedExpectedString());

        var updatedSong = _knowledgeStore.SaveMergedComposite(merged.MergedRun);

        if (merged.Rhythm is { } rhythm)
        {
            ResetBeatPreviewRange();
            PublishRhythm(rhythm, selectedBeatSource, cached: true, warning: null);
        }
        if (merged.Structure is { } structure)
        {
            _reportStructure = structure;
            var sections = structure.GetSections();
            StructureSections.ItemsSource = sections.Select((section, index) =>
            {
                var group = section.Group is null ? "" : $" · grupo {section.Group}";
                return new SectionChoice(section, $"Seção {index + 1}{group} · {section.StartSeconds:F2}s–{section.EndSeconds:F2}s");
            }).ToArray();
            if (sections.Count > 0) StructureSections.SelectedIndex = 0;
        }
        if (merged.IntegratedLufs is not null || merged.SamplePeakDbfs is not null)
        {
            _reportLoudness = new MaestriniDev.Services.MusicTutor.Rhythm.AudioLoudness(
                1, Math.Max(0.4, merged.Music.DurationSeconds), merged.IntegratedLufs, merged.SamplePeakDbfs);
            LoudnessText.Text = $"{merged.IntegratedLufs?.ToString("F1") ?? "—"} LUFS · {merged.SamplePeakDbfs?.ToString("F1") ?? "—"} dBFS (fusão)";
        }

        SetAnalysis(merged.Music, merged.Session);
        RefreshCurrentSongRuns(updatedSong.SongId);
        UpdateCurrentSongRagBanner(updatedSong);
        StatusText.Text = $"Fusão aplicada ({merged.MergedRun.MetricsSummary}) e indexada na base ({updatedSong.ChunkCount} chunks).";
        return merged;
    }

    private void UpdateAiLabButtons()
    {
        var idle = IsIdle;
        if (AiProfileCombo is not null) AiProfileCombo.IsEnabled = idle;
        if (SaveAiProfileButton is not null) SaveAiProfileButton.IsEnabled = idle;
        if (ResetAiParametersButton is not null) ResetAiParametersButton.IsEnabled = idle;
        if (MergeAnalysisRunsButton is not null)
            MergeAnalysisRunsButton.IsEnabled = idle && _currentSongRuns.Count > 0;
    }
}
