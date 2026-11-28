using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Services;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

internal sealed class RichTextPasteWindow : Window
{
    private readonly RichTextBox _editor = new() { Padding = new Thickness(12), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly ComboBox _pasteMode = new()
    {
        MinWidth = 245, Margin = new Thickness(0, 0, 6, 4), SelectedIndex = 0,
        ItemsSource = new[] { "Colagem rica (RTF / HTML)", "Markdown (MD)", "HTML (código-fonte)", "Código C#" }
    };
    private readonly Action<string, string>? _apply;
    private bool _dirty;

    public RichTextPasteWindow(string text, string? rtf = null, Action<string, string>? apply = null)
    {
        _apply = apply;
        Title = "Editor de texto rico";
        Width = 760;
        Height = 540;
        MinWidth = 480;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var layout = new DockPanel { Margin = new Thickness(12) };
        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        layout.Children.Add(toolbar);
        layout.Children.Add(_status);
        layout.Children.Add(_editor);
        Content = layout;

        toolbar.Children.Add(_pasteMode);
        AddButton(toolbar, "Colar formatado (Ctrl+V)", PasteSelectedFormat, "Colar preservando o formato selecionado (padrão no Ctrl+V)");
        AddButton(toolbar, "Colar sem estilos (Ctrl+Shift+V)", PastePlainText, "Colar apenas texto simples sem estilos");
        if (apply is null)
        {
            AddButton(toolbar, "Abrir RTF…", OpenRtf);
            AddButton(toolbar, "Salvar RTF…", SaveRtf);
        }
        else
            AddButton(toolbar, "Aplicar à nota", ApplyToNote);

        if (rtf is null)
        {
            _editor.Document = RichClipboardPaste.CreatePlainFlowDocument(text);
        }
        else
        {
            try
            {
                _editor.Document = RichClipboardPaste.LoadRtfBase64(rtf, Colors.White);
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or IOException)
            {
                _editor.Document = RichClipboardPaste.CreatePlainFlowDocument(text);
                _status.Text = $"Não foi possível carregar o RTF salvo ({ex.Message}). Exibindo texto simples.";
            }
        }

        _editor.CaretPosition = _editor.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
        _editor.TextChanged += (_, _) => _dirty = true;
        _editor.AddHandler(CommandManager.PreviewExecutedEvent, new ExecutedRoutedEventHandler((_, e) =>
        {
            if (e.Command != ApplicationCommands.Paste)
                return;
            e.Handled = true;
            PasteSelectedFormat();
        }));
        DataObject.AddPastingHandler(_editor, (_, args) =>
        {
            if (!args.IsDragDrop)
                return;
            args.CancelCommand();
            PasteSelectedFormat(args.DataObject);
        });
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.V && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                e.Handled = true;
                PastePlainText();
            }
        };
        Closing += (_, e) => e.Cancel = !CanDiscard();
        Loaded += (_, _) => _editor.Focus();
    }

    private TextRange Range => new(_editor.Document.ContentStart, _editor.Document.ContentEnd);

    private static void AddButton(Panel panel, string title, Action action, string? tooltip = null)
    {
        var button = new Button
        {
            Content = title,
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 6, 4),
            ToolTip = tooltip
        };
        button.Click += (_, _) => action();
        panel.Children.Add(button);
    }

    private void PastePlainText() => Paste(useSelectedFormat: false, data: null);

    private void PasteSelectedFormat() => Paste(useSelectedFormat: true, data: null);

    private void PasteSelectedFormat(IDataObject data) => Paste(useSelectedFormat: true, data: data);

    private void Paste(bool useSelectedFormat, IDataObject? data)
    {
        try
        {
            data ??= RichClipboardPaste.TryGetClipboardDataObject();
            if (data is null)
            {
                _status.Text = "A área de transferência está indisponível no momento.";
                return;
            }

            if (useSelectedFormat && _pasteMode.SelectedIndex == 0)
            {
                if (!RichClipboardPaste.PasteRich(_editor, data, Colors.White))
                {
                    _status.Text = "A área de transferência não possui texto ou formato suportado.";
                    return;
                }
            }
            else if (useSelectedFormat)
            {
                var text = RichClipboardPaste.TryGetPlainText(data) ?? string.Empty;
                if (_pasteMode.SelectedIndex == 2 &&
                    !text.TrimStart().StartsWith('<') &&
                    data.GetDataPresent(DataFormats.Html) &&
                    data.GetData(DataFormats.Html) is string { Length: > 0 } html)
                {
                    text = ClipboardHtml.Fragment(html);
                }

                if (text.Length == 0)
                    return;

                var code = CreateSourceDocument(text, _pasteMode.SelectedIndex);
                RichClipboardPaste.PasteFlowDocument(_editor, code);
            }
            else
            {
                if (!RichClipboardPaste.PastePlainText(_editor, data))
                    return;
            }

            _editor.Focus();
            _status.Text = "";
        }
        catch (Exception ex) { _status.Text = $"Não foi possível colar. {ex.Message}"; }
    }

    private static FlowDocument CreateSourceDocument(string text, int mode)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var document = new FlowDocument();

        if (mode == 3)
        {
            var tree = CSharpSyntaxTree.ParseText(normalized);
            var root = tree.GetRoot();
            var spans = new List<(int Start, int End, Brush Brush)>();
            CollectCSharpSpans(root, spans);
            spans.Sort((a, b) => a.Start.CompareTo(b.Start));
            BuildLineParagraphs(document, normalized, spans);
            return document;
        }

        if (mode == 1)
        {
            var spans = CollectMarkdownSpans(normalized);
            BuildLineParagraphs(document, normalized, spans);
            return document;
        }

        if (mode == 2)
        {
            var spans = CollectHtmlSourceSpans(normalized);
            BuildLineParagraphs(document, normalized, spans);
            return document;
        }

        return RichClipboardPaste.CreatePlainFlowDocument(normalized);
    }

    private static void CollectCSharpSpans(SyntaxNode root, List<(int Start, int End, Brush Brush)> spans)
    {
        foreach (var trivia in root.DescendantTrivia())
        {
            var kind = trivia.Kind();
            if (kind is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia
                or SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia)
            {
                spans.Add((trivia.SpanStart, trivia.Span.End, Brushes.ForestGreen));
            }
            else if (trivia.IsDirective)
            {
                spans.Add((trivia.SpanStart, trivia.Span.End, Brushes.DarkSlateGray));
            }
        }

        foreach (var token in root.DescendantTokens())
        {
            if (token.Span.IsEmpty) continue;
            var kind = token.Kind();
            Brush? color = SyntaxFacts.IsKeywordKind(kind)
                ? Brushes.MediumBlue
                : kind switch
                {
                    SyntaxKind.StringLiteralToken or SyntaxKind.CharacterLiteralToken
                        or SyntaxKind.InterpolatedStringTextToken or SyntaxKind.Utf8StringLiteralToken
                        or SyntaxKind.SingleLineRawStringLiteralToken or SyntaxKind.MultiLineRawStringLiteralToken
                        => Brushes.Firebrick,
                    SyntaxKind.NumericLiteralToken => Brushes.SeaGreen,
                    _ => null
                };
            if (color != null)
                spans.Add((token.SpanStart, token.Span.End, color));
        }
    }

    private static List<(int Start, int End, Brush Brush)> CollectMarkdownSpans(string text)
    {
        var spans = new List<(int Start, int End, Brush Brush)>();
        foreach (Match match in Regex.Matches(text, @"(?m)^#{1,6}\s+[^\n]+"))
            spans.Add((match.Index, match.Index + match.Length, Brushes.MediumBlue));
        foreach (Match match in Regex.Matches(text, @"`[^`\n]+`"))
            spans.Add((match.Index, match.Index + match.Length, Brushes.Firebrick));
        foreach (Match match in Regex.Matches(text, @"\*\*[^*\n]+\*\*"))
            spans.Add((match.Index, match.Index + match.Length, Brushes.DarkSlateBlue));
        spans.Sort((a, b) => a.Start.CompareTo(b.Start));
        return spans;
    }

    private static List<(int Start, int End, Brush Brush)> CollectHtmlSourceSpans(string text)
    {
        var spans = new List<(int Start, int End, Brush Brush)>();
        foreach (Match match in Regex.Matches(text, @"<!--[\s\S]*?-->"))
            spans.Add((match.Index, match.Index + match.Length, Brushes.ForestGreen));
        foreach (Match match in Regex.Matches(text, @"</?[A-Za-z][\w:-]*|\s*/?>"))
            spans.Add((match.Index, match.Index + match.Length, Brushes.MediumBlue));
        foreach (Match match in Regex.Matches(text, @"""[^""\n]*""|'[^'\n]*'"))
            spans.Add((match.Index, match.Index + match.Length, Brushes.Firebrick));
        spans.Sort((a, b) => a.Start.CompareTo(b.Start));
        return spans;
    }

    private static void BuildLineParagraphs(FlowDocument document, string text, List<(int Start, int End, Brush Brush)> spans)
    {
        var mono = new FontFamily("Consolas");
        var spanIndex = 0;
        var lineStart = 0;

        while (lineStart <= text.Length)
        {
            var lineEnd = text.IndexOf('\n', lineStart);
            if (lineEnd < 0) lineEnd = text.Length;

            var paragraph = new Paragraph { FontFamily = mono, Margin = new Thickness(0) };
            var cursor = lineStart;

            while (spanIndex < spans.Count && spans[spanIndex].End <= lineStart)
                spanIndex++;

            var idx = spanIndex;
            while (idx < spans.Count && spans[idx].Start < lineEnd)
            {
                var (start, end, brush) = spans[idx];
                var clampedStart = Math.Max(start, cursor);
                var clampedEnd = Math.Min(end, lineEnd);

                if (clampedStart > cursor)
                    paragraph.Inlines.Add(new Run(text[cursor..clampedStart]));

                if (clampedEnd > clampedStart)
                {
                    paragraph.Inlines.Add(new Run(text[clampedStart..clampedEnd]) { Foreground = brush });
                    cursor = clampedEnd;
                }

                if (end <= lineEnd)
                    spanIndex = idx + 1;
                idx++;
            }

            if (cursor < lineEnd)
                paragraph.Inlines.Add(new Run(text[cursor..lineEnd]));

            document.Blocks.Add(paragraph);
            if (lineEnd == text.Length) break;
            lineStart = lineEnd + 1;
        }
    }

    private void OpenRtf()
    {
        if (!CanDiscard())
            return;
        var dialog = new OpenFileDialog { Filter = "Rich Text Format (*.rtf)|*.rtf" };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            var document = new FlowDocument();
            using var stream = File.OpenRead(dialog.FileName);
            new TextRange(document.ContentStart, document.ContentEnd).Load(stream, DataFormats.Rtf);
            RichClipboardPaste.EnsureReadableContrast(document, Colors.White);
            _editor.Document = document;
            _dirty = false;
            _status.Text = $"Aberto: {dialog.SafeFileName}";
        }
        catch (Exception ex) { _status.Text = $"Não foi possível abrir. {ex.Message}"; }
    }

    private void SaveRtf()
    {
        var dialog = new SaveFileDialog { Filter = "Rich Text Format (*.rtf)|*.rtf", DefaultExt = ".rtf", AddExtension = true };
        if (dialog.ShowDialog(this) != true)
            return;
        var temporary = dialog.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew))
                Range.Save(stream, DataFormats.Rtf);
            File.Move(temporary, dialog.FileName, overwrite: true);
            _dirty = false;
            _status.Text = $"Salvo: {dialog.SafeFileName}";
        }
        catch (Exception ex) { _status.Text = $"Não foi possível salvar. {ex.Message}"; }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private void ApplyToNote()
    {
        try
        {
            var text = RichClipboardPaste.ExtractPlainText(_editor.Document);
            var rtf = RichClipboardPaste.SaveRtfBase64(_editor.Document);
            _apply!(text, rtf);
            _dirty = false;
            Close();
        }
        catch (Exception ex) { _status.Text = $"Não foi possível aplicar. {ex.Message}"; }
    }

    private bool CanDiscard() => !_dirty || MessageBox.Show(this, "Descartar as alterações deste editor?",
        Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
}
