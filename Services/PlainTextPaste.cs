using System.Runtime.InteropServices;
using System.Windows;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;

namespace MaestriniDev.Services;

internal static class PlainTextPaste
{
    public static void PreserveLayout(
        TextArea area,
        Func<bool>? enabled = null,
        Func<IDataObject, bool>? tryRichPaste = null)
    {
        DataObject.AddPastingHandler(area, (_, args) =>
        {
            if (args.IsDragDrop || enabled?.Invoke() == false ||
                area.Selection is RectangleSelection)
                return;

            try
            {
                var data = args.DataObject;
                if (data.GetDataPresent("MSDEVLineSelect") ||
                    data.GetDataPresent(RectangleSelection.RectangularSelectionDataType))
                    return;

                if (tryRichPaste != null && tryRichPaste(data))
                {
                    args.CancelCommand();
                    return;
                }

                var text = RichClipboardPaste.TryGetPlainText(data);
                if (string.IsNullOrEmpty(text))
                    return;

                args.CancelCommand();
                var normalized = NormalizeNewLines(area.Document, area.Caret.Line, text);
                area.Selection.ReplaceSelectionWithText(normalized);
                area.Caret.BringCaretToView();
            }
            catch (COMException)
            {
                return;
            }
        });
    }

    public static string NormalizeNewLines(TextDocument document, int line, string text)
    {
        ArgumentNullException.ThrowIfNull(document);
        var safeLine = Math.Clamp(line, 1, Math.Max(1, document.LineCount));
        var newLine = TextUtilities.GetNewLineFromDocument(document, safeLine);
        return TextUtilities.NormalizeNewLines(text, newLine);
    }
}
