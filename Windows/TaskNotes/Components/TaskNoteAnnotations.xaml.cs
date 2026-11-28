using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Services;

namespace MaestriniDev.Windows.TaskNotes.Components;

public partial class TaskNoteAnnotations : UserControl
{
    private static readonly Color NotesSurfaceColor = Color.FromRgb(11, 17, 32);

    private TaskNoteSession? _session;
    private bool _syncing;
    private bool _forcePlainPaste;
    private bool _isRichMode;
    private string? _previewRtf;

    public bool IsRichMode => _isRichMode;

    public TaskNoteAnnotations()
    {
        InitializeComponent();
        NotesEditor.Options.IndentationSize = 2;
        NotesEditor.Options.ConvertTabsToSpaces = true;
        PlainTextPaste.PreserveLayout(NotesEditor.TextArea, enabled: null, tryRichPaste: TryPromoteNotesToRichPaste);
        DataObject.AddPastingHandler(RichNotesPreview, RichNotesPreview_OnPasting);
    }

    public void BindSession(TaskNoteSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (ReferenceEquals(_session, session))
        {
            RefreshFromSession();
            return;
        }

        if (_session != null)
            _session.Changed -= OnSessionChanged;

        _session = session;
        _session.Changed += OnSessionChanged;
        RefreshFromSession();
    }

