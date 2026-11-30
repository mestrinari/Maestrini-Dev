using System;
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

    internal static string? ObterDestinoInterno(HtmlNode origem)
    {
        if (origem.Name != "a") return null;
        var href = HtmlEntity.DeEntitize(origem.GetAttributeValue("href", string.Empty));
        if (href.Length <= 1 || href[0] != '#') return null;

        var id = Uri.UnescapeDataString(href[1..]);
        var destino = origem.OwnerDocument.GetElementbyId(id);
        if (destino?.Name is not ("h1" or "h2" or "h3" or "h4" or "h5" or "h6")
            || destino.GetAttributeValue("id", string.Empty) != id
            || string.IsNullOrWhiteSpace(HtmlEntity.DeEntitize(destino.InnerText)))
            return null;

        return id;
    }
}
