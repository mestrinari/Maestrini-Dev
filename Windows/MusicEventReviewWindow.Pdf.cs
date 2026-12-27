using System.IO;
using Microsoft.Win32;
using MaestriniDev.Services.MusicTutor;
namespace MaestriniDev.Windows;
internal sealed partial class MusicEventReviewWindow
{
    private bool _pdfBusy;
    private Func<TrackEventReview, KaraokeLyricsDocument?>? _lyricsPreview;
    internal void ConfigureLyricsPreview(Func<TrackEventReview, KaraokeLyricsDocument?> preview) => _lyricsPreview = preview;
    private async void ChooseReviewPdf()
    {
        if (_pdfBusy) return;
        var dialog = new SaveFileDialog { Filter = "Relatório PDF (*.pdf)|*.pdf", DefaultExt = ".pdf", FileName = "revisao-musical.pdf" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (!Commit()) throw new FormatException("Corrija os campos destacados antes de exportar.");
            var snapshot = Snapshot(); snapshot.Events = _grid.Items.OfType<MusicReviewEvent>().Select(e => e.Clone()).ToList();
            var title = Title; var wave = _graph.Waveform; var lyrics = _tableState.Words ? _lyricsPreview?.Invoke(Snapshot()) ?? _lyrics : null;
            _pdfBusy = true; _status.Text = "Gerando PDF...";
            await Task.Run(() => File.WriteAllBytes(dialog.FileName, SheetMusicPdfExporter.CreateReviewReport(title, snapshot, wave, lyrics)));
            _status.Text = "PDF exportado.";
        }
        catch (Exception error) { _status.Text = "Não foi possível exportar: " + error.Message; }
        finally { _pdfBusy = false; }
    }
    internal void ExportReviewPdf(string path)
    {
        if (!Commit()) throw new FormatException("Corrija os campos destacados antes de exportar.");
        var snapshot = Snapshot(); snapshot.Events = _grid.Items.OfType<MusicReviewEvent>().Select(e => e.Clone()).ToList();
        File.WriteAllBytes(path, SheetMusicPdfExporter.CreateReviewReport(Title, snapshot, _graph.Waveform, _tableState.Words ? _lyricsPreview?.Invoke(Snapshot()) ?? _lyrics : null));
    }
}
