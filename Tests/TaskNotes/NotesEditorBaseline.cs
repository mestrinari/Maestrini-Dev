using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using MaestriniDev.Services;
using MaestriniDev.Windows;

internal static class NotesEditorBaseline
{
    public static void Run(Action<bool, string> check)
    {
        // Keep the window unloaded so this case does not open its auxiliary tool window.
        var window = new ConsoleWindow();
        try
        {
            var editor = (TextEditor)window.FindName("EditorTextBox");
            var language = (ComboBox)window.FindName("LanguageBox");
            var format = (Button)window.FindName("FormatButton");
            language.SelectedItem = language.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Content, "TXT"));
            const string original = "Título  \r\n\ttexto  ";
            window.DocumentText = original;
            editor.Document.UndoStack.ClearAll();
            format.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(window.DocumentText == $"Título{Environment.NewLine}  texto" && format.IsEnabled,
                "Notes WPF formats TXT through the regular button");
            editor.Document.UndoStack.Undo();
            check(window.DocumentText == original, "Notes WPF undo recovers the exact original text after formatting");
        }
        finally { window.Close(); }

        try
        {
            NoteFormatter.FormatAsync("{invalid", "JSON", 2, CancellationToken.None).GetAwaiter().GetResult();
            throw new InvalidOperationException("Expected invalid JSON to fail formatter validation.");
        }
        catch (System.Text.Json.JsonException)
        {
            check(true, "Notes formatter rejects invalid JSON before invoking Prettier");
        }
    }
    public static void TestFormatSnapshot(Action<bool, string> check, Action<Task> wait)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var window = new ConsoleWindow();
        try
        {
            window.DocumentText = "original";
            window.ChooseIndent(2);
            var plainResult = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var pending = window.FormatCurrentDocumentAsync((_, _, indent, _) =>
            {
                check(indent == 2, "Notes formatter captures the requested indentation");
                return plainResult.Task;
            });
            window.ChooseIndent(4);
            plainResult.SetResult("obsolete");
            wait(pending);
            check(!pending.Result && window.DocumentText == "original",
                "Notes rejects a formatting result generated with obsolete indentation");

            var source = new FlowDocument(new Paragraph(new Bold(new Run("texto rico"))));
            window.EnterRichTextModeFromRtfBase64(RichClipboardPaste.SaveRtfBase64(source));
            var rich = (RichTextBox)window.FindName("RichEditorBox");
            var richDocument = rich.Document;
            var before = RichClipboardPaste.SaveRtfBase64(richDocument);
            var failure = window.FormatCurrentDocumentAsync((_, _, _, _) =>
                Task.FromException<string>(new InvalidOperationException("simulated formatter failure")));
            try { wait(failure); }
            catch (InvalidOperationException error) when (error.Message == "simulated formatter failure") { }
            check(failure.IsFaulted && window.IsRichTextMode && ReferenceEquals(rich.Document, richDocument)
                && RichClipboardPaste.SaveRtfBase64(rich.Document) == before,
                "Notes preserves rich content and mode after formatting failure");

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var canceled = window.FormatCurrentDocumentAsync((_, _, _, _) => Task.FromCanceled<string>(cancellation.Token));
            try { wait(canceled); }
            catch (OperationCanceledException) { }
            check(canceled.IsCanceled && window.IsRichTextMode && ReferenceEquals(rich.Document, richDocument),
                "Notes preserves the rich document when formatting is canceled");

            var richResult = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var richPending = window.FormatCurrentDocumentAsync((_, _, _, _) => richResult.Task);
            rich.Document.Blocks.Add(new Paragraph(new Run("edição posterior")));
            richResult.SetResult("obsolete");
            wait(richPending);
            check(!richPending.Result && window.IsRichTextMode && window.DocumentText.Contains("edição posterior"),
                "Notes keeps edits made in the rich document during formatting");
        }
        finally
        {
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }
}
