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
            return string.Join(Environment.NewLine, text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(line => line.TrimEnd().Replace("\t", new string(' ', indent))));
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
}
