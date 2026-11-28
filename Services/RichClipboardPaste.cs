using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MaestriniDev.Windows;

namespace MaestriniDev.Services;

internal static class RichClipboardPaste
{
    public static bool HasRichFormat(IDataObject? data)
    {
        if (data is null) return false;
        try
        {
            if (data.GetDataPresent(DataFormats.XamlPackage) &&
                data.GetData(DataFormats.XamlPackage) is MemoryStream { Length: > 0 })
                return true;

            if (data.GetDataPresent(DataFormats.Rtf) &&
                data.GetData(DataFormats.Rtf) is string { Length: > 0 })
                return true;

            if (data.GetDataPresent(DataFormats.Html) &&
                data.GetData(DataFormats.Html) is string { Length: > 0 })
                return true;
        }
        catch (ExternalException)
        {
            return false;
        }
        return false;
    }

    public static string? TryGetPlainText(IDataObject? data)
    {
        if (data is null) return null;
        try
        {
            if (data.GetDataPresent(DataFormats.UnicodeText) &&
                data.GetData(DataFormats.UnicodeText) is string unicode)
                return unicode;

            if (data.GetDataPresent(DataFormats.Text) &&
                data.GetData(DataFormats.Text) is string text)
                return text;
        }
        catch (ExternalException)
        {
            return null;
        }
        return null;
    }