    public void UnbindSession()
    {
        if (_session != null)
        {
            _session.Changed -= OnSessionChanged;
            _session = null;
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RefreshFromSession);
            return;
        }
        RefreshFromSession();
    }

    public void RefreshFromSession()
    {
        if (_session == null) return;
        _syncing = true;
        try
        {
            var doc = _session.Document;
            RefreshRichPreview(doc.NotesRtf);

            if (!string.Equals(DescriptionTextBox.Text, doc.Description, StringComparison.Ordinal))
            {
                var caret = DescriptionTextBox.CaretIndex;
                DescriptionTextBox.Text = doc.Description;
                if (DescriptionTextBox.IsKeyboardFocused)
                    DescriptionTextBox.CaretIndex = Math.Min(caret, DescriptionTextBox.Text.Length);
            }

            if (!_isRichMode && !string.Equals(NotesEditor.Text, doc.Notes, StringComparison.Ordinal))
            {
                var caret = NotesEditor.CaretOffset;
                var restoreCaret = NotesEditor.IsKeyboardFocusWithin;
                NotesEditor.Text = doc.Notes;
                if (restoreCaret)
                    NotesEditor.CaretOffset = Math.Min(caret, NotesEditor.Document.TextLength);
            }

            NotesCharCountText.Text = $"{doc.Notes.Length:N0} caracteres";
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RefreshRichPreview(string? rtf)
    {
        if (rtf != _previewRtf)
        {
            _previewRtf = rtf;
            try
            {
                RichNotesPreview.Document = rtf is not null
                    ? RichClipboardPaste.LoadRtfBase64(rtf, NotesSurfaceColor)
                    : new FlowDocument();
                RichNotesPreview.Tag = null;
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or IOException)
            {
                RichNotesPreview.Tag = ex.Message;
            }
        }

        var showRich = rtf is not null && RichNotesPreview.Tag is null;
        _isRichMode = showRich;
        NotesEditor.IsReadOnly = showRich;
        NotesEditor.Visibility = showRich ? Visibility.Collapsed : Visibility.Visible;
        RichNotesPreview.Visibility = showRich ? Visibility.Visible : Visibility.Collapsed;
        PlainTextModeButton.Visibility = showRich ? Visibility.Visible : Visibility.Collapsed;

        if (RichNotesPreview.Tag is string error)
        {
            RichNotesErrorText.Text = $"Não foi possível carregar a formatação rica ({error}). Exibindo texto simples.";
            RichNotesErrorText.Visibility = Visibility.Visible;
        }
        else if (RichNotesErrorText.Visibility == Visibility.Visible &&
                 RichNotesErrorText.Text.StartsWith("Não foi possível carregar a formatação rica", StringComparison.Ordinal))
        {
            RichNotesErrorText.Visibility = Visibility.Collapsed;
        }
    }

    internal bool TryPasteDataObject(IDataObject data, bool forcePlain = false)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (_isRichMode)
        {
            var ok = forcePlain
                ? RichClipboardPaste.PastePlainText(RichNotesPreview, data)
                : RichClipboardPaste.PasteRich(RichNotesPreview, data, NotesSurfaceColor);
            if (ok)
                SyncRichNotesToSession();
            return ok;
        }

        if (!forcePlain && TryPromoteNotesToRichPaste(data))
            return true;

        var plain = RichClipboardPaste.TryGetPlainText(data);
        if (string.IsNullOrEmpty(plain))
            return false;

        var normalized = PlainTextPaste.NormalizeNewLines(NotesEditor.Document, NotesEditor.TextArea.Caret.Line, plain);
        NotesEditor.TextArea.Selection.ReplaceSelectionWithText(normalized);
        NotesEditor.TextArea.Caret.BringCaretToView();
        return true;
    }

    private bool TryPromoteNotesToRichPaste(IDataObject data)
    {
        if (_forcePlainPaste || !RichClipboardPaste.HasRichFormat(data))
            return false;

        var existingText = NotesEditor.Text;
        var selStart = NotesEditor.SelectionStart;
        var selLength = NotesEditor.SelectionLength;

        _syncing = true;
        try
        {
            var flowDoc = RichClipboardPaste.CreatePlainFlowDocument(existingText);
            RichNotesPreview.Document = flowDoc;
            var startPtr = RichClipboardPaste.GetTextPointerAtCharOffset(flowDoc, selStart);
            var endPtr = selLength > 0
                ? RichClipboardPaste.GetTextPointerAtCharOffset(flowDoc, selStart + selLength)
                : startPtr;
            RichNotesPreview.Selection.Select(startPtr, endPtr);

            _isRichMode = true;
            NotesEditor.IsReadOnly = true;
            NotesEditor.Visibility = Visibility.Collapsed;
            RichNotesPreview.Visibility = Visibility.Visible;
            PlainTextModeButton.Visibility = Visibility.Visible;

            if (!RichClipboardPaste.PasteRich(RichNotesPreview, data, NotesSurfaceColor))
                return false;
        }
        finally
        {
            _syncing = false;
        }

        SyncRichNotesToSession();
        RichNotesPreview.Focus();
        return true;
    }

    private void RichNotesPreview_OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject == null) return;
        e.CancelCommand();
        var pasted = _forcePlainPaste
            ? RichClipboardPaste.PastePlainText(RichNotesPreview, e.DataObject)
            : RichClipboardPaste.PasteRich(RichNotesPreview, e.DataObject, NotesSurfaceColor);
        if (pasted)
            SyncRichNotesToSession();
    }

    private void RichNotesPreview_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing || _session == null || !_isRichMode) return;
        SyncRichNotesToSession();
    }

    private void SyncRichNotesToSession()
    {
        var plain = RichClipboardPaste.ExtractPlainText(RichNotesPreview.Document);
        if (plain.Length > 4_000_000)
        {
            RichNotesErrorText.Text = "Anotações excedem o limite de 4.000.000 caracteres e não foram sincronizadas.";
            RichNotesErrorText.Visibility = Visibility.Visible;
            return;
        }

        var rtf = RichClipboardPaste.SaveRtfBase64(RichNotesPreview.Document);
        if (rtf.Length > 8_000_000)
        {
            RichNotesErrorText.Text = "A formatação rica excede o limite de 8.000.000 caracteres (ex.: imagem grande colada) e não foi salva.";
            RichNotesErrorText.Visibility = Visibility.Visible;
            return;
        }

        RichNotesErrorText.Visibility = Visibility.Collapsed;
        NotesCharCountText.Text = $"{plain.Length:N0} caracteres";

        if (_session == null) return;
        _previewRtf = rtf;
        _session.SetNotesContent(plain, rtf, this);
    }

    private void NotesEditor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            _forcePlainPaste = true;
            try { NotesEditor.Paste(); }
            finally { _forcePlainPaste = false; }
            e.Handled = true;
        }
    }

    private void RichNotesPreview_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            _forcePlainPaste = true;
            try { RichNotesPreview.Paste(); }
            finally { _forcePlainPaste = false; }
            e.Handled = true;
        }
    }

    public void ConvertToPlainText()
    {
        var plain = _isRichMode
            ? RichClipboardPaste.ExtractPlainText(RichNotesPreview.Document)
            : NotesEditor.Text;

        _previewRtf = null;
        _isRichMode = false;
        RichNotesErrorText.Visibility = Visibility.Collapsed;

        if (_session != null)
            _session.SetNotes(plain, this);

        RefreshFromSession();
        NotesEditor.Focus();
    }

    private void ConvertToPlainText_Click(object sender, RoutedEventArgs e) => ConvertToPlainText();

    private void DescriptionTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing || _session == null) return;
        var text = DescriptionTextBox.Text;
        if (text.Length > 1_000_000)
        {
            RichNotesErrorText.Text = "A descrição excede o limite de 1.000.000 caracteres e não foi salva.";
            RichNotesErrorText.Visibility = Visibility.Visible;
            return;
        }
        if (RichNotesErrorText.Visibility == Visibility.Visible &&
            RichNotesErrorText.Text.StartsWith("A descrição excede", StringComparison.Ordinal))
            RichNotesErrorText.Visibility = Visibility.Collapsed;

        if (!string.Equals(text, _session.Document.Description, StringComparison.Ordinal))
            _session.SetDescription(text, this);
    }

    private void NotesEditor_TextChanged(object? sender, EventArgs e)
    {
        if (_syncing || _session == null) return;
        var text = NotesEditor.Text;
        if (text.Length > 4_000_000)
        {
            RichNotesErrorText.Text = "Anotações excedem o limite de 4.000.000 caracteres e não foram salvas.";
            RichNotesErrorText.Visibility = Visibility.Visible;
            return;
        }
        if (RichNotesErrorText.Visibility == Visibility.Visible &&
            RichNotesErrorText.Text.StartsWith("Anotações excedem", StringComparison.Ordinal))
            RichNotesErrorText.Visibility = Visibility.Collapsed;

        if (!string.Equals(text, _session.Document.Notes, StringComparison.Ordinal))
        {
            _session.SetNotes(text, this);
            NotesCharCountText.Text = $"{text.Length:N0} caracteres";
        }
    }

    private void OpenRichText_Click(object sender, RoutedEventArgs e)
    {
        if (_session is not { } session)
            return;

        var original = session.Document;
        try
        {
            var editor = new RichTextPasteWindow(original.Notes, original.NotesRtf, (text, rtf) =>
            {
                var current = session.Document;
                if (current.Notes != original.Notes || current.NotesRtf != original.NotesRtf)
                    throw new InvalidOperationException("As anotações mudaram em outra janela. Reabra o editor de texto rico.");
                session.SetNotesContent(text, rtf, this);
            }) { Owner = Window.GetWindow(this) };
            editor.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "Editor de texto rico", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
