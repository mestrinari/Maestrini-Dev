using System.Threading;
using HtmlAgilityPack;
using Markdig;

namespace MaestriniDev.Tipografia.Infraestrutura.Markdown;

internal static class PreparadorLeituraMarkdown
{
    internal static HtmlDocument Preparar(string texto, CancellationToken cancelamento)
    {
        cancelamento.ThrowIfCancellationRequested();
        var html = Markdig.Markdown.ToHtml(texto, ClassificadorMarkdown.Pipeline);
        cancelamento.ThrowIfCancellationRequested();

        var documento = new HtmlDocument { OptionMaxNestedChildNodes = 128 };
        documento.LoadHtml(html);
        cancelamento.ThrowIfCancellationRequested();
        return documento;
    }
}