    public static IDataObject? TryGetClipboardDataObject()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                return Clipboard.GetDataObject();
            }
            catch (COMException)
            {
                if (attempt < 2)
                    Thread.Sleep(15);
            }
            catch (ExternalException)
            {
                return null;
            }
        }
        return null;
    }

    public static byte[] EncodeRtfBytes(string rtf)
    {
        var sb = new StringBuilder(rtf.Length);
        foreach (var ch in rtf)
        {
            if (ch <= 0xFF)
                sb.Append(ch);
            else
                sb.Append(@"\u").Append((short)ch).Append('?');
        }
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    public static bool PasteRich(RichTextBox editor, IDataObject? data = null, Color? surfaceBackground = null)
    {
        ArgumentNullException.ThrowIfNull(editor);
        data ??= TryGetClipboardDataObject();
        if (data is null) return false;

        var pasted = false;
        try
        {
            if (data.GetDataPresent(DataFormats.XamlPackage) &&
                data.GetData(DataFormats.XamlPackage) is MemoryStream { Length: > 0 } xamlStream)
            {
                using var copy = new MemoryStream();
                xamlStream.Position = 0;
                xamlStream.CopyTo(copy);
                copy.Position = 0;
                editor.Selection.Load(copy, DataFormats.XamlPackage);
                pasted = true;
            }
            else if (data.GetDataPresent(DataFormats.Rtf) &&
                     data.GetData(DataFormats.Rtf) is string { Length: > 0 } rtf)
            {
                using var ms = new MemoryStream(EncodeRtfBytes(rtf));
                editor.Selection.Load(ms, DataFormats.Rtf);
                pasted = true;
            }
            else if (data.GetDataPresent(DataFormats.Html) &&
                     data.GetData(DataFormats.Html) is string { Length: > 0 } html)
            {
                var rendered = ClipboardHtml.Render(ClipboardHtml.Fragment(html));
                PasteFlowDocument(editor, rendered);
                pasted = true;
            }
            else
            {
                var plain = TryGetPlainText(data);
                if (!string.IsNullOrEmpty(plain))
                {
                    editor.Selection.Text = plain;
                    pasted = true;
                }
            }
        }
        catch (ExternalException)
        {
            return false;
        }

        if (!pasted) return false;

        if (surfaceBackground.HasValue)
            EnsureReadableContrast(editor.Document, surfaceBackground.Value);

        CollapseSelectionToEnd(editor);
        return true;
    }

    public static bool PastePlainText(RichTextBox editor, IDataObject? data = null)
    {
        ArgumentNullException.ThrowIfNull(editor);
        data ??= TryGetClipboardDataObject();
        var plain = TryGetPlainText(data);
        if (string.IsNullOrEmpty(plain)) return false;

        editor.Selection.Text = plain;
        CollapseSelectionToEnd(editor);
        return true;
    }

    public static void PasteFlowDocument(RichTextBox editor, FlowDocument source)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(source);

        var range = new TextRange(source.ContentStart, source.ContentEnd);
        using var stream = new MemoryStream();
        range.Save(stream, DataFormats.XamlPackage);
        stream.Position = 0;
        editor.Selection.Load(stream, DataFormats.XamlPackage);
        CollapseSelectionToEnd(editor);
    }

    public static string ExtractPlainText(FlowDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var text = new TextRange(document.ContentStart, document.ContentEnd).Text;
        if (text.EndsWith("\r\n", StringComparison.Ordinal))
            text = text[..^2];
        return text;
    }

    public static string SaveRtfBase64(FlowDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var stream = new MemoryStream();
        new TextRange(document.ContentStart, document.ContentEnd).Save(stream, DataFormats.Rtf);
        return Convert.ToBase64String(stream.ToArray());
    }

    public static FlowDocument LoadRtfBase64(string base64, Color? surfaceBackground = null)
    {
        ArgumentNullException.ThrowIfNull(base64);
        var document = new FlowDocument();
        using var stream = new MemoryStream(Convert.FromBase64String(base64));
        new TextRange(document.ContentStart, document.ContentEnd).Load(stream, DataFormats.Rtf);
        if (surfaceBackground.HasValue)
            EnsureReadableContrast(document, surfaceBackground.Value);
        return document;
    }

    public static FlowDocument CreatePlainFlowDocument(string text)
    {
        var document = new FlowDocument();
        var normalized = (text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        foreach (var line in lines)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0) };
            if (line.Length > 0)
                paragraph.Inlines.Add(new Run(line));
            document.Blocks.Add(paragraph);
        }
        return document;
    }

    public static TextPointer GetTextPointerAtCharOffset(FlowDocument document, int charOffset)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (charOffset <= 0)
            return document.ContentStart.GetInsertionPosition(LogicalDirection.Forward);

        var remaining = charOffset;
        var navigator = document.ContentStart;
        var seenFirstParagraph = false;

        while (navigator != null && navigator.CompareTo(document.ContentEnd) < 0)
        {
            var context = navigator.GetPointerContext(LogicalDirection.Forward);
            if (context == TextPointerContext.Text)
            {
                var runLength = navigator.GetTextRunLength(LogicalDirection.Forward);
                if (remaining <= runLength)
                    return navigator.GetPositionAtOffset(remaining);

                remaining -= runLength;
                navigator = navigator.GetPositionAtOffset(runLength);
                continue;
            }

            if (context == TextPointerContext.ElementStart && navigator.GetAdjacentElement(LogicalDirection.Forward) is Paragraph)
            {
                if (seenFirstParagraph)
                {
                    if (remaining <= 2)
                        return navigator.GetInsertionPosition(LogicalDirection.Forward);
                    remaining -= 2;
                }
                seenFirstParagraph = true;
            }
            else if (context == TextPointerContext.ElementStart && navigator.GetAdjacentElement(LogicalDirection.Forward) is LineBreak)
            {
                if (remaining <= 2)
                    return navigator.GetInsertionPosition(LogicalDirection.Forward);
                remaining -= 2;
            }

            navigator = navigator.GetNextContextPosition(LogicalDirection.Forward);
        }

        return document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
    }

    public static void EnsureReadableContrast(FlowDocument document, Color surfaceBackground)
    {
        ArgumentNullException.ThrowIfNull(document);
        foreach (var block in document.Blocks)
            FixContrastInBlock(block, surfaceBackground);
    }

    private static void FixContrastInBlock(Block block, Color inheritedBackground)
    {
        var effectiveBg = ResolveEffectiveBackground(block, inheritedBackground);
        FixLocalForeground(block, effectiveBg);

        switch (block)
        {
            case Paragraph paragraph:
                foreach (var inline in paragraph.Inlines)
                    FixContrastInInline(inline, effectiveBg);
                break;
            case Section section:
                foreach (var child in section.Blocks)
                    FixContrastInBlock(child, effectiveBg);
                break;
            case List list:
                foreach (var item in list.ListItems)
                {
                    var itemBg = ResolveEffectiveBackground(item, effectiveBg);
                    FixLocalForeground(item, itemBg);
                    foreach (var child in item.Blocks)
                        FixContrastInBlock(child, itemBg);
                }
                break;
            case Table table:
                foreach (var group in table.RowGroups)
                {
                    foreach (var row in group.Rows)
                    {
                        foreach (var cell in row.Cells)
                        {
                            var cellBg = ResolveEffectiveBackground(cell, effectiveBg);
                            FixLocalForeground(cell, cellBg);
                            foreach (var child in cell.Blocks)
                                FixContrastInBlock(child, cellBg);
                        }
                    }
                }
                break;
        }
    }

    private static void FixContrastInInline(Inline inline, Color inheritedBackground)
    {
        var effectiveBg = ResolveEffectiveBackground(inline, inheritedBackground);
        FixLocalForeground(inline, effectiveBg);

        if (inline is Span span)
        {
            foreach (var child in span.Inlines)
                FixContrastInInline(child, effectiveBg);
        }
    }

    private static Color ResolveEffectiveBackground(TextElement element, Color fallback)
    {
        if (element.ReadLocalValue(TextElement.BackgroundProperty) != DependencyProperty.UnsetValue &&
            element.Background is SolidColorBrush bgBrush &&
            bgBrush.Color.A >= 128)
        {
            return bgBrush.Color;
        }
        return fallback;
    }

    private static void FixLocalForeground(TextElement element, Color effectiveBackground)
    {
        if (element.ReadLocalValue(TextElement.ForegroundProperty) == DependencyProperty.UnsetValue)
            return;

        if (element.Foreground is not SolidColorBrush fgBrush)
            return;

        if (ContrastRatio(fgBrush.Color, effectiveBackground) < 2.5)
            element.ClearValue(TextElement.ForegroundProperty);
    }

    private static double ContrastRatio(Color a, Color b)
    {
        var l1 = RelativeLuminance(a);
        var l2 = RelativeLuminance(b);
        var bright = Math.Max(l1, l2);
        var dark = Math.Min(l1, l2);
        return (bright + 0.05) / (dark + 0.05);
    }

    private static double RelativeLuminance(Color c)
    {
        static double Linearize(byte channel)
        {
            var s = channel / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linearize(c.R) + 0.7152 * Linearize(c.G) + 0.0722 * Linearize(c.B);
    }

    private static void CollapseSelectionToEnd(RichTextBox editor)
    {
        editor.CaretPosition = editor.Selection.End;
        editor.Selection.Select(editor.CaretPosition, editor.CaretPosition);
    }
}

