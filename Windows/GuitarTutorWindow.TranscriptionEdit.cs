using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private readonly List<TranscriptionNoteEdit[]> _transcriptionUndo = [];
    private TranscriptionNoteEdit[]? _pendingTranscriptionEdit;

    private void ShowTranscriptionRows(TranscriptionResult? transcription)
    {
        _transcriptionUndo.Clear();
        TranscriptionVoiceCountBox.Text = (transcription?.VoiceCount
            ?? Math.Max(1, transcription?.Notes.Select(note => note.Notation?.Voice ?? 1).DefaultIfEmpty(1).Max() ?? 1))
            .ToString(System.Globalization.CultureInfo.InvariantCulture);
        _pendingTranscriptionEdit = null;
        TranscriptionGrid.ItemsSource = new ObservableCollection<TranscriptionNoteEdit>(
            transcription?.Notes.Select(note => new TranscriptionNoteEdit(note)) ?? []);
    }

    private TranscriptionNoteEdit[] SnapshotNotes() =>
        TranscriptionGrid.Items.OfType<TranscriptionNoteEdit>().Select(row => row.Copy()).ToArray();

    private void RememberNotes(TranscriptionNoteEdit[] before)
    {
        if (_transcriptionUndo.Count == 20) _transcriptionUndo.RemoveAt(0);
        _transcriptionUndo.Add(before);
        UndoTranscriptionButton.IsEnabled = IsIdle;
    }

    private void TranscriptionGrid_BeginningEdit(object sender, DataGridBeginningEditEventArgs e)
    {
        _pendingTranscriptionEdit = SnapshotNotes();
        UndoTranscriptionButton.IsEnabled = IsIdle;
    }

    private void TranscriptionGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        var before = _pendingTranscriptionEdit;
        _pendingTranscriptionEdit = null;
        if (e.EditAction == DataGridEditAction.Commit && before is not null)
        {
            RememberNotes(before);
            SchedulePdfPreview();
        }
        else
            UndoTranscriptionButton.IsEnabled = IsIdle && _transcriptionUndo.Count > 0;
    }

    private void UndoTranscription_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || !TranscriptionGrid.CommitEdit(DataGridEditingUnit.Row, true) || _transcriptionUndo.Count == 0)
            return;

        var notes = _transcriptionUndo[^1];
        _transcriptionUndo.RemoveAt(_transcriptionUndo.Count - 1);
        TranscriptionGrid.ItemsSource = new ObservableCollection<TranscriptionNoteEdit>(notes);
        SchedulePdfPreview();
        UpdateTranscriptionButtons();
        if (ReadEditedTranscription() is { } edited)
        {
            var profile = ReadCurrentAiProfile(AudioSettingsArea.Harmony);
            var instrument = _lastSession?.Instrument ?? (edited.Transcription?.Engine == TranscriptionResult.PianoEngine ? "piano" : "violao");
            var session = MusicSessionSummarizer.BuildPayload(edited, expectedString: SelectedExpectedString(),
                instrument: instrument, minChordDurationSeconds: profile.Harmony.MinChordDurationSeconds,
                minKeyConfidence: profile.Harmony.MinKeyConfidence);
            SetAnalysis(edited, session, preserveEditor: true);
            StatusText.Text = "Última edição da tabela desfeita.";
        }
    }

    private void UpdateTranscriptionButtons()
    {
        var editable = IsIdle && _lastAnalysis?.Transcription is not null;
        var hasRows = TranscriptionGrid.Items.Count > 0;
        TranscriptionGrid.IsReadOnly = !editable;
        UndoTranscriptionButton.IsEnabled = editable && (_transcriptionUndo.Count > 0 || _pendingTranscriptionEdit is not null);

        SelectAllTranscriptionRowsButton.IsEnabled = editable && hasRows;
        UpdateTranscriptionSelectionButtons();
        GenerateMusicXmlButton.IsEnabled = editable && hasRows;
        AddTranscriptionNoteButton.IsEnabled = editable;
        AddTranscriptionRestButton.IsEnabled = editable;
        RemoveTranscriptionNoteButton.IsEnabled = editable && hasRows;
        ApplyTranscriptionEditsButton.IsEnabled = editable;
        ExportTranscriptionJsonButton.IsEnabled = editable;
        ExportMusicXmlButton.IsEnabled = editable && hasRows;
        ExportPdfButton.IsEnabled = editable && hasRows;
    }

    private void TranscriptionFigure_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { DataContext: TranscriptionNoteEdit row, SelectedValue: string code } combo
            || code == row.Figure || (!combo.IsKeyboardFocusWithin && !combo.IsDropDownOpen))
            return;

        if (!ApplyFigureChoice(row, code))
            combo.GetBindingExpression(System.Windows.Controls.Primitives.Selector.SelectedValueProperty)?.UpdateTarget();
    }

    private void TranscriptionRows_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, TranscriptionGrid))
            UpdateTranscriptionSelectionButtons();
    }

    private void UpdateTranscriptionSelectionButtons()
    {
        if (BatchTranscriptionFigureBox is null || ApplyBatchTranscriptionFigureButton is null || TranscriptionGrid is null)
            return;

        var enabled = IsIdle && _lastAnalysis?.Transcription is not null && TranscriptionGrid.SelectedItems.Count > 0;
        BatchTranscriptionFigureBox.IsEnabled = enabled;
        ApplyBatchTranscriptionFigureButton.IsEnabled = enabled;
    }

    private void SelectAllTranscriptionRows_Click(object sender, RoutedEventArgs e)
    {
        if (IsIdle && TranscriptionGrid.CommitEdit(DataGridEditingUnit.Row, true))
            TranscriptionGrid.SelectAll();
    }

    private void ApplyBatchTranscriptionFigure_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || BatchTranscriptionFigureBox.SelectedValue is not string code ||
            !TranscriptionGrid.CommitEdit(DataGridEditingUnit.Row, true))
            return;

        var rows = TranscriptionGrid.SelectedItems.OfType<TranscriptionNoteEdit>().ToArray();
        if (rows.Length > 0 && ApplyFigureChoices(rows, code))
            StatusText.Text = $"Figura aplicada a {rows.Length} linha(s).";
    }

    internal bool ApplyFigureChoice(TranscriptionNoteEdit row, string code) =>
        code == row.Figure || ApplyFigureChoices([row], code);

    private bool ApplyFigureChoices(IReadOnlyList<TranscriptionNoteEdit> rows, string code)
    {
        if (!IsIdle || _lastAnalysis is not { Transcription: { } transcription } analysis) return false;

        try
        {
            var maxEnd = Math.Max(analysis.DurationSeconds,
                transcription.Notes.Select(note => note.EndSeconds).DefaultIfEmpty(0).Max());
            ScoreTimeline? timeline = null;
            var changes = new List<(TranscriptionNoteEdit Row, TranscriptionNoteEdit Edited)>();
            foreach (var row in rows)
            {
                var edited = row.Copy();
                try
                {
                    edited.SelectFigure(code, () => timeline ??= MusicXmlExporter.CreateScoreTimeline(
                        transcription, GetExportRhythm(transcription)), maxEnd);
                }
                catch (FormatException error)
                {
                    throw new FormatException($"Linha {TranscriptionGrid.Items.IndexOf(row) + 1}: {error.Message}", error);
                }

                if (edited.Figure != row.Figure || edited.End != row.End)
                    changes.Add((row, edited));
            }

            if (changes.Count == 0) return true;
            RememberNotes(SnapshotNotes());
            foreach (var (row, edited) in changes)
            {
                row.End = edited.End;
                row.Figure = edited.Figure;
            }

            SchedulePdfPreview();
            return true;
        }
        catch (FormatException error)
        {
            StatusText.Text = error.Message;
            return false;
        }
    }

    private void AddTranscriptionNote_Click(object sender, RoutedEventArgs e) => InsertTranscriptionRow(isRest: false);
    private void AddTranscriptionRest_Click(object sender, RoutedEventArgs e) => InsertTranscriptionRow(isRest: true);

    private void InsertTranscriptionRow(bool isRest)
    {
        if (!IsIdle || _lastAnalysis is not { Transcription: { } transcription } analysis ||
            TranscriptionGrid.ItemsSource is not ObservableCollection<TranscriptionNoteEdit> rows ||
            !TranscriptionGrid.CommitEdit(DataGridEditingUnit.Row, true))
            return;

        int voices;
        try { voices = ReadBoundedCount(TranscriptionVoiceCountBox.Text, "quantidade de vozes", 16); }
        catch (FormatException error) { StatusText.Text = error.Message; return; }

        var selected = TranscriptionGrid.SelectedItem as TranscriptionNoteEdit;
        int? velocity = transcription.Engine == TranscriptionResult.PianoEngine ? 80 : null;
        var row = selected?.Copy() ?? new TranscriptionNoteEdit(new TranscribedNote(0, Math.Min(0.25, analysis.DurationSeconds),
            60, "C4", 0.63, velocity));
        row.IsRest = isRest;
        if (!isRest && (selected?.IsRest == true || string.IsNullOrWhiteSpace(row.Midi)))
        {
            row.Midi = "60";
            row.Amplitude = "0.63";
            row.Velocity = velocity?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        }

        if (isRest && row.AvailableRestVoice(rows, voices) is int voice)
            row.Voice = voice.ToString(System.Globalization.CultureInfo.InvariantCulture);

        RememberNotes(SnapshotNotes());
        rows.Insert(selected is null ? rows.Count : rows.IndexOf(selected), row);
        TranscriptionGrid.SelectedItem = row;
        TranscriptionGrid.ScrollIntoView(row);
        UpdateTranscriptionButtons();
        SchedulePdfPreview();
    }

    private void RemoveTranscriptionNote_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || TranscriptionGrid.ItemsSource is not ObservableCollection<TranscriptionNoteEdit> rows) return;

        var selected = TranscriptionGrid.SelectedItems.OfType<TranscriptionNoteEdit>().ToArray();
        if (selected.Length == 0) return;
        RememberNotes(SnapshotNotes());
        foreach (var row in selected) rows.Remove(row);
        UpdateTranscriptionButtons();
        SchedulePdfPreview();
    }

    private void ApplyTranscriptionEdits_Click(object sender, RoutedEventArgs e)
    {
        if (ReadEditedTranscription() is not { } edited) return;

        var profile = ReadCurrentAiProfile(AudioSettingsArea.Harmony);
        var instrument = _lastSession?.Instrument ?? (edited.Transcription?.Engine == TranscriptionResult.PianoEngine ? "piano" : "violao");
        var session = MusicSessionSummarizer.BuildPayload(edited, expectedString: SelectedExpectedString(),
            instrument: instrument, minChordDurationSeconds: profile.Harmony.MinChordDurationSeconds,
            minKeyConfidence: profile.Harmony.MinKeyConfidence);
        SetAnalysis(edited, session, preserveEditor: true);
        StatusText.Text = "Edições aplicadas à transcrição.";
    }

    internal MusicAnalysisResult? ReadEditedTranscription(bool commit = true, Action<string>? showError = null)
    {
        if (!IsIdle || _lastAnalysis is not { Transcription: { } transcription } analysis ||
            TranscriptionGrid.ItemsSource is not ObservableCollection<TranscriptionNoteEdit> rows)
            return null;

        if (commit && !TranscriptionGrid.CommitEdit(DataGridEditingUnit.Row, true))
        {
            StatusText.Text = "Conclua a edição da nota antes de continuar.";
            return null;
        }

        try
        {
            var voices = ReadBoundedCount(TranscriptionVoiceCountBox.Text, "quantidade de vozes", 16);
            return analysis with { Transcription = TranscriptionNoteEdit.Apply(transcription, rows, analysis.DurationSeconds, voices) };
        }
        catch (FormatException error)
        {
            if (showError is null) StatusText.Text = error.Message;
            else showError(error.Message);
            return null;
        }
    }
}
