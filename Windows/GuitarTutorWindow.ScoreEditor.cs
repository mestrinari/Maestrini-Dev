using System.Globalization;
using System.IO;
using System.Windows;
using System.Xml;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private string ScoreInstrument(TranscriptionResult transcription) =>
        transcription.Engine == TranscriptionResult.PianoEngine ? "Piano"
        : StemsListBox.SelectedItem is StemFileInfo stem
            && string.Equals(stem.WindowsPath, _audioPath, StringComparison.OrdinalIgnoreCase)
            ? stem.Name : "Violão / Guitarra";

    private void GenerateMusicXml_Click(object sender, RoutedEventArgs e)
    {
        if (ReadEditedTranscription()?.Transcription is not { Notes.Count: > 0 } transcription) return;
        try
        {
            MusicXmlEditor.SelectAll();
            MusicXmlEditor.SelectedText = MusicXmlExporter.ExportWithRhythm(transcription, ScoreInstrument(transcription),
                _lastSession?.Harmony, GetExportRhythm(transcription));
            MusicXmlEditor.CaretIndex = 0;
            StatusText.Text = "MusicXML gerado a partir da tabela.";
        }
        catch (Exception error)
        {
            StatusText.Text = $"Falha ao gerar MusicXML: {error.Message}";
        }
    }

    private bool ValidateMusicXml()
    {
        try
        {
            MusicXmlDraft.Validate(MusicXmlEditor.Text);
            return true;
        }
        catch (Exception error) when (error is XmlException or FormatException)
        {
            StatusText.Text = $"MusicXML inválido: {error.Message}";
            return false;
        }
    }

    private void ValidateMusicXml_Click(object sender, RoutedEventArgs e)
    {
        if (ValidateMusicXml()) StatusText.Text = "Estrutura MusicXML válida para exportação.";
    }

    private void ExportMusicXmlDraft_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || !ValidateMusicXml()) return;
        var dialog = new SaveFileDialog
        {
            Filter = "MusicXML (*.musicxml)|*.musicxml|MusicXML (*.xml)|*.xml",
            FileName = $"{ScoreBaseName()}-editado.musicxml",
            DefaultExt = ".musicxml",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            File.WriteAllText(dialog.FileName, MusicXmlEditor.Text);
            StatusText.Text = $"MusicXML exportado em {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Falha ao exportar MusicXML: {error.Message}";
        }
    }

    private void ExportPdf_Click(object sender, RoutedEventArgs e)
    {
        if (BuildEditedPdf() is not { } pdf) return;
        var dialog = new SaveFileDialog
        {
            Filter = "Partitura PDF (*.pdf)|*.pdf",
            FileName = $"{ScoreBaseName()}.pdf",
            DefaultExt = ".pdf",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            File.WriteAllBytes(dialog.FileName, pdf);
            StatusText.Text = $"Partitura PDF exportada em {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Falha ao exportar PDF: {error.Message}";
        }
    }

    internal byte[]? BuildEditedPdf()
    {
        try
        {
            return CreatePdfRender(commit: true, error => StatusText.Text = error)?.Invoke();
        }
        catch (Exception error)
        {
            StatusText.Text = $"Falha ao preparar PDF: {error.Message}";
            return null;
        }
    }

    internal Func<byte[]>? CreatePdfRender(bool commit, Action<string> showError)
    {
        if (ReadEditedTranscription(commit, showError)?.Transcription is not { Notes.Count: > 0 } transcription)
            return null;

        var start = ScoreExcerpt.ParseStart(PdfStartBox.Text);
        var measures = ReadBoundedCount(PdfMeasuresPerSystemBox.Text, "compassos por sistema", 8);
        var systems = ReadBoundedCount(PdfSystemsPerPageBox.Text, "sistemas por página", 6);
        var settings = new SheetMusicPdfExporter.Settings(PdfTitleBox.Text, PdfAuthorBox.Text, PdfInstrumentBox.Text,
            PdfShowChordsBox.IsChecked == true, measures, systems);
        var instrument = ScoreInstrument(transcription);
        var excerpt = ScoreExcerpt.From(transcription, _lastSession?.Harmony, GetExportRhythm(transcription), start);
        return () => SheetMusicPdfExporter.ExportConfigured(excerpt.Notes, instrument, excerpt.Harmony, excerpt.Rhythm, settings);
    }

    private static int ReadBoundedCount(string text, string name, int maximum)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            || value < 1 || value > maximum)
            throw new FormatException($"Informe {name} entre 1 e {maximum}.");
        return value;
    }

    private string ScoreBaseName() =>
        _audioPath is null ? "transcricao" : Path.GetFileNameWithoutExtension(_audioPath);

}
