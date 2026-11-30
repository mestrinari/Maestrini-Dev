using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using HtmlAgilityPack;

namespace MaestriniDev.Windows;

internal static class ClipboardHtml
{
    private static readonly HashSet<string> BlockTags =
    [
        "p", "div", "section", "article", "header", "footer", "main", "aside", "nav",
        "pre", "blockquote", "h1", "h2", "h3", "h4", "h5", "h6",
        "ul", "ol", "li", "table", "thead", "tbody", "tfoot", "tr", "hr"
    ];

    private static readonly HashSet<string> IgnoredTags =
    [
        "head", "script", "style", "iframe", "object", "template", "noscript", "svg", "meta", "link"
    ];

    private static readonly SolidColorBrush QuoteBorderBrush = FreezeBrush(Color.FromArgb(127, 148, 163, 184));
    private static readonly SolidColorBrush TableBorderBrush = FreezeBrush(Color.FromArgb(90, 148, 163, 184));
    private static readonly SolidColorBrush HorizontalRuleBrush = FreezeBrush(Color.FromArgb(100, 148, 163, 184));

    private sealed record ConfiguracaoHtml(Action<HtmlNode, Run>? ConfigurarRun,
        Action<HtmlNode, int, Paragraph>? RegistrarTitulo, Func<HtmlNode, Span?>? CriarSpan);

    private sealed class InlineStyleState
    {
        public FontFamily? FontFamily { get; set; }
        public double? FontSize { get; set; }
        public FontWeight? FontWeight { get; set; }
        public FontStyle? FontStyle { get; set; }
        public bool Underline { get; set; }
        public bool Strikethrough { get; set; }
        public bool ClearDecorations { get; set; }
        public Brush? Foreground { get; set; }
        public Brush? Background { get; set; }
        public BaselineAlignment? Baseline { get; set; }
        public TextAlignment? TextAlignment { get; set; }
        public bool? PreserveWhitespace { get; set; }
    }

    public static string Fragment(string data)
    {
        const string startMarker = "<!--StartFragment-->";
        const string endMarker = "<!--EndFragment-->";
        var marker = data.IndexOf(startMarker, StringComparison.OrdinalIgnoreCase);
        if (marker >= 0)
        {
            var start = marker + startMarker.Length;
            var end = data.IndexOf(endMarker, start, StringComparison.OrdinalIgnoreCase);
            if (end >= start)
                return data[start..end];
        }

        var startMatch = Regex.Match(data, @"^StartFragment:(\d+)", RegexOptions.Multiline);
        var endMatch = Regex.Match(data, @"^EndFragment:(\d+)", RegexOptions.Multiline);
        var utf8 = Encoding.UTF8.GetBytes(data);
        if (int.TryParse(startMatch.Groups[1].Value, out var from) &&
            int.TryParse(endMatch.Groups[1].Value, out var to) && to > from && to <= utf8.Length)
            return Encoding.UTF8.GetString(utf8, from, to - from);

        var firstTag = data.IndexOf('<');
        return firstTag >= 0 ? data[firstTag..] : data;
    }

    public static FlowDocument Render(string html)
    {
        var source = new HtmlDocument { OptionMaxNestedChildNodes = 128 };
        source.LoadHtml(html ?? string.Empty);

        var document = new FlowDocument();
        Paragraph? activeParagraph = null;

        AppendNodes(
            source.DocumentNode.ChildNodes,
            document.Blocks,
            ref activeParagraph,
            preserveWhitespace: false,
            inPre: false,
            inBlockquote: false,
            compactMargin: false,
            defaultAlignment: null,
            inheritedFontFamily: null,
            configuracao: null);

        return FinalizarDocumento(document, ref activeParagraph);
    }

