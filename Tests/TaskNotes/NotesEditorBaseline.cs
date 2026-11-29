using System.Windows;
using System.Windows.Controls;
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
}
