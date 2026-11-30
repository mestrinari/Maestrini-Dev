using System.IO;
using System.Windows;
using MaestriniDev.Services.MusicTutor.Rhythm;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private BeatSource _reportBeatSource;
    private StructureEstimate? _reportStructure;
    private AudioLoudness? _reportLoudness;

    private bool CanExportAnalysisReport => IsIdle && _audioPath is not null
        && (ScoreRhythm is not null || _reportStructure is not null || _reportLoudness is not null);

    private async void ExportAnalysisReport_Click(object sender, RoutedEventArgs e)
    {
        if (!CanExportAnalysisReport || _audioPath is not { } audio) return;

        var dialog = new SaveFileDialog
        {
            Filter = "Relatório JSON (*.json)|*.json",
            DefaultExt = ".json",
            FileName = Path.GetFileNameWithoutExtension(audio) + "-analise.json",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) == true)
            await ExportAnalysisReportAsync(dialog.FileName);
    }

    internal Task ExportAnalysisReportAsync(string destination)
    {
        if (!CanExportAnalysisReport || _audioPath is not { } audio) return Task.CompletedTask;

        var revision = _rhythmAudioRevision;
        return RunInspectionAsync(async token =>
        {
            await MusicAnalysisReport.ExportAsync(destination, audio, _reportBeatSource, ScoreRhythm,
                _reportStructure, _reportLoudness, token).ConfigureAwait(false);
            return destination;
        }, () => ReferenceEquals(revision, _rhythmAudioRevision),
            "Exportando relatório JSON…", "Exportação do relatório",
            text => AnalysisReportStatus.Text = text, path => $"Relatório salvo em: {path}", preserveCompletedResult: true);
    }
}