    internal static async Task<FlowDocument> RenderPreparadoAsync(HtmlDocument source, Action<HtmlNode, Run>? configurarRun,
        CancellationToken cancelamento, Action<HtmlNode, int, Paragraph>? registrarTitulo = null,
        Func<HtmlNode, Span?>? criarSpan = null)
    {
        var configuracao = new ConfiguracaoHtml(configurarRun, registrarTitulo, criarSpan);
        var document = new FlowDocument();
        Paragraph? activeParagraph = null;
        // Cede o Dispatcher entre blocos quando o lote passa de aproximadamente meio frame.
        var intervalo = TimeSpan.FromMilliseconds(8);
        var lote = Stopwatch.StartNew();
        foreach (var node in source.DocumentNode.ChildNodes)
        {
            cancelamento.ThrowIfCancellationRequested();
            AppendNode(node, document.Blocks, ref activeParagraph, preserveWhitespace: false,
                inPre: false, inBlockquote: false, compactMargin: false, defaultAlignment: null,
                inheritedFontFamily: null, configuracao);

            if (lote.Elapsed < intervalo) continue;
            await Dispatcher.Yield(DispatcherPriority.Background);
            lote.Restart();
        }

        cancelamento.ThrowIfCancellationRequested();
        return FinalizarDocumento(document, ref activeParagraph);
    }

    private static FlowDocument FinalizarDocumento(FlowDocument document, ref Paragraph? activeParagraph)
    {
        FlushParagraph(document.Blocks, ref activeParagraph);

        if (document.Blocks.Count == 0)
            document.Blocks.Add(new Paragraph { Margin = new Thickness(0) });

        return document;
    }

    private static void AppendNodes(
        HtmlNodeCollection nodes,
        BlockCollection blocks,
        ref Paragraph? activeParagraph,
        bool preserveWhitespace,
        bool inPre,
        bool inBlockquote,
        bool compactMargin,
        TextAlignment? defaultAlignment,
        FontFamily? inheritedFontFamily,
        ConfiguracaoHtml? configuracao)
    {
        foreach (var child in nodes)
        {
            AppendNode(
                child,
                blocks,
                ref activeParagraph,
                preserveWhitespace,
                inPre,
                inBlockquote,
                compactMargin,
                defaultAlignment,
                inheritedFontFamily,
                configuracao);
        }
    }

