using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MaestriniDev.Services;

public static class NoteFormatter
{
    public static async Task<string> FormatAsync(string text, string language, int indent, CancellationToken cancellation)
    {
        language = NoteLanguages.Get(language).Id;
        indent = Math.Clamp(indent, 1, 16);
        if (language == "JSON")
        {
            using var json = System.Text.Json.JsonDocument.Parse(text);
        }
        if (language == "TXT")
            return FormatTxtTables(text);
        if (language == "CS")
            return await Task.Run(() =>
            {
                var tree = CSharpSyntaxTree.ParseText(text, cancellationToken: cancellation);
                var error = tree.GetDiagnostics(cancellation).FirstOrDefault(item => item.Severity == DiagnosticSeverity.Error);
                if (error != null) throw new InvalidOperationException(error.ToString());
                return tree.GetRoot(cancellation).NormalizeWhitespace(new string(' ', indent), Environment.NewLine).ToFullString();
            }, cancellation);
        if (language == "C#LogTOJSON")
            return await Task.Run(() => CSharpLogFormatter.FormatToCSharp(text), cancellation);
        if (language == "TXTToMarkdown")
            return await Task.Run(() => TxtToMarkdownFormatter.FormatToMarkdown(text), cancellation);

        var script = Path.Combine(AppContext.BaseDirectory, "Tools", "Formatter", "format.mjs");
        if (!File.Exists(script)) throw new FileNotFoundException("Formatador não encontrado. Recompile o aplicativo.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var start = new ProcessStartInfo("node")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add(script);
        start.ArgumentList.Add(language);
        start.ArgumentList.Add(indent.ToString());
        using var process = new Process { StartInfo = start };
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException("Instale Node.js e disponibilize node no PATH para formatar JSON, JavaScript, TypeScript, CSS e Markdown."); }
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.StandardInput.WriteAsync(text.AsMemory(), timeout.Token);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // O processo pode ter encerrado com erro antes de consumir toda a entrada.
            }
            await process.WaitForExitAsync(timeout.Token);
            var formatted = await output;
            var message = await errors;
            if (process.ExitCode != 0) throw new InvalidOperationException(message.Trim());
            return formatted;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException("A formatação excedeu 30 segundos. O texto original foi preservado.");
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
        }
    }

    public static string FormatTxtTables(string text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var result = new List<string>(lines.Length);
        int i = 0;
        while (i < lines.Length)
        {
            if (!lines[i].Contains('\t'))
            {
                result.Add(lines[i]);
                i++;
                continue;
            }

            int start = i;
            while (i < lines.Length && lines[i].Contains('\t'))
                i++;

            var rows = new List<string[]>(i - start);
            int maxCols = 0;
            for (int r = start; r < i; r++)
            {
                var cols = lines[r].Split('\t');
                for (int c = 0; c < cols.Length; c++)
                    cols[c] = cols[c].TrimEnd();
                if (cols.Length > maxCols) maxCols = cols.Length;
                rows.Add(cols);
            }

            var widths = new int[maxCols];
            foreach (var row in rows)
            {
                for (int c = 0; c < row.Length - 1; c++)
                {
                    if (row[c].Length > widths[c])
                        widths[c] = row[c].Length;
                }
            }

            var sb = new StringBuilder();
            foreach (var row in rows)
            {
                sb.Clear();
                for (int c = 0; c < row.Length; c++)
                {
                    if (c < row.Length - 1)
                        sb.Append(row[c].PadRight(widths[c] + 2));
                    else
                        sb.Append(row[c]);
                }
                result.Add(sb.ToString().TrimEnd());
            }
        }

        return string.Join(Environment.NewLine, result);
    }

    public static string CleanTxt(string text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        var tableFormatted = FormatTxtTables(text);
        var lines = tableFormatted.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var result = new List<string>(lines.Length);
        bool previousBlank = false;

        foreach (var raw in lines)
        {
            var trimmedEnd = raw.TrimEnd();
            if (trimmedEnd.Length == 0)
            {
                if (!previousBlank)
                {
                    result.Add(string.Empty);
                    previousBlank = true;
                }
                continue;
            }

            previousBlank = false;
            var indentLen = 0;
            while (indentLen < trimmedEnd.Length && (trimmedEnd[indentLen] == ' ' || trimmedEnd[indentLen] == '\t'))
                indentLen++;

            var body = trimmedEnd[indentLen..];
            if (body.StartsWith("• ", StringComparison.Ordinal) ||
                body.StartsWith("– ", StringComparison.Ordinal) ||
                body.StartsWith("— ", StringComparison.Ordinal))
            {
                trimmedEnd = string.Concat(trimmedEnd.AsSpan(0, indentLen), "- ", body.AsSpan(2));
            }

            result.Add(trimmedEnd);
        }

        return string.Join(Environment.NewLine, result);
    }
}
