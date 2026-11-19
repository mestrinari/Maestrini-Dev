using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services;

namespace MaestriniDev.Windows.TaskNotes.Components;

public partial class TaskNoteAnnotations : UserControl
{
    private TaskNoteSession? _session;
    private bool _syncing;

    public TaskNoteAnnotations()
    {
        InitializeComponent();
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

            if (!string.Equals(DescriptionTextBox.Text, doc.Description, StringComparison.Ordinal))
            {
                var caret = DescriptionTextBox.CaretIndex;
                DescriptionTextBox.Text = doc.Description;
                if (DescriptionTextBox.IsKeyboardFocused)
                    DescriptionTextBox.CaretIndex = Math.Min(caret, DescriptionTextBox.Text.Length);
            }

            if (!string.Equals(NotesTextBox.Text, doc.Notes, StringComparison.Ordinal))
            {
                var caret = NotesTextBox.CaretIndex;
                NotesTextBox.Text = doc.Notes;
                if (NotesTextBox.IsKeyboardFocused)
                    NotesTextBox.CaretIndex = Math.Min(caret, NotesTextBox.Text.Length);
            }

            NotesCharCountText.Text = $"{doc.Notes.Length:N0} caracteres";
        }
        finally
        {
            _syncing = false;
        }
    }

    private void DescriptionTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing || _session == null) return;
        var text = DescriptionTextBox.Text;
        if (text.Length > 1_000_000) return;
        if (!string.Equals(text, _session.Document.Description, StringComparison.Ordinal))
        {
            _session.SetDescription(text, this);
        }
    }

    private void NotesTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing || _session == null) return;
        var text = NotesTextBox.Text;
        if (text.Length > 4_000_000) return;
        if (!string.Equals(text, _session.Document.Notes, StringComparison.Ordinal))
        {
            _session.SetNotes(text, this);
            NotesCharCountText.Text = $"{text.Length:N0} caracteres";
        }
    }
}