    private static void AppendNode(
        HtmlNode node,
        BlockCollection blocks,
        ref Paragraph? activeParagraph,
        bool preserveWhitespace,
        bool inPre,
        bool inBlockquote,
        bool compactMargin,
        TextAlignment? defaultAlignment,
        FontFamily? inheritedFontFamily,
        ConfiguracaoHtml? configuracao)
    {
        if (node.NodeType == HtmlNodeType.Comment || IgnoredTags.Contains(node.Name))
            return;

        if (node is HtmlTextNode textNode)
        {
            var raw = HtmlEntity.DeEntitize(textNode.Text);
            if (raw.Length == 0)
                return;

            if (preserveWhitespace)
            {
                if (raw.Trim('\r', '\n').Length == 0 && activeParagraph == null)
                    return;

                var paragraph = EnsureParagraph(
                    ref activeParagraph,
                    inPre,
                    inBlockquote,
                    compactMargin,
                    defaultAlignment,
                    inheritedFontFamily);

                AppendPreservedText(paragraph.Inlines, raw, inheritedFontFamily, textNode, configuracao);
                return;
            }

            var collapsed = Regex.Replace(raw, @"[\t\r\n ]+", " ");
            if (collapsed.Length == 0)
                return;

            if (collapsed == " " && (activeParagraph == null || EndsWithBreakOrSpace(activeParagraph.Inlines)))
                return;

            var target = EnsureParagraph(
                ref activeParagraph,
                inPre,
                inBlockquote,
                compactMargin,
                defaultAlignment,
                inheritedFontFamily);

            target.Inlines.Add(CreateStyledRun(collapsed, inheritedFontFamily, textNode, configuracao));
            return;
        }

        var tag = node.Name.ToLowerInvariant();
        var style = ParseStyle(node);
        var nextPreserve = style.PreserveWhitespace ?? (preserveWhitespace || tag == "pre");
        var nextPre = inPre || tag == "pre" || style.PreserveWhitespace == true;
        var nextAlignment = style.TextAlignment ?? defaultAlignment;
        var nextFont = style.FontFamily ?? inheritedFontFamily;

        if (tag == "br")
        {
            var target = EnsureParagraph(
                ref activeParagraph,
                nextPre,
                inBlockquote,
                compactMargin,
                nextAlignment,
                nextFont);
            target.Inlines.Add(new LineBreak());
            return;
        }

        if (tag == "hr")
        {
            FlushParagraph(blocks, ref activeParagraph);
            blocks.Add(new Paragraph
            {
                Margin = new Thickness(0, 4, 0, 4),
                BorderBrush = HorizontalRuleBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                FontSize = 1
            });
            return;
        }

        if (tag is "ul" or "ol")
        {
            FlushParagraph(blocks, ref activeParagraph);
            var list = BuildList(node, tag == "ol", nextPreserve, inBlockquote, nextAlignment, nextFont, configuracao);
            if (list.ListItems.Count > 0)
                blocks.Add(list);
            return;
        }

        if (tag == "table")
        {
            FlushParagraph(blocks, ref activeParagraph);
            var table = BuildTable(node, nextPreserve, nextAlignment, nextFont, configuracao);
            if (table.RowGroups.Count > 0 && table.RowGroups[0].Rows.Count > 0)
                blocks.Add(table);
            return;
        }

        if (tag == "li")
        {
            FlushParagraph(blocks, ref activeParagraph);
            var list = new List
            {
                MarkerStyle = TextMarkerStyle.Disc,
                Margin = new Thickness(0, 0, 0, 4),
                Padding = new Thickness(18, 0, 0, 0)
            };
            var item = new ListItem();
            Paragraph? itemParagraph = null;
            AppendNodes(node.ChildNodes, item.Blocks, ref itemParagraph, nextPreserve, nextPre, inBlockquote, true,
                nextAlignment, nextFont, configuracao);
            FlushParagraph(item.Blocks, ref itemParagraph);
            if (item.Blocks.Count > 0)
            {
                list.ListItems.Add(item);
                blocks.Add(list);
            }
            return;
        }

        if (BlockTags.Contains(tag))
        {
            FlushParagraph(blocks, ref activeParagraph);
            var blockQuoteHere = inBlockquote || tag == "blockquote";

            if (HasChildBlocks(node))
            {
                Paragraph? nestedParagraph = null;
                AppendNodes(
                    node.ChildNodes,
                    blocks,
                    ref nestedParagraph,
                    nextPreserve,
                    nextPre,
                    blockQuoteHere,
                    compactMargin,
                    nextAlignment,
                    nextFont,
                    configuracao);
                FlushParagraph(blocks, ref nestedParagraph);
            }
            else
            {
                var paragraph = CreateParagraph(nextPre, blockQuoteHere, compactMargin, nextAlignment, nextFont);
                ApplyBlockStyle(paragraph, style);
                AppendInlineChildren(node, paragraph.Inlines, nextPreserve, nextFont, configuracao);
                if (paragraph.Inlines.Count > 0)
                {
                    blocks.Add(paragraph);
                    if (tag.Length == 2 && tag[0] == 'h' && tag[1] is >= '1' and <= '6')
                        configuracao?.RegistrarTitulo?.Invoke(node, tag[1] - '0', paragraph);
                }
            }
            return;
        }

        // Inline element
        var inlineTarget = EnsureParagraph(
            ref activeParagraph,
            nextPre,
            inBlockquote,
            compactMargin,
            nextAlignment,
            nextFont);

        var span = configuracao?.CriarSpan?.Invoke(node) ?? new Span();
        ApplyInlineStyle(span, style);
        AppendInlineChildren(node, span.Inlines, nextPreserve, nextFont, configuracao);
        if (span.Inlines.Count > 0)
            inlineTarget.Inlines.Add(span);
    }

