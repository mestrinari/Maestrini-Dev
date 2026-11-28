using System;
using System.Collections.Generic;
using System.Linq;

namespace MaestriniDev.Services;

public sealed class ClipboardCacheItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Texto { get; set; } = string.Empty;
    public string? Apelido { get; set; }
    public string Origem { get; set; } = "Copiar";
    public bool Fixado { get; set; }
    public int Ordem { get; set; }
    public DateTime CapturadoEm { get; set; } = DateTime.Now;

    public string PreviewTexto
    {
        get
        {
            var limpo = (Texto ?? string.Empty)
                .Replace("\r\n", " ↵ ")
                .Replace("\n", " ↵ ")
                .Replace("\t", " ")
                .Trim();

            return limpo.Length <= 110 ? limpo : limpo[..110] + "...";
        }
    }

    public ClipboardCacheItem Clonar() => new()
    {
        Id = Id,
        Texto = Texto,
        Apelido = Apelido,
        Origem = Origem,
        Fixado = Fixado,
        Ordem = Ordem,
        CapturadoEm = CapturadoEm
    };
}

public sealed class ClipboardSavePack
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Nome { get; set; } = string.Empty;
    public string Descricao { get; set; } = string.Empty;
    public DateTime CriadoEm { get; set; } = DateTime.Now;
    public DateTime AtualizadoEm { get; set; } = DateTime.Now;
    public List<ClipboardCacheItem> Itens { get; set; } = new();

    public string ResumoItens
    {
        get
        {
            if (Itens.Count == 0)
                return "Vazio";

            var primeiros = Itens.Take(3).Select(i =>
                string.IsNullOrWhiteSpace(i.Apelido) ? i.PreviewTexto : i.Apelido);
            var sufixo = Itens.Count > 3 ? $" (+{Itens.Count - 3})" : string.Empty;
            return string.Join(" · ", primeiros) + sufixo;
        }
    }

    public ClipboardSavePack Clonar() => new()
    {
        Id = Id,
        Nome = Nome,
        Descricao = Descricao,
        CriadoEm = CriadoEm,
        AtualizadoEm = AtualizadoEm,
        Itens = Itens.Select(i => i.Clonar()).ToList()
    };
}

