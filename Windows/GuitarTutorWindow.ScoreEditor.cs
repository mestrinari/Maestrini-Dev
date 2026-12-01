using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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

    internal Func<MusicAnalysisResult, MusicAnalysisResult>? CaptureInputQuantizer()
    {
        if (ReadInputGrid() is not int denominator) return null;

        var timing = ScoreTimingOverride.Parse(ScoreBpmBox.Text, ScoreMeterBox.Text);
        var detected = ScoreRhythm;
        return analysis => analysis.Transcription is { } transcription
            ? TranscriptionQuantizer.Apply(analysis, timing.Apply(detected, transcription), denominator)
            : analysis;
    }

    private string? SelectedQuantizationTag() => (InputQuantizationBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();

    private int? ReadInputGrid() =>
        int.TryParse(SelectedQuantizationTag(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;

    private int? ReadTotalSystems() => string.IsNullOrWhiteSpace(ScoreTotalSystemsBox.Text)
        ? null : ReadBoundedCount(ScoreTotalSystemsBox.Text, "total de sistemas", 999);

    private (TranscriptionResult Notes, RhythmAnalysis? Rhythm) PrepareExportScore(MusicAnalysisResult analysis)
    {
        var rhythm = GetExportRhythm(analysis.Transcription!);
        var quantized = TranscriptionQuantizer.ApplyForScore(analysis, rhythm, ReadInputGrid(), SelectedQuantizationTag() == "auto");
        var transcription = quantized.Transcription!;
        return (AutoPianoStavesBox.IsChecked == true ? MusicXmlExporter.ArrangePianoStaves(transcription) : transcription, rhythm);
    }

    internal string BuildConfiguredMusicXml(MusicAnalysisResult analysis)
    {
        var (transcription, rhythm) = PrepareExportScore(analysis);
        return MusicXmlExporter.ExportConfigured(transcription, ScoreInstrument(transcription), _lastSession?.Harmony,
            rhythm, ReadTotalSystems(), ScoreSystemLayout.MaximumAutomaticMeasures);
    }

    private void ExportMusicXml_Click(object sender, RoutedEventArgs e)
    {
        if (ReadEditedTranscription() is not { Transcription.Notes.Count: > 0 } analysis) return;
        try
        {
            var xml = BuildConfiguredMusicXml(analysis);
            var dialog = new SaveFileDialog
            {
                Filter = "MusicXML (*.xml)|*.xml|MusicXML (*.musicxml)|*.musicxml",
                FileName = $"{ScoreBaseName()}.xml",
                DefaultExt = ".xml",
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(this) != true) return;

            File.WriteAllText(dialog.FileName, xml);
            StatusText.Text = $"MusicXML exportado em {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or ArgumentException or OverflowException)
        {
            StatusText.Text = $"Falha ao exportar MusicXML: {error.Message}";
        }
    }

    private void GenerateMusicXml_Click(object sender, RoutedEventArgs e)
    {
        if (ReadEditedTranscription() is not { Transcription.Notes.Count: > 0 } analysis) return;
        try
        {
            MusicXmlEditor.SelectAll();
            MusicXmlEditor.SelectedText = BuildConfiguredMusicXml(analysis);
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
        if (ReadEditedTranscription(commit, showError) is not { Transcription.Notes.Count: > 0 } analysis)
            return null;

        var start = ScoreExcerpt.ParseStart(PdfStartBox.Text);
        var total = ReadTotalSystems();
        var measures = total is null
            ? ReadBoundedCount(PdfMeasuresPerSystemBox.Text, "compassos por sistema", 8)
            : ScoreSystemLayout.MaximumAutomaticMeasures;
        var systems = ReadBoundedCount(PdfSystemsPerPageBox.Text, "sistemas por página", 6);
        var settings = new SheetMusicPdfExporter.Settings(PdfTitleBox.Text, PdfAuthorBox.Text, PdfInstrumentBox.Text,
            PdfShowChordsBox.IsChecked == true, measures, systems, total);
        var (transcription, rhythm) = PrepareExportScore(analysis);
        var instrument = ScoreInstrument(transcription);
        var excerpt = ScoreExcerpt.From(transcription, _lastSession?.Harmony, rhythm, start);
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