    private static void AppendInlineChildren(
        HtmlNode parent,
        InlineCollection output,
        bool preserveWhitespace,
        FontFamily? inheritedFontFamily,
        ConfiguracaoHtml? configuracao)
    {
        foreach (var child in parent.ChildNodes)
        {
            if (child.NodeType == HtmlNodeType.Comment || IgnoredTags.Contains(child.Name))
                continue;

            if (child is HtmlTextNode textNode)
            {
                var raw = HtmlEntity.DeEntitize(textNode.Text);
                if (raw.Length == 0)
                    continue;

                if (preserveWhitespace)
                {
                    AppendPreservedText(output, raw, inheritedFontFamily, textNode, configuracao);
                    continue;
                }

                var collapsed = Regex.Replace(raw, @"[\t\r\n ]+", " ");
                if (collapsed.Length == 0)
                    continue;

                if (collapsed == " " && (output.Count == 0 || EndsWithBreakOrSpace(output)))
                    continue;

                output.Add(CreateStyledRun(collapsed, inheritedFontFamily, textNode, configuracao));
                continue;
            }

            var tag = child.Name.ToLowerInvariant();
            if (tag == "br")
            {
                output.Add(new LineBreak());
                continue;
            }

            var style = ParseStyle(child);
            var childPreserve = style.PreserveWhitespace ?? (preserveWhitespace || tag == "pre");
            var childFont = style.FontFamily ?? inheritedFontFamily;

            var span = configuracao?.CriarSpan?.Invoke(child) ?? new Span();
            ApplyInlineStyle(span, style);
            AppendInlineChildren(child, span.Inlines, childPreserve, childFont, configuracao);
            if (span.Inlines.Count > 0)
                output.Add(span);
        }
    }

    private static List BuildList(
        HtmlNode listNode,
        bool ordered,
        bool preserveWhitespace,
        bool inBlockquote,
        TextAlignment? defaultAlignment,
        FontFamily? inheritedFontFamily,
        ConfiguracaoHtml? configuracao)
    {
        var list = new List
        {
            MarkerStyle = ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Margin = new Thickness(0, 0, 0, 4),
            Padding = new Thickness(18, 0, 0, 0)
        };

        foreach (var child in listNode.ChildNodes)
        {
            if (!child.Name.Equals("li", StringComparison.OrdinalIgnoreCase))
                continue;

            var style = ParseStyle(child);
            var item = new ListItem();
            Paragraph? p = null;
            AppendNodes(
                child.ChildNodes,
                item.Blocks,
                ref p,
                style.PreserveWhitespace ?? preserveWhitespace,
                style.PreserveWhitespace == true,
                inBlockquote,
                compactMargin: true,
                style.TextAlignment ?? defaultAlignment,
                style.FontFamily ?? inheritedFontFamily,
                configuracao);
            FlushParagraph(item.Blocks, ref p);

            if (item.Blocks.Count == 0)
                item.Blocks.Add(new Paragraph { Margin = new Thickness(0) });

            list.ListItems.Add(item);
        }

        return list;
    }

