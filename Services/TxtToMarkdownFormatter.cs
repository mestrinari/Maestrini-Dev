using System.Text;
using System.Text.RegularExpressions;

namespace MaestriniDev.Services;

/// <summary>
/// Transforms plain text technical reports (both raw copy-pasted text and planned TXT templates)
/// into structured, indented, collapsible GitHub-Flavored Markdown (.md).
/// </summary>
public static class TxtToMarkdownFormatter
{
    private static readonly HashSet<string> KnownCodeLanguages = new(StringComparer.OrdinalIgnoreCase)
    {
        "csharp", "cs", "c#", "sql", "json", "javascript", "js", "jsx",
        "typescript", "ts", "tsx", "html", "xml", "css", "bash", "sh",
        "shell", "powershell", "ps1", "http", "yaml", "yml", "python", "py", "markdown", "md"
    };

    private static readonly HashSet<string> HeaderMetadataKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Endpoint", "Rota", "URL", "URI", "Método", "Metodo", "Data", "Objetivo",
        "Autor", "Responsável", "Responsavel", "Chamado", "Ticket", "Issue",
        "Sistema", "Módulo", "Modulo", "Serviço", "Servico", "Ambiente", "Status",
        "Versão", "Versao", "Branch", "PR", "Cliente", " Contexto"
    };

    private static readonly HashSet<string> SectionMetadataKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Arquivo", "Arquivos", "Classe", "Método", "Metodo", "Endpoint", "Rota",
        "Tabela", "View", "Procedure", "Função", "Funcao", "Namespace", "Projeto", "Pacote"
    };

    private static readonly (string Prefix, string Icon, string Label)[] CalloutPrefixes =
    [
        ("Observação crítica", "⚠️", "Observação crítica"),
        ("Observacao critica", "⚠️", "Observação crítica"),
        ("Observação importante", "⚠️", "Observação importante"),
        ("Observação", "💡", "Observação"),
        ("Observacao", "💡", "Observação"),
        ("Atenção", "⚠️", "Atenção"),
        ("Atencao", "⚠️", "Atenção"),
        ("Importante", "❗", "Importante"),
        ("Alerta", "🚨", "Alerta"),
        ("Resultado", "📌", "Resultado"),
        ("Conclusão", "✅", "Conclusão"),
        ("Conclusao", "✅", "Conclusão"),
        ("Causa raiz", "🔍", "Causa raiz"),
        ("Solução", "🛠️", "Solução"),
        ("Solucao", "🛠️", "Solução"),
        ("Nota", "📝", "Nota"),
        ("Regra", "📏", "Regra")
    ];

    private static readonly Regex NumberedSectionRegex = new(
        @"^(?<num>\d+(?:\.\d+)*)[.)]\s+(?<title>\S.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex BracketSectionRegex = new(
        @"^\[(?<num>\d+(?:\.\d+)*)\]\s+(?<title>\S.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex KeyValueLineRegex = new(
        @"^(?<key>[A-Za-zÀ-ÿ0-9_/-]+(?:\s+[A-Za-zÀ-ÿ0-9_/-]+){0,2})\s*:\s*(?<val>\S.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SqlStartRegex = new(
        @"^(?:SELECT|FROM|WHERE|LEFT\s+JOIN|INNER\s+JOIN|RIGHT\s+JOIN|FULL\s+JOIN|CROSS\s+JOIN|JOIN|GROUP\s+BY|ORDER\s+BY|HAVING|INSERT\s+INTO|UPDATE\s+\w+|DELETE\s+FROM|CREATE\s+TABLE|ALTER\s+TABLE|WITH\s+\w+\s+AS|UNION\s+ALL|VALUES)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex CSharpIndicatorRegex = new(
        @"(?:=>|\.(?:Where|Select|ToList|FirstOrDefault|SingleOrDefault|OrderBy|OrderByDescending|GroupBy|Any|All|Count|Include|AsNoTracking|ToArray|ToDictionary)\s*\(|\b(?:public|private|protected|internal|class|interface|record|struct|var|async|await|return|namespace|using|foreach|switch)\b|//\s*←|//)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private enum BlockKind
    {
        Title,
        HeaderMetadata,
        SectionHeading,
        SubsectionHeading,
        SectionMetadata,
        Callout,
        Code,
        Table,
        BulletList,
        NumberedList,
        Paragraph
    }

    private sealed record DocumentBlock(
        BlockKind Kind,
        string Text = "",
        string SecondaryText = "",
        IReadOnlyList<string>? Lines = null,
        IReadOnlyList<string[]>? TableRows = null);

    public static string FormatToMarkdown(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;

        var rawLines = input
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n')
            .Select(l => l.TrimEnd())
            .ToList();

        var blocks = ParseBlocks(rawLines);
        if (blocks.Count == 0)
            return input.Trim();

        return RenderMarkdown(blocks);
    }

    private static List<DocumentBlock> ParseBlocks(List<string> lines)
    {
        // Step 1: Identify and mark ranges that belong to code blocks (fenced, Copy-marked, or heuristic).
        var lineCount = lines.Count;
        var consumed = new bool[lineCount];
        var codeBlocksByStartLine = new Dictionary<int, (int EndLine, string Language, List<string> CodeLines)>();

        // 1A. Existing fenced code blocks ```lang ... ``` or [csharp] ... [/csharp] or [code:lang] ... [/code]
        for (var i = 0; i < lineCount; i++)
        {
            if (consumed[i]) continue;
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                var lang = NormalizeLanguageTag(trimmed[3..].Trim());
                var codeLines = new List<string>();
                var end = i;
                for (var j = i + 1; j < lineCount; j++)
                {
                    end = j;
                    if (lines[j].Trim().StartsWith("```", StringComparison.Ordinal))
                        break;
                    codeLines.Add(lines[j]);
                }
                if (string.IsNullOrWhiteSpace(lang))
                    lang = InferCodeLanguage(codeLines);
                for (var k = i; k <= end; k++) consumed[k] = true;
                codeBlocksByStartLine[i] = (end, lang, TrimEmptyEdges(codeLines));
                i = end;
                continue;
            }

            var tagMatch = Regex.Match(trimmed, @"^\[(?:code:)?(?<lang>[a-zA-Z0-9#]+)\]$", RegexOptions.IgnoreCase);
            if (tagMatch.Success && KnownCodeLanguages.Contains(tagMatch.Groups["lang"].Value))
            {
                var rawLang = tagMatch.Groups["lang"].Value;
                var lang = NormalizeLanguageTag(rawLang);
                var codeLines = new List<string>();
                var end = i;
                for (var j = i + 1; j < lineCount; j++)
                {
                    end = j;
                    var closeCandidate = lines[j].Trim();
                    if (closeCandidate.Equals("[/code]", StringComparison.OrdinalIgnoreCase) ||
                        closeCandidate.Equals($"[/{rawLang}]", StringComparison.OrdinalIgnoreCase) ||
                        closeCandidate.Equals($"[/{lang}]", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                    codeLines.Add(lines[j]);
                }
                for (var k = i; k <= end; k++) consumed[k] = true;
                codeBlocksByStartLine[i] = (end, lang, TrimEmptyEdges(codeLines));
                i = end;
            }
        }

        // 1B. Copy-marked code blocks (lines followed by "Copy" / "Copiar" and optional language tag like "csharp" or "sql")
        for (var i = 0; i < lineCount; i++)
        {
            if (consumed[i]) continue;
            var trimmed = lines[i].Trim();
            if (!trimmed.Equals("Copy", StringComparison.OrdinalIgnoreCase) &&
                !trimmed.Equals("Copiar", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var endMarkerLine = i;
            var explicitLang = "";
            if (i + 1 < lineCount && !consumed[i + 1])
            {
                var nextTrimmed = lines[i + 1].Trim();
                if (KnownCodeLanguages.Contains(nextTrimmed))
                {
                    explicitLang = NormalizeLanguageTag(nextTrimmed);
                    endMarkerLine = i + 1;
                }
            }

            // Walk backwards skipping blank lines immediately preceding "Copy"
            var codeEnd = i - 1;
            while (codeEnd >= 0 && !consumed[codeEnd] && string.IsNullOrWhiteSpace(lines[codeEnd]))
                codeEnd--;

            if (codeEnd >= 0 && !consumed[codeEnd])
            {
                var codeStart = codeEnd;
                while (codeStart > 0 && !consumed[codeStart - 1])
                {
                    var prevLine = lines[codeStart - 1];
                    if (string.IsNullOrWhiteSpace(prevLine))
                    {
                        // Stop at blank line unless the line before the blank line is clearly part of the same code construct
                        if (codeStart - 2 >= 0 && !consumed[codeStart - 2] && IsStrongCodeLine(lines[codeStart - 2]) && !IsProseOrHeaderLine(lines[codeStart - 2]))
                        {
                            codeStart--;
                            continue;
                        }
                        break;
                    }
                    if (IsProseOrHeaderLine(prevLine))
                        break;
                    codeStart--;
                }

                var extracted = new List<string>();
                for (var k = codeStart; k <= codeEnd; k++)
                    extracted.Add(lines[k]);

                var lang = !string.IsNullOrWhiteSpace(explicitLang)
                    ? explicitLang
                    : InferCodeLanguage(extracted);

                for (var k = codeStart; k <= endMarkerLine; k++)
                    consumed[k] = true;

                codeBlocksByStartLine[codeStart] = (endMarkerLine, lang, TrimEmptyEdges(extracted));
            }
            else
            {
                // Orphan "Copy" marker
                for (var k = i; k <= endMarkerLine; k++)
                    consumed[k] = true;
            }
        }

        // 1C. Heuristic code blocks (SQL queries or C# snippets without a "Copy" marker)
        for (var i = 0; i < lineCount; i++)
        {
            if (consumed[i]) continue;
            if (!IsStrongCodeLine(lines[i]) || IsTableCandidateLine(lines[i])) continue;

            var start = i;
            var end = i;
            var codeLines = new List<string> { lines[i] };

            for (var j = i + 1; j < lineCount && !consumed[j]; j++)
            {
                var candidate = lines[j];
                if (string.IsNullOrWhiteSpace(candidate))
                {
                    if (j + 1 < lineCount && !consumed[j + 1] && IsStrongCodeLine(lines[j + 1]))
                    {
                        codeLines.Add(candidate);
                        end = j;
                        continue;
                    }
                    break;
                }

                if (IsStrongCodeLine(candidate) || IsIndentedCodeContinuation(candidate))
                {
                    codeLines.Add(candidate);
                    end = j;
                }
                else
                {
                    break;
                }
            }

            if (codeLines.Count >= 2 || SqlStartRegex.IsMatch(lines[start].Trim()))
            {
                for (var k = start; k <= end; k++)
                    consumed[k] = true;
                var lang = InferCodeLanguage(codeLines);
                codeBlocksByStartLine[start] = (end, lang, TrimEmptyEdges(codeLines));
                i = end;
            }
        }

        // Step 2: Walk through all lines in sequence and assemble document blocks.
        var result = new List<DocumentBlock>();
        var hasTitle = false;
        var seenFirstSection = false;
        var currentSectionListMode = false;
        var currentSectionQuestionMode = false;

        var idx = 0;
        while (idx < lineCount)
        {
            if (codeBlocksByStartLine.TryGetValue(idx, out var codeBlock))
            {
                result.Add(new DocumentBlock(BlockKind.Code, Text: codeBlock.Language, Lines: NormalizeCodeIndentation(codeBlock.CodeLines)));
                idx = codeBlock.EndLine + 1;
                continue;
            }

            if (consumed[idx] || string.IsNullOrWhiteSpace(lines[idx]))
            {
                idx++;
                continue;
            }

            var line = lines[idx].Trim();

            // Check for Table block (2 or more consecutive lines with same number of columns >= 2 separated by 2+ spaces, tab, or '|')
            if (TryConsumeTableBlock(lines, consumed, codeBlocksByStartLine, idx, out var tableRows, out var nextIdxAfterTable))
            {
                result.Add(new DocumentBlock(BlockKind.Table, TableRows: tableRows));
                idx = nextIdxAfterTable;
                continue;
            }

            // Check for explicit Markdown Heading (#, ##, ###)
            if (line.StartsWith('#'))
            {
                var hashes = line.TakeWhile(c => c == '#').Count();
                var headingText = line[hashes..].Trim();
                if (!hasTitle && hashes == 1)
                {
                    hasTitle = true;
                    result.Add(new DocumentBlock(BlockKind.Title, Text: headingText));
                }
                else if (hashes <= 2)
                {
                    seenFirstSection = true;
                    UpdateSectionModes(headingText, out currentSectionListMode, out currentSectionQuestionMode);
                    result.Add(new DocumentBlock(BlockKind.SectionHeading, Text: FormatInlineTechnicalTerms(headingText)));
                }
                else
                {
                    result.Add(new DocumentBlock(BlockKind.SubsectionHeading, Text: FormatInlineTechnicalTerms(headingText)));
                }
                idx++;
                continue;
            }

            // Check for Numbered Section Heading: "1. Parâmetro listarContrato" or "2.1. Subseção"
            if (TryMatchSectionHeading(line, out var secNum, out var secTitle))
            {
                hasTitle = true;
                seenFirstSection = true;
                var isSub = secNum.Contains('.');
                if (!isSub)
                {
                    UpdateSectionModes(secTitle, out currentSectionListMode, out currentSectionQuestionMode);
                    result.Add(new DocumentBlock(BlockKind.SectionHeading, Text: $"{secNum}. {FormatInlineTechnicalTerms(secTitle)}"));
                }
                else
                {
                    result.Add(new DocumentBlock(BlockKind.SubsectionHeading, Text: $"{secNum}. {FormatInlineTechnicalTerms(secTitle)}"));
                }
                idx++;
                continue;
            }

            // First non-empty line before any section and not a metadata Key:Value is the Document Title
            if (!hasTitle && !seenFirstSection && !IsHeaderMetadataLine(line, out _, out _))
            {
                hasTitle = true;
                result.Add(new DocumentBlock(BlockKind.Title, Text: line));
                idx++;
                continue;
            }

            // Header Metadata lines before the first numbered section (Endpoint:, Data:, Objetivo:, etc.)
            if (!seenFirstSection && IsHeaderMetadataLine(line, out var metaKey, out var metaVal))
            {
                hasTitle = true;
                result.Add(new DocumentBlock(BlockKind.HeaderMetadata, Text: metaKey, SecondaryText: FormatMetadataValue(metaKey, metaVal)));
                idx++;
                continue;
            }

            // Callouts ("Observação crítica: ...", "Resultado: ...", "Atenção: ...", "Importante: ...")
            if (TryMatchCallout(line, out var calloutLabel, out var calloutBody))
            {
                result.Add(new DocumentBlock(BlockKind.Callout, Text: calloutLabel, SecondaryText: FormatInlineTechnicalTerms(calloutBody)));
                idx++;
                continue;
            }

            // Section Metadata ("Arquivo: Api/Controllers/...", "Endpoint: ...", "Tabela: ...")
            if (IsSectionMetadataLine(line, out var secMetaKey, out var secMetaVal))
            {
                result.Add(new DocumentBlock(BlockKind.SectionMetadata, Text: secMetaKey, SecondaryText: FormatMetadataValue(secMetaKey, secMetaVal)));
                idx++;
                continue;
            }

            // Explicit bullet item ("- ...", "* ...", "• ...")
            if (line.StartsWith("- ", StringComparison.Ordinal) ||
                line.StartsWith("* ", StringComparison.Ordinal) ||
                line.StartsWith("• ", StringComparison.Ordinal))
            {
                var itemText = line[2..].Trim();
                result.Add(new DocumentBlock(BlockKind.BulletList, Lines: [FormatInlineTechnicalTerms(itemText)]));
                idx++;
                continue;
            }

            // If we are inside a "Questões / Perguntas / Alinhamento" section, format paragraphs as a numbered list
            if (currentSectionQuestionMode)
            {
                result.Add(new DocumentBlock(BlockKind.NumberedList, Lines: [FormatInlineTechnicalTerms(line)]));
                idx++;
                continue;
            }

            // Check if this paragraph ends with ':' and introduces a list of prose items (like "... A lógica é:")
            if (line.EndsWith(':') && IsFollowedByProseParagraph(lines, consumed, codeBlocksByStartLine, idx))
            {
                result.Add(new DocumentBlock(
                    currentSectionListMode ? BlockKind.BulletList : BlockKind.Paragraph,
                    Text: FormatInlineTechnicalTerms(line),
                    Lines: [FormatInlineTechnicalTerms(line)]));
                currentSectionListMode = true;
                idx++;
                continue;
            }

            if (currentSectionListMode)
            {
                result.Add(new DocumentBlock(BlockKind.BulletList, Lines: [FormatInlineTechnicalTerms(line)]));
                idx++;
                continue;
            }

            result.Add(new DocumentBlock(BlockKind.Paragraph, Text: FormatInlineTechnicalTerms(line)));
            idx++;
        }

        return MergeConsecutiveListBlocks(result);
    }

    private static List<DocumentBlock> MergeConsecutiveListBlocks(List<DocumentBlock> blocks)
    {
        var merged = new List<DocumentBlock>();
        foreach (var block in blocks)
        {
            if (merged.Count > 0 &&
                (block.Kind is BlockKind.BulletList or BlockKind.NumberedList) &&
                merged[^1].Kind == block.Kind &&
                merged[^1].Lines != null &&
                block.Lines != null)
            {
                var combined = merged[^1].Lines!.Concat(block.Lines).ToList();
                merged[^1] = merged[^1] with { Lines = combined };
            }
            else
            {
                merged.Add(block);
            }
        }
        return merged;
    }

    private static string RenderMarkdown(List<DocumentBlock> blocks)
    {
        var sb = new StringBuilder();
        var inSection = false;
        var i = 0;

        while (i < blocks.Count)
        {
            var block = blocks[i];

            switch (block.Kind)
            {
                case BlockKind.Title:
                    if (sb.Length > 0) sb.AppendLine();
                    sb.Append("# ").AppendLine(block.Text);
                    i++;
                    break;

                case BlockKind.HeaderMetadata:
                    sb.AppendLine();
                    sb.AppendLine("> **Metadados**");
                    while (i < blocks.Count && blocks[i].Kind == BlockKind.HeaderMetadata)
                    {
                        sb.Append("> - **").Append(blocks[i].Text).Append(":** ").AppendLine(blocks[i].SecondaryText);
                        i++;
                    }
                    break;

                case BlockKind.SectionHeading:
                    if (sb.Length > 0)
                    {
                        sb.AppendLine();
                        sb.AppendLine("---");
                        sb.AppendLine();
                    }
                    sb.Append("## ").AppendLine(block.Text);
                    inSection = true;
                    i++;
                    break;

                case BlockKind.SubsectionHeading:
                    if (sb.Length > 0) sb.AppendLine();
                    sb.Append("### ").AppendLine(block.Text);
                    inSection = true;
                    i++;
                    break;

                case BlockKind.SectionMetadata:
                    sb.AppendLine();
                    var metaIndent = inSection ? "  " : "";
                    while (i < blocks.Count && blocks[i].Kind == BlockKind.SectionMetadata)
                    {
                        sb.Append(metaIndent)
                          .Append("- **")
                          .Append(blocks[i].Text)
                          .Append(":** ")
                          .AppendLine(blocks[i].SecondaryText);
                        i++;
                    }
                    break;

                case BlockKind.Callout:
                    sb.AppendLine();
                    var calloutIndent = inSection ? "  " : "";
                    sb.Append(calloutIndent)
                      .Append("> **")
                      .Append(block.Text)
                      .Append(":** ")
                      .AppendLine(block.SecondaryText);
                    i++;
                    break;

                case BlockKind.Code:
                    sb.AppendLine();
                    var codeIndent = inSection ? "  " : "";
                    sb.Append(codeIndent).Append("```").AppendLine(block.Text);
                    if (block.Lines != null)
                    {
                        foreach (var codeLine in block.Lines)
                        {
                            if (string.IsNullOrWhiteSpace(codeLine))
                                sb.AppendLine();
                            else
                                sb.Append(codeIndent).AppendLine(codeLine);
                        }
                    }
                    sb.Append(codeIndent).AppendLine("```");
                    i++;
                    break;

                case BlockKind.Table:
                    if (block.TableRows is { Count: > 0 })
                    {
                        sb.AppendLine();
                        var tableIndent = inSection ? "  " : "";
                        RenderAlignedTable(sb, block.TableRows, tableIndent);
                    }
                    i++;
                    break;

                case BlockKind.BulletList:
                    if (block.Lines is { Count: > 0 })
                    {
                        sb.AppendLine();
                        var listIndent = inSection ? "  " : "";
                        foreach (var item in block.Lines)
                        {
                            sb.Append(listIndent).Append("- ").AppendLine(item);
                        }
                    }
                    i++;
                    break;

                case BlockKind.NumberedList:
                    if (block.Lines is { Count: > 0 })
                    {
                        sb.AppendLine();
                        var numIndent = inSection ? "  " : "";
                        for (var n = 0; n < block.Lines.Count; n++)
                        {
                            sb.Append(numIndent).Append(n + 1).Append(". ").AppendLine(block.Lines[n]);
                        }
                    }
                    i++;
                    break;

                case BlockKind.Paragraph:
                default:
                    sb.AppendLine();
                    var paraIndent = inSection ? "  " : "";
                    sb.Append(paraIndent).AppendLine(block.Text);
                    i++;
                    break;
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static void RenderAlignedTable(StringBuilder sb, IReadOnlyList<string[]> rows, string indent)
    {
        var colCount = rows.Max(r => r.Length);
        var formattedRows = rows
            .Select((row, rowIndex) =>
            {
                var cells = new string[colCount];
                for (var c = 0; c < colCount; c++)
                {
                    var raw = c < row.Length ? row[c].Trim() : "";
                    cells[c] = rowIndex == 0 ? raw : FormatTableCell(raw);
                }
                return cells;
            })
            .ToList();

        var colWidths = new int[colCount];
        for (var c = 0; c < colCount; c++)
        {
            colWidths[c] = Math.Max(3, formattedRows.Max(r => r[c].Length));
        }

        // Header row
        WriteTableRow(sb, formattedRows[0], colWidths, indent);

        // Separator row
        sb.Append(indent).Append('|');
        for (var c = 0; c < colCount; c++)
        {
            sb.Append(' ').Append(new string('-', colWidths[c])).Append(" |");
        }
        sb.AppendLine();

        // Data rows
        for (var r = 1; r < formattedRows.Count; r++)
        {
            WriteTableRow(sb, formattedRows[r], colWidths, indent);
        }
    }

    private static void WriteTableRow(StringBuilder sb, string[] row, int[] colWidths, string indent)
    {
        sb.Append(indent).Append('|');
        for (var c = 0; c < colWidths.Length; c++)
        {
            var cell = c < row.Length ? row[c] : "";
            sb.Append(' ').Append(cell.PadRight(colWidths[c])).Append(" |");
        }
        sb.AppendLine();
    }

    private static string FormatTableCell(string cell)
    {
        if (string.IsNullOrWhiteSpace(cell))
            return "";

        // If the entire cell is a file path (e.g. Api/Controllers/ContratoLongoPrazoController.cs), wrap in backticks
        if (Regex.IsMatch(cell, @"^[A-Za-z0-9_.-]+(?:/[A-Za-z0-9_.-]+)+\.[A-Za-z0-9]+$"))
            return $"`{cell}`";

        return FormatInlineTechnicalTerms(cell);
    }

    private static bool TryConsumeTableBlock(
        List<string> lines,
        bool[] consumed,
        Dictionary<int, (int EndLine, string Language, List<string> CodeLines)> codeBlocks,
        int startIndex,
        out List<string[]> rows,
        out int nextIndex)
    {
        rows = [];
        nextIndex = startIndex;

        if (consumed[startIndex] || codeBlocks.ContainsKey(startIndex))
            return false;

        var firstLine = lines[startIndex].Trim();
        if (!TrySplitTableColumns(firstLine, out var firstCols) || firstCols.Length < 2)
            return false;

        var expectedCols = firstCols.Length;
        rows.Add(firstCols);

        var idx = startIndex + 1;
        while (idx < lines.Count && !consumed[idx] && !codeBlocks.ContainsKey(idx))
        {
            var current = lines[idx].Trim();
            if (string.IsNullOrWhiteSpace(current))
                break;

            // Skip markdown separator row if user already pasted "| --- | --- |"
            if (Regex.IsMatch(current, @"^\|?(?:\s*:?-{2,}:?\s*\|)+\s*:?-{2,}:?\s*\|?$"))
            {
                idx++;
                continue;
            }

            if (TrySplitTableColumns(current, out var cols) && cols.Length == expectedCols)
            {
                rows.Add(cols);
                idx++;
            }
            else
            {
                break;
            }
        }

        if (rows.Count >= 2)
        {
            nextIndex = idx;
            return true;
        }

        rows.Clear();
        return false;
    }

    private static bool TrySplitTableColumns(string trimmedLine, out string[] columns)
    {
        columns = [];
        if (string.IsNullOrWhiteSpace(trimmedLine))
            return false;

        // Exclude numbered section headings, callouts, and key:value metadata lines
        if (TryMatchSectionHeading(trimmedLine, out _, out _))
            return false;
        if (IsStrongCodeLine(trimmedLine))
            return false;

        if (trimmedLine.Contains('|'))
        {
            var pipeTrigger = trimmedLine.Trim('|');
            var parts = pipeTrigger.Split('|').Select(p => p.Trim()).ToArray();
            if (parts.Length >= 2 && parts.All(p => p.Length > 0))
            {
                columns = parts;
                return true;
            }
        }

        if (trimmedLine.Contains('\t'))
        {
            var parts = Regex.Split(trimmedLine, @"\t+").Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
            if (parts.Length >= 2)
            {
                columns = parts;
                return true;
            }
        }

        if (Regex.IsMatch(trimmedLine, @"\S\s{2,}\S"))
        {
            var parts = Regex.Split(trimmedLine, @"\s{2,}").Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
            if (parts.Length >= 2)
            {
                columns = parts;
                return true;
            }
        }

        return false;
    }

    private static bool IsTableCandidateLine(string line) =>
        TrySplitTableColumns(line.Trim(), out var cols) && cols.Length >= 2;

    private static bool TryMatchSectionHeading(string trimmedLine, out string number, out string title)
    {
        number = "";
        title = "";

        // Must not be a multi-column table row separated by 2+ spaces or tabs
        if (trimmedLine.Contains('\t') || Regex.IsMatch(trimmedLine, @"\S\s{2,}\S"))
            return false;

        var m = NumberedSectionRegex.Match(trimmedLine);
        if (!m.Success)
            m = BracketSectionRegex.Match(trimmedLine);

        if (!m.Success)
            return false;

        number = m.Groups["num"].Value;
        title = m.Groups["title"].Value.Trim();
        return title.Length > 0;
    }

    private static void UpdateSectionModes(string sectionTitle, out bool listMode, out bool questionMode)
    {
        questionMode = Regex.IsMatch(
            sectionTitle,
            @"\b(?:Questões|Questoes|Perguntas|Dúvidas|Duvidas|Alinhamento|Pendências|Pendencias)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        listMode = !questionMode && Regex.IsMatch(
            sectionTitle,
            @"\b(?:Comportamento|Observações|Observacoes|Pontos|Checklist|Itens|Regras\s+gerais| impactos)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool IsHeaderMetadataLine(string trimmedLine, out string key, out string value)
    {
        key = "";
        value = "";
        var m = KeyValueLineRegex.Match(trimmedLine);
        if (!m.Success) return false;

        var candidateKey = m.Groups["key"].Value.Trim();
        if (!HeaderMetadataKeys.Contains(candidateKey))
            return false;

        key = candidateKey;
        value = m.Groups["val"].Value.Trim();
        return true;
    }

    private static bool IsSectionMetadataLine(string trimmedLine, out string key, out string value)
    {
        key = "";
        value = "";
        var m = KeyValueLineRegex.Match(trimmedLine);
        if (!m.Success) return false;

        var candidateKey = m.Groups["key"].Value.Trim();
        if (!SectionMetadataKeys.Contains(candidateKey))
            return false;

        key = candidateKey;
        value = m.Groups["val"].Value.Trim();
        return true;
    }

    private static bool TryMatchCallout(string trimmedLine, out string labelWithIcon, out string body)
    {
        labelWithIcon = "";
        body = "";

        foreach (var (prefix, icon, canonicalLabel) in CalloutPrefixes)
        {
            if (trimmedLine.StartsWith(prefix + ":", StringComparison.OrdinalIgnoreCase))
            {
                var remainder = trimmedLine[(prefix.Length + 1)..].Trim();
                // E.g. "Resultado da query:" has no ':' after "Resultado" so it won't match here,
                // and "Resultado: 0 linhas..." has non-empty remainder so it matches!
                if (!string.IsNullOrWhiteSpace(remainder))
                {
                    labelWithIcon = $"{icon} {canonicalLabel}";
                    body = remainder;
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsFollowedByProseParagraph(
        List<string> lines,
        bool[] consumed,
        Dictionary<int, (int EndLine, string Language, List<string> CodeLines)> codeBlocks,
        int currentIndex)
    {
        for (var j = currentIndex + 1; j < lines.Count; j++)
        {
            if (codeBlocks.ContainsKey(j))
                return false;
            if (consumed[j] || string.IsNullOrWhiteSpace(lines[j]))
                continue;

            var nextTrimmed = lines[j].Trim();
            if (TrySplitTableColumns(nextTrimmed, out _))
                return false;
            if (TryMatchSectionHeading(nextTrimmed, out _, out _))
                return false;
            if (IsStrongCodeLine(nextTrimmed))
                return false;

            return true;
        }
        return false;
    }

    private static bool IsStrongCodeLine(string line)
    {
        var trimmed = line.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return false;

        // Avoid treating normal prose with ':' or arrows as code
        if (TryMatchCallout(trimmed, out _, out _) ||
            IsHeaderMetadataLine(trimmed, out _, out _) ||
            IsSectionMetadataLine(trimmed, out _, out _) ||
            TryMatchSectionHeading(trimmed, out _, out _))
        {
            return false;
        }

        if (SqlStartRegex.IsMatch(trimmed))
            return true;

        if (trimmed.StartsWith("_ =>", StringComparison.Ordinal) ||
            trimmed.StartsWith(".Where(", StringComparison.Ordinal) ||
            trimmed.StartsWith(".Select(", StringComparison.Ordinal) ||
            trimmed.StartsWith(".ToList(", StringComparison.Ordinal) ||
            trimmed.StartsWith(".OrderBy", StringComparison.Ordinal) ||
            trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        if (CSharpIndicatorRegex.IsMatch(trimmed) &&
            (trimmed.Contains("=>", StringComparison.Ordinal) ||
             trimmed.Contains(".Where(", StringComparison.Ordinal) ||
             trimmed.Contains(".ToList()", StringComparison.Ordinal) ||
             trimmed.EndsWith(';') ||
             trimmed.EndsWith('{') ||
             trimmed.EndsWith('}')))
        {
            return true;
        }

        return false;
    }

    private static bool IsIndentedCodeContinuation(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        var leadingSpaces = line.TakeWhile(c => c is ' ' or '\t').Count();
        var trimmed = line.Trim();
        return leadingSpaces >= 2 &&
               (trimmed == "..." ||
                trimmed.StartsWith('.') ||
                trimmed.StartsWith("//", StringComparison.Ordinal) ||
                CSharpIndicatorRegex.IsMatch(trimmed) ||
                SqlStartRegex.IsMatch(trimmed));
    }

    private static bool IsProseOrHeaderLine(string line)
    {
        var trimmed = line.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return false;
        if (TryMatchSectionHeading(trimmed, out _, out _)) return true;
        if (IsHeaderMetadataLine(trimmed, out _, out _)) return true;
        if (IsSectionMetadataLine(trimmed, out _, out _)) return true;
        if (TryMatchCallout(trimmed, out _, out _)) return true;
        if (trimmed.EndsWith(':') && !trimmed.Contains("=>", StringComparison.Ordinal) && !SqlStartRegex.IsMatch(trimmed))
            return true;
        return false;
    }

    private static string InferCodeLanguage(IReadOnlyList<string> codeLines)
    {
        var joined = string.Join("\n", codeLines);
        if (codeLines.Any(l => SqlStartRegex.IsMatch(l.Trim())))
            return "sql";
        if (joined.TrimStart().StartsWith('{') && joined.TrimEnd().EndsWith('}') && joined.Contains("\":"))
            return "json";
        if (codeLines.Any(l => CSharpIndicatorRegex.IsMatch(l)))
            return "csharp";
        return "text";
    }

    private static string NormalizeLanguageTag(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        return raw.Trim().ToLowerInvariant() switch
        {
            "cs" or "c#" or "csharp" => "csharp",
            "sql" => "sql",
            "js" or "javascript" => "javascript",
            "ts" or "typescript" => "typescript",
            "json" => "json",
            "py" or "python" => "python",
            "sh" or "bash" or "shell" => "bash",
            "yml" or "yaml" => "yaml",
            var other => other
        };
    }

    private static List<string> TrimEmptyEdges(List<string> lines)
    {
        var start = 0;
        var end = lines.Count - 1;
        while (start <= end && string.IsNullOrWhiteSpace(lines[start])) start++;
        while (end >= start && string.IsNullOrWhiteSpace(lines[end])) end--;
        if (start > end) return [];
        return lines.GetRange(start, end - start + 1);
    }

    private static List<string> NormalizeCodeIndentation(List<string> codeLines)
    {
        if (codeLines.Count == 0) return [];
        var nonEmpty = codeLines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        if (nonEmpty.Count == 0) return [];

        var minIndent = nonEmpty.Min(l => l.TakeWhile(c => c == ' ').Count());
        return codeLines
            .Select(l => string.IsNullOrWhiteSpace(l) ? "" : (minIndent > 0 && l.Length >= minIndent ? l[minIndent..] : l))
            .ToList();
    }

    private static string FormatMetadataValue(string key, string value)
    {
        var trimmed = value.Trim();
        if (trimmed.StartsWith('`') && trimmed.EndsWith('`'))
            return trimmed;

        if (key.Equals("Arquivo", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Endpoint", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Rota", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Data", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Classe", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Tabela", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Branch", StringComparison.OrdinalIgnoreCase))
        {
            return $"`{trimmed}`";
        }

        return FormatInlineTechnicalTerms(trimmed);
    }

    /// <summary>
    /// Wraps inline code identifiers (endpoints, file paths, member accesses, comparisons, array notations, PascalCase/camelCase identifiers)
    /// in Markdown backticks if not already wrapped.
    /// </summary>
    private static string FormatInlineTechnicalTerms(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return text;

        var result = text;

        // 1. Compound boolean / comparison code expressions in prose:
        // e.g. "x.Caracteristicas != null && x.Caracteristicas.Id > 0", "contratoRef.Caracteristicas != null",
        // "Caracteristicas.Id > 0", "FimVigencia < hoje", "FimVigencia = 2026-02-28", "variacoes: []", "default _"
        result = ReplaceOutsideBackticks(
            result,
            new Regex(@"(?<!\w)(?:[A-Za-z_][A-Za-z0-9_.]*\s*(?:!=|==|<=|>=|<|>|=)\s*[A-Za-z0-9_.-]+(?:\s*(?:&&|\|\|)\s*[A-Za-z_][A-Za-z0-9_.]*\s*(?:!=|==|<=|>=|<|>|=)\s*[A-Za-z0-9_.-]+)*|variacoes:\s*\[\]|default\s+_)(?!\w)"),
            m => $"`{m.Value}`");

        // 2. Relative file paths e.g. Api/Controllers/ContratoLongoPrazoController.cs
        result = ReplaceOutsideBackticks(
            result,
            new Regex(@"(?<![\w/])[A-Za-z0-9_.-]+(?:/[A-Za-z0-9_.-]+)+\.[A-Za-z0-9]+(?!\w)"),
            m => $"`{m.Value}`");

        // 3. Query / parameter assignments like listarContrato=1
        result = ReplaceOutsideBackticks(
            result,
            new Regex(@"(?<!\w)[a-z][A-Za-z0-9_]*=[A-Za-z0-9_.-]+(?!\w)"),
            m => $"`{m.Value}`");

        // 4. Array notation or dotted property access e.g. variacoes[], contratoRef.Variacoes
        result = ReplaceOutsideBackticks(
            result,
            new Regex(@"(?<!\w)(?:[A-Za-z_][A-Za-z0-9_]*\[\]|[a-z][A-Za-z0-9_]*\.[A-Z][A-Za-z0-9_.]*)(?!\w)"),
            m => $"`{m.Value}`");

        // 5. camelCase or MultiHump PascalCase code identifiers (e.g. listarContrato, variacaoListContrato, PeriodoVigenciaContratoEnum, ContratoNew, VariacoesContrato)
        result = ReplaceOutsideBackticks(
            result,
            new Regex(@"(?<![\w/.])(?:[a-z]+[A-Z][A-Za-z0-9]*|[A-Z][a-z0-9]+(?:[A-Z][a-z0-9]+)+)(?![\w/.])"),
            m =>
            {
                if (m.Value is "AutoMapper" or "GitHub" or "JavaScript" or "TypeScript")
                    return m.Value;
                return $"`{m.Value}`";
            });

        return result;
    }

    private static string ReplaceOutsideBackticks(string input, Regex pattern, MatchEvaluator evaluator)
    {
        if (!input.Contains('`'))
            return pattern.Replace(input, evaluator);

        var sb = new StringBuilder(input.Length + 16);
        var inBackticks = false;
        var segmentStart = 0;

        for (var i = 0; i < input.Length; i++)
        {
            if (input[i] == '`')
            {
                var segment = input[segmentStart..i];
                sb.Append(inBackticks ? segment : pattern.Replace(segment, evaluator));
                sb.Append('`');
                inBackticks = !inBackticks;
                segmentStart = i + 1;
            }
        }

        if (segmentStart < input.Length)
        {
            var tail = input[segmentStart..];
            sb.Append(inBackticks ? tail : pattern.Replace(tail, evaluator));
        }

        return sb.ToString();
    }
}
