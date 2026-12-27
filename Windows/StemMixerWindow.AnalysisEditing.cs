using System.Windows;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private KaraokeDetectionSettings _detectionSettings = new();

    private bool CanChangeAnalysis => _fullAnalysisCancellation is null && !_closing && !_closed && !_packageLoading && !_packageSaving
        && _chordCancellation is null && _pitchTask is not { IsCompleted: false } && _maestroWindow?.IsBusy != true;

    private void KaraokeDetectionSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!CanChangeAnalysis) { KaraokeStatusText.Text = "Aguarde a análise ou o carregamento terminar."; return; }
        var dialog = new KaraokeDetectionSettingsWindow(_detectionSettings) { Owner = DialogOwner };
        if (dialog.ShowDialog() != true) return;
        _detectionSettings = dialog.Result; SyncVocalMelodyFitBox(); MarkPackageChanged();
        KaraokeStatusText.Text = "Configurações atualizadas. Execute a análise desejada para usar os novos parâmetros.";
    }

    private void KaraokeEditAnalysis_Click(object sender, RoutedEventArgs e)
    {
        if (!CanChangeAnalysis) { KaraokeStatusText.Text = "Aguarde a análise ou o carregamento terminar."; return; }
        OpenEventReview(MasterReviewId);
    }

    private void ApplyManualAnalysisEdits(SummarizedChordSegment[]? chords, VocalPitchReference? pitch)
    {
        var undo = !_committingEventReview && !_restoringMusicHistory ? CaptureMusicEdit() : null;
        if (chords is not null)
        {
            if (!_committingEventReview) ArchiveHarmonyOriginal();
            chords = KaraokeAnalysisEditing.ValidateChords(chords);
            var context = BuildMaestroContext();
            var previous = context.Harmony ?? context.Analysis?.Harmony;
            var key = MusicSessionSummarizer.EstimateMajorKey(chords);
            var harmony = new HarmonicSummary(key.Key, key.Confidence, previous?.PrimaryEngine ?? "manual", key.Annotated);
            _maestroContext = context with { Harmony = harmony, HarmonyManuallyEdited = true, HarmonyStale = false,
                Analysis = context.Analysis is { } analysis ? analysis with { Harmony = harmony } : null };
            if (!_committingEventReview) _eventReview.Tracks[MasterReviewId] = new() { TrackId = MasterReviewId, TimeBase = context.HarmonyTimeBase, Edited = true,
                Events = chords.Select(c => new MusicReviewEvent { Kind = "chord", Label = c.Chord, Start = c.StartSeconds, End = c.EndSeconds }).ToList() };
            UpdateKaraokeHarmonyCard();
        }
        if (pitch is not null)
        {
            ArchiveVoiceOriginal(_vocalPitchRef);
            _vocalPitchRef = pitch; _vocalScoring.Reset(); _sungTrail.Clear();
            ArchiveVoiceOriginal(pitch); SeedVoiceReview(pitch, force: true);
            UpdateKaraokeDisplayForPosition(PositionSlider.Value);
        }
        if (chords is not null || pitch is not null)
        {
            MarkPackageChanged();
            if (undo is not null) RecordMusicEdit(undo);
            RefreshEventOverlays();
            KaraokeStatusText.Text = "Correções aplicadas à sessão. Salve o .panda para atualizar o pacote; a recuperação das abas também preserva as correções.";
        }
    }
}
