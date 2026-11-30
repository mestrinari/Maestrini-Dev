using System;
using System.Collections.Generic;
using System.Threading;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MaestriniDev.Tipografia.Dominio.Catalogo;
using MaestriniDev.Tipografia.Dominio.Contratos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Infraestrutura.Markdown;

internal sealed class ClassificadorMarkdown : IClassificadorCodigo
{
    public const string CategoriaCabecalho = "Cabeçalhos Markdown";
    public const string CategoriaLink = "Links Markdown";
    public const string CategoriaCodigo = "Código Markdown";

    internal static MarkdownPipeline Pipeline { get; } = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UsePipeTables()
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
        .UsePreciseSourceLocation()
        .Build();

    public bool IdentificaRegioesSintaticas => false;
    public bool DependeDaOpcaoRoslyn => false;

    public IEnumerable<DefinicaoCategoria> CriarCategorias(string linguagem) => CategoriasLexicas.Criar(
        OrigemClassificacao.MarkdownSintatico, CategoriaCabecalho, CategoriaLink, CategoriaCodigo);

    public bool SuportaLinguagem(string linguagem) =>
        string.Equals(linguagem, "Markdown", StringComparison.OrdinalIgnoreCase)
        || string.Equals(linguagem, "TXTToMarkdown", StringComparison.OrdinalIgnoreCase)
        || string.Equals(linguagem, ".md", StringComparison.OrdinalIgnoreCase);

    public (IReadOnlyList<TrechoClassificado> Trechos, IReadOnlyList<RegiaoSintatica> Regioes) Classificar(
        string texto,
        string linguagem,
        PerfilTipografia perfil,
        CancellationToken cancelamento = default)
    {
        if (texto.Length == 0 || !SuportaLinguagem(linguagem))
            return ([], []);

        cancelamento.ThrowIfCancellationRequested();
        var documento = Markdig.Markdown.Parse(texto, Pipeline);
        cancelamento.ThrowIfCancellationRequested();
        var trechos = new List<TrechoClassificado>();

        foreach (var elemento in documento.Descendants())
        {
            cancelamento.ThrowIfCancellationRequested();
            var (categoria, prioridade) = elemento switch
            {
                HeadingBlock => (CategoriaCabecalho, 0),
                LinkInline => (CategoriaLink, 1),
                CodeInline or CodeBlock => (CategoriaCodigo, 2),
                _ => (null, 0)
            };
            if (categoria is null)
                continue;

            var posicao = elemento.Span;
            var fim = posicao.End;
            // Sem a cerca de fechamento, o span do Markdig pode terminar na abertura.
            if (elemento is CodeBlock bloco && bloco.Lines.Count > 0)
                fim = Math.Max(fim, bloco.Lines.Lines[bloco.Lines.Count - 1].Slice.End);

            if (posicao.Start >= 0 && fim < texto.Length && posicao.Start <= fim)
            {
                trechos.Add(new TrechoClassificado(categoria,
                    IntervaloTexto.PorLimites(posicao.Start, fim + 1),
                    OrigemClassificacao.MarkdownSintatico, prioridade));
            }
        }

        return (trechos, []);
    }
}
