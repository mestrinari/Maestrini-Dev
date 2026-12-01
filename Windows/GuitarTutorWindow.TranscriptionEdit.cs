using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private void ShowTranscriptionRows(TranscriptionResult? transcription) =>
        TranscriptionGrid.ItemsSource = new ObservableCollection<TranscriptionNoteEdit>(
            transcription?.Notes.Select(note => new TranscriptionNoteEdit(note)) ?? []);

    private void UpdateTranscriptionButtons()
    {
        var editable = IsIdle && _lastAnalysis?.Transcription is not null;
        var hasRows = TranscriptionGrid.Items.Count > 0;
        TranscriptionGrid.IsReadOnly = !editable;
        AddTranscriptionNoteButton.IsEnabled = editable;
        RemoveTranscriptionNoteButton.IsEnabled = editable && hasRows;
        ApplyTranscriptionEditsButton.IsEnabled = editable;
        ExportTranscriptionJsonButton.IsEnabled = editable;
        ExportMusicXmlButton.IsEnabled = editable && hasRows;
        ExportPdfButton.IsEnabled = editable && hasRows;
    }

    private void AddTranscriptionNote_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || _lastAnalysis is not { Transcription: { } transcription } analysis ||
            TranscriptionGrid.ItemsSource is not ObservableCollection<TranscriptionNoteEdit> rows)
            return;

        int? velocity = transcription.Engine == TranscriptionResult.PianoEngine ? 80 : null;
        var row = new TranscriptionNoteEdit(new TranscribedNote(0, Math.Min(0.25, analysis.DurationSeconds),
            60, "C4", 0.63, velocity));
        rows.Add(row);
        TranscriptionGrid.SelectedItem = row;
        TranscriptionGrid.ScrollIntoView(row);
        UpdateTranscriptionButtons();
    }

    private void RemoveTranscriptionNote_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || TranscriptionGrid.ItemsSource is not ObservableCollection<TranscriptionNoteEdit> rows) return;

        var selected = TranscriptionGrid.SelectedItems.OfType<TranscriptionNoteEdit>().ToArray();
        foreach (var row in selected) rows.Remove(row);
        UpdateTranscriptionButtons();
    }

    private void ApplyTranscriptionEdits_Click(object sender, RoutedEventArgs e)
    {
        if (ReadEditedTranscription() is not { } edited) return;

        var session = MusicSessionSummarizer.BuildPayload(edited, expectedString: SelectedExpectedString());
        SetAnalysis(edited, session);
        StatusText.Text = "Edições aplicadas à transcrição.";
    }

    internal MusicAnalysisResult? ReadEditedTranscription()
    {
        if (!IsIdle || _lastAnalysis is not { Transcription: { } transcription } analysis ||
            TranscriptionGrid.ItemsSource is not ObservableCollection<TranscriptionNoteEdit> rows)
            return null;

        if (!TranscriptionGrid.CommitEdit(DataGridEditingUnit.Row, true))
        {
            StatusText.Text = "Conclua a edição da nota antes de continuar.";
            return null;
        }

        try
        {
            return analysis with { Transcription = TranscriptionNoteEdit.Apply(transcription, rows, analysis.DurationSeconds) };
        }
        catch (FormatException error)
        {
            StatusText.Text = error.Message;
            return null;
        }
    }
}