    private static Table BuildTable(
        HtmlNode tableNode,
        bool preserveWhitespace,
        TextAlignment? defaultAlignment,
        FontFamily? inheritedFontFamily,
        ConfiguracaoHtml? configuracao)
    {
        var table = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 0, 0, 6)
        };
        var group = new TableRowGroup();
        table.RowGroups.Add(group);

        var maxCols = 0;
        foreach (var rowNode in CollectTableRows(tableNode))
        {
            var row = new TableRow();
            var colCount = 0;
            foreach (var cellNode in rowNode.ChildNodes)
            {
                var cellTag = cellNode.Name.ToLowerInvariant();
                if (cellTag is not ("td" or "th"))
                    continue;

                colCount++;
                var style = ParseStyle(cellNode);
                var cell = new TableCell
                {
                    BorderBrush = TableBorderBrush,
                    BorderThickness = new Thickness(0.5),
                    Padding = new Thickness(6, 3, 6, 3)
                };
                if (style.Background != null)
                    cell.Background = style.Background;

                Paragraph? p = null;
                AppendNodes(
                    cellNode.ChildNodes,
                    cell.Blocks,
                    ref p,
                    style.PreserveWhitespace ?? preserveWhitespace,
                    style.PreserveWhitespace == true,
                    inBlockquote: false,
                    compactMargin: true,
                    style.TextAlignment ?? defaultAlignment,
                    style.FontFamily ?? inheritedFontFamily,
                    configuracao);
                FlushParagraph(cell.Blocks, ref p);

                if (cellTag == "th")
                {
                    foreach (var block in cell.Blocks.OfType<Paragraph>())
                        block.FontWeight = FontWeights.Bold;
                }

                if (cell.Blocks.Count == 0)
                    cell.Blocks.Add(new Paragraph { Margin = new Thickness(0) });

                row.Cells.Add(cell);
            }

            if (row.Cells.Count > 0)
            {
                maxCols = Math.Max(maxCols, colCount);
                group.Rows.Add(row);
            }
        }

        for (var i = 0; i < maxCols; i++)
            table.Columns.Add(new TableColumn());

        return table;
    }

    private static IEnumerable<HtmlNode> CollectTableRows(HtmlNode node)
    {
        foreach (var child in node.ChildNodes)
        {
            var name = child.Name.ToLowerInvariant();
            if (name == "tr")
                yield return child;
            else if (name is "thead" or "tbody" or "tfoot")
            {
                foreach (var row in CollectTableRows(child))
                    yield return row;
            }
        }
    }

    private static bool HasChildBlocks(HtmlNode node)
    {
        foreach (var child in node.ChildNodes)
        {
            if (child.NodeType != HtmlNodeType.Element)
                continue;

            var name = child.Name.ToLowerInvariant();
            if (BlockTags.Contains(name) || name is "ul" or "ol" or "table")
                return true;
        }
        return false;
    }

    private static Paragraph EnsureParagraph(
        ref Paragraph? activeParagraph,
        bool inPre,
        bool inBlockquote,
        bool compactMargin,
        TextAlignment? alignment,
        FontFamily? fontFamily)
    {
        activeParagraph ??= CreateParagraph(inPre, inBlockquote, compactMargin, alignment, fontFamily);
        return activeParagraph;
    }

    private static Paragraph CreateParagraph(
        bool inPre,
        bool inBlockquote,
        bool compactMargin,
        TextAlignment? alignment,
        FontFamily? fontFamily)
    {
        var p = new Paragraph
        {
            Margin = (inPre || compactMargin) ? new Thickness(0) : new Thickness(0, 0, 0, 4)
        };

        if (inPre)
            p.FontFamily = new FontFamily("Consolas");
        else if (fontFamily != null)
            p.FontFamily = fontFamily;

        if (inBlockquote)
        {
            p.BorderThickness = new Thickness(3, 0, 0, 0);
            p.BorderBrush = QuoteBorderBrush;
            p.Padding = new Thickness(8, 2, 0, 2);
            p.Margin = new Thickness(8, 4, 0, 4);
        }

        if (alignment.HasValue)
            p.TextAlignment = alignment.Value;

        return p;
    }

    private static void FlushParagraph(BlockCollection blocks, ref Paragraph? activeParagraph)
    {
        if (activeParagraph != null)
        {
            if (activeParagraph.Inlines.Count > 0)
                blocks.Add(activeParagraph);
            activeParagraph = null;
        }
    }

    private static void AppendPreservedText(InlineCollection output, string text, FontFamily? fontFamily,
        HtmlNode origem, ConfiguracaoHtml? configuracao)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var parts = normalized.Split('\n');
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length > 0)
                output.Add(CreateStyledRun(parts[i], fontFamily, origem, configuracao));
            if (i < parts.Length - 1)
                output.Add(new LineBreak());
        }
    }

    private static Run CreateStyledRun(string text, FontFamily? fontFamily, HtmlNode origem, ConfiguracaoHtml? configuracao)
    {
        var run = new Run(text);
        if (fontFamily != null)
            run.FontFamily = fontFamily;
        configuracao?.ConfigurarRun?.Invoke(origem, run);
        return run;
    }

    private static bool EndsWithBreakOrSpace(InlineCollection inlines)
    {
        if (inlines.Count == 0) return false;
        var last = inlines.LastInline;
        if (last is LineBreak) return true;
        if (last is Run run) return run.Text.EndsWith(' ');
        if (last is Span span) return EndsWithBreakOrSpace(span.Inlines);
        return false;
    }

    private static InlineStyleState ParseStyle(HtmlNode node)
    {
        var state = new InlineStyleState();
        var tag = node.Name.ToLowerInvariant();

        if (tag is "b" or "strong" or "th" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
            state.FontWeight = FontWeights.Bold;
        if (tag is "i" or "em")
            state.FontStyle = FontStyles.Italic;
        if (tag == "u")
            state.Underline = true;
        if (tag is "s" or "del" or "strike")
            state.Strikethrough = true;
        if (tag is "code" or "pre" or "kbd" or "samp")
            state.FontFamily = new FontFamily("Consolas");
        if (tag == "sup")
            state.Baseline = BaselineAlignment.Superscript;
        else if (tag == "sub")
            state.Baseline = BaselineAlignment.Subscript;

        if (tag is "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
        {
            state.FontSize = tag switch
            {
                "h1" => 26,
                "h2" => 22,
                "h3" => 19,
                "h4" => 16,
                "h5" => 14,
                _ => 13
            };
        }

        var colorAttr = node.GetAttributeValue("color", "");
        if (TryParseBrush(colorAttr, out var attrForeground))
            state.Foreground = attrForeground;

        var faceAttr = node.GetAttributeValue("face", "");
        if (faceAttr.Length > 0)
            state.FontFamily = ParseFontFamily(faceAttr);

        var alignAttr = node.GetAttributeValue("align", "");
        if (TryParseTextAlignment(alignAttr, out var attrAlign))
            state.TextAlignment = attrAlign;

        foreach (var declaration in node.GetAttributeValue("style", "").Split(';'))
        {
            var colon = declaration.IndexOf(':');
            if (colon < 0) continue;
            var prop = declaration[..colon].Trim().ToLowerInvariant();
            var value = declaration[(colon + 1)..].Replace("!important", "", StringComparison.OrdinalIgnoreCase).Trim();
            if (value.Length == 0) continue;

            switch (prop)
            {
                case "font-family":
                    state.FontFamily = ParseFontFamily(value) ?? state.FontFamily;
                    break;
                case "font-size":
                    if (TryParseFontSize(value, out var fontSize))
                        state.FontSize = fontSize;
                    break;
                case "color":
                    if (TryParseBrush(value, out var fg))
                        state.Foreground = fg;
                    break;
                case "background-color":
                    if (TryParseBrush(value, out var bg))
                        state.Background = bg;
                    break;
                case "font-weight":
                    state.FontWeight = value is "bold" or "bolder" ||
                        (int.TryParse(value, out var weight) && weight >= 600)
                        ? FontWeights.Bold
                        : FontWeights.Normal;
                    break;
                case "font-style":
                    state.FontStyle = value is "italic" or "oblique" ? FontStyles.Italic : FontStyles.Normal;
                    break;
                case "text-decoration":
                case "text-decoration-line":
                    if (value.Equals("none", StringComparison.OrdinalIgnoreCase))
                    {
                        state.Underline = false;
                        state.Strikethrough = false;
                        state.ClearDecorations = true;
                    }
                    else
                    {
                        if (value.Contains("underline", StringComparison.OrdinalIgnoreCase))
                            state.Underline = true;
                        if (value.Contains("line-through", StringComparison.OrdinalIgnoreCase))
                            state.Strikethrough = true;
                    }
                    break;
                case "text-align":
                    if (TryParseTextAlignment(value, out var cssAlign))
                        state.TextAlignment = cssAlign;
                    break;
                case "white-space":
                    if (value.Equals("pre", StringComparison.OrdinalIgnoreCase) ||
                        value.Equals("pre-wrap", StringComparison.OrdinalIgnoreCase) ||
                        value.Equals("break-spaces", StringComparison.OrdinalIgnoreCase))
                        state.PreserveWhitespace = true;
                    else if (value.Equals("normal", StringComparison.OrdinalIgnoreCase) ||
                             value.Equals("nowrap", StringComparison.OrdinalIgnoreCase))
                        state.PreserveWhitespace = false;
                    break;
            }
        }

        return state;
    }

    private static void ApplyBlockStyle(Paragraph paragraph, InlineStyleState style)
    {
        if (style.FontFamily != null) paragraph.FontFamily = style.FontFamily;
        if (style.FontSize.HasValue) paragraph.FontSize = style.FontSize.Value;
        if (style.FontWeight.HasValue) paragraph.FontWeight = style.FontWeight.Value;
        if (style.FontStyle.HasValue) paragraph.FontStyle = style.FontStyle.Value;
        if (style.Foreground != null) paragraph.Foreground = style.Foreground;
        if (style.Background != null) paragraph.Background = style.Background;
        if (style.TextAlignment.HasValue) paragraph.TextAlignment = style.TextAlignment.Value;

        var decorations = BuildTextDecorations(style);
        if (decorations != null) paragraph.TextDecorations = decorations;
    }

    private static void ApplyInlineStyle(Span span, InlineStyleState style)
    {
        if (style.FontFamily != null) span.FontFamily = style.FontFamily;
        if (style.FontSize.HasValue) span.FontSize = style.FontSize.Value;
        if (style.FontWeight.HasValue) span.FontWeight = style.FontWeight.Value;
        if (style.FontStyle.HasValue) span.FontStyle = style.FontStyle.Value;
        if (style.Foreground != null) span.Foreground = style.Foreground;
        if (style.Background != null) span.Background = style.Background;
        if (style.Baseline.HasValue) span.BaselineAlignment = style.Baseline.Value;

        var decorations = BuildTextDecorations(style);
        if (decorations != null) span.TextDecorations = decorations;
    }

    private static TextDecorationCollection? BuildTextDecorations(InlineStyleState style)
    {
        if (!style.Underline && !style.Strikethrough && !style.ClearDecorations)
            return null;

        var collection = new TextDecorationCollection();
        if (style.Underline)
        {
            foreach (var d in TextDecorations.Underline)
                collection.Add(d);
        }
        if (style.Strikethrough)
        {
            foreach (var d in TextDecorations.Strikethrough)
                collection.Add(d);
        }
        collection.Freeze();
        return collection;
    }

    private static FontFamily? ParseFontFamily(string value)
    {
        var family = value.Split(',')[0].Trim(' ', '\'', '"');
        if (family.Length > 0 && family.Length < 100 && !family.Contains('#'))
            return new FontFamily(family);
        return null;
    }

    private static bool TryParseFontSize(string value, out double size)
    {
        size = 0;
        var match = Regex.Match(value, @"^([\d.]+)\s*(px|pt|em|rem|%)?$", RegexOptions.IgnoreCase);
        if (!match.Success || !double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            return false;

        var unit = match.Groups[2].Value.ToLowerInvariant();
        var px = unit switch
        {
            "pt" => parsed * (4.0 / 3.0),
            "em" or "rem" => parsed * 14.0,
            "%" => (parsed / 100.0) * 14.0,
            _ => parsed
        };
        size = Math.Clamp(px, 6.0, 128.0);
        return true;
    }

    private static bool TryParseTextAlignment(string value, out TextAlignment alignment)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "left":
            case "start":
                alignment = TextAlignment.Left;
                return true;
            case "center":
                alignment = TextAlignment.Center;
                return true;
            case "right":
            case "end":
                alignment = TextAlignment.Right;
                return true;
            case "justify":
                alignment = TextAlignment.Justify;
                return true;
            default:
                alignment = TextAlignment.Left;
                return false;
        }
    }

    private static bool TryParseBrush(string value, out Brush? brush)
    {
        brush = null;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var trimmed = value.Trim();
        if (trimmed.Equals("transparent", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("inherit", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("initial", StringComparison.OrdinalIgnoreCase))
            return false;

        Color color;

        // rgb(r, g, b) or rgba(r, g, b, a)
        var rgba = Regex.Match(
            trimmed,
            @"^rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})(?:\s*,\s*([\d.]+%?))?\s*\)$",
            RegexOptions.IgnoreCase);
        if (rgba.Success)
        {
            if (!TryParseByteChannel(rgba.Groups[1].Value, out var r) ||
                !TryParseByteChannel(rgba.Groups[2].Value, out var g) ||
                !TryParseByteChannel(rgba.Groups[3].Value, out var b))
                return false;

            byte a = 255;
            if (rgba.Groups[4].Success && !TryParseAlpha(rgba.Groups[4].Value, out a))
                return false;
            if (a == 0) return false;

            brush = FreezeBrush(Color.FromArgb(a, r, g, b));
            return true;
        }

        // Modern CSS: rgb(r g b / a) or rgba(r g b / a)
        var modernRgb = Regex.Match(
            trimmed,
            @"^rgba?\(\s*(\d{1,3})\s+(\d{1,3})\s+(\d{1,3})(?:\s*/\s*([\d.]+%?))?\s*\)$",
            RegexOptions.IgnoreCase);
        if (modernRgb.Success)
        {
            if (!TryParseByteChannel(modernRgb.Groups[1].Value, out var r) ||
                !TryParseByteChannel(modernRgb.Groups[2].Value, out var g) ||
                !TryParseByteChannel(modernRgb.Groups[3].Value, out var b))
                return false;

            byte a = 255;
            if (modernRgb.Groups[4].Success && !TryParseAlpha(modernRgb.Groups[4].Value, out a))
                return false;
            if (a == 0) return false;

            brush = FreezeBrush(Color.FromArgb(a, r, g, b));
            return true;
        }

        // CSS #RRGGBBAA -> WPF expects #AARRGGBB
        if (Regex.IsMatch(trimmed, @"^#[0-9a-fA-F]{8}$"))
        {
            var r = Convert.ToByte(trimmed[1..3], 16);
            var g = Convert.ToByte(trimmed[3..5], 16);
            var b = Convert.ToByte(trimmed[5..7], 16);
            var a = Convert.ToByte(trimmed[7..9], 16);
            if (a == 0) return false;

            brush = FreezeBrush(Color.FromArgb(a, r, g, b));
            return true;
        }

        try
        {
            if (ColorConverter.ConvertFromString(trimmed) is not Color parsed)
                return false;
            color = parsed;
        }
        catch (FormatException)
        {
            return false;
        }

        if (color.A == 0) return false;
        brush = FreezeBrush(color);
        return true;
    }

    private static bool TryParseByteChannel(string text, out byte channel)
    {
        channel = 0;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
            return false;
        channel = (byte)Math.Clamp(v, 0, 255);
        return true;
    }

    private static bool TryParseAlpha(string text, out byte alpha)
    {
        alpha = 255;
        if (text.EndsWith('%'))
        {
            if (!double.TryParse(text[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                return false;
            alpha = (byte)Math.Round(Math.Clamp(pct / 100.0, 0.0, 1.0) * 255.0);
            return true;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var ratio))
            return false;
        alpha = (byte)Math.Round(Math.Clamp(ratio, 0.0, 1.0) * 255.0);
        return true;
    }

    private static SolidColorBrush FreezeBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
