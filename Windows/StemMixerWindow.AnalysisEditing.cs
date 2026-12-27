using System.Windows;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private KaraokeDetectionSettings _detectionSettings = new();

    private bool CanChangeAnalysis => !_closing && !_closed && !_packageLoading && !_packageSaving
        && _chordCancellation is null && _pitchTask is not { IsCompleted: false } && _maestroWindow?.IsBusy != true;

    private void KaraokeDetectionSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!CanChangeAnalysis) { KaraokeStatusText.Text = "Aguarde a análise ou o carregamento terminar."; return; }
        var dialog = new KaraokeDetectionSettingsWindow(_detectionSettings) { Owner = DialogOwner };
        if (dialog.ShowDialog() != true) return;
        _detectionSettings = dialog.Result; MarkPackageChanged();
        KaraokeStatusText.Text = "Configurações atualizadas. Execute a análise desejada para usar os novos parâmetros.";
    }

    private void KaraokeEditAnalysis_Click(object sender, RoutedEventArgs e)
    {
        if (!CanChangeAnalysis) { KaraokeStatusText.Text = "Aguarde a análise ou o carregamento terminar."; return; }
        var position = _vocalsTrackIndex >= 0 ? _mixer.GetTiming(_vocalsTrackIndex).ToSource(PositionSlider.Value) ?? 0 : PositionSlider.Value;
        var dialog = new KaraokeAnalysisEditorWindow(_chordTimeline.Segments, _vocalPitchRef, position, _chordTimeBase) { Owner = DialogOwner };
        if (dialog.ShowDialog() != true) return;
        ApplyManualAnalysisEdits(dialog.ChordsChanged ? dialog.Chords : null, dialog.PitchChanged ? dialog.Pitch : null);
    }

    private void ApplyManualAnalysisEdits(SummarizedChordSegment[]? chords, VocalPitchReference? pitch)
    {
        if (chords is not null)
        {
            chords = KaraokeAnalysisEditing.ValidateChords(chords);
            var context = BuildMaestroContext();
            var previous = context.Harmony ?? context.Analysis?.Harmony;
            var key = MusicSessionSummarizer.EstimateMajorKey(chords);
            var harmony = new HarmonicSummary(key.Key, key.Confidence, previous?.PrimaryEngine ?? "manual", key.Annotated);
            _maestroContext = context with { Harmony = harmony, HarmonyManuallyEdited = true, HarmonyStale = false,
                Analysis = context.Analysis is { } analysis ? analysis with { Harmony = harmony } : null };
            UpdateKaraokeHarmonyCard();
        }
        if (pitch is not null)
        {
            _vocalPitchRef = pitch; _vocalScoring.Reset(); _sungTrail.Clear();
            UpdateKaraokeDisplayForPosition(PositionSlider.Value);
        }
        if (chords is not null || pitch is not null)
        {
            MarkPackageChanged();
            KaraokeStatusText.Text = "Correções aplicadas à sessão. Salve o .panda para atualizar o pacote; a recuperação das abas também preserva as correções.";
        }
    }
}
