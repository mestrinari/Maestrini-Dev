using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using MaestriniDev.Tipografia.Dominio.Catalogo;
using MaestriniDev.Tipografia.Dominio.Contratos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Infraestrutura.Json;

internal sealed class ClassificadorJson : IClassificadorCodigo
{
    public const string CategoriaPropriedade = "Propriedades JSON";
    public const string CategoriaTexto = CategoriasLexicas.Strings;
    public const string CategoriaComentario = CategoriasLexicas.Comentarios;

    private const RegexOptions Opcoes = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private static readonly Regex Tokens = new(
        """(?<texto>"(?:\\[^\r\n]|[^"\\\r\n])*(?:(?<fechamento>")|\\)?)|(?<comentario>//[^\r\n]*|/\*[\s\S]*?(?:\*/|\z))|(?<palavra>[\p{L}\p{M}\p{Nd}_+.\-]+)|[{}\[\]:,]""",
        Opcoes);
    private static readonly Regex Numero = new(
        """\A-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+\-]?[0-9]+)?\z""",
        Opcoes);

    public bool DependeDaOpcaoRoslyn => false;

    public IEnumerable<DefinicaoCategoria> CriarCategorias(string linguagem) => CategoriasLexicas.Criar(
        OrigemClassificacao.JsonLexico, CategoriaPropriedade, CategoriaTexto, CategoriaComentario,
        CategoriasLexicas.PalavrasChave, CategoriasLexicas.Numeros, CategoriasLexicas.Operadores);

    public bool SuportaLinguagem(string linguagem) =>
        string.Equals(linguagem, "JSON", StringComparison.OrdinalIgnoreCase);

    public (IReadOnlyList<TrechoClassificado> Trechos, IReadOnlyList<RegiaoSintatica> Regioes) Classificar(
        string texto,
        string linguagem,
        PerfilTipografia perfil,
        CancellationToken cancelamento = default)
    {
        if (texto.Length == 0 || !SuportaLinguagem(linguagem))
            return ([], []);

        cancelamento.ThrowIfCancellationRequested();
        var trechos = new List<TrechoClassificado>();
        var regioes = new List<RegiaoSintatica>();
        for (var token = Tokens.Match(texto); token.Success; token = token.NextMatch())
        {
            cancelamento.ThrowIfCancellationRequested();
            var intervalo = new IntervaloTexto(token.Index, token.Length);
            if (token.Groups["texto"].Success)
            {
                regioes.Add(new(intervalo, RegiaoCodigo.TextoLiteral));
                trechos.Add(new(CategoriaTexto, intervalo, OrigemClassificacao.JsonLexico));
                if (token.Groups["fechamento"].Success && SeguidoPorDoisPontos(texto, intervalo.Fim))
                    trechos.Add(new(CategoriaPropriedade, intervalo, OrigemClassificacao.JsonLexico, Prioridade: 1));
            }
            else if (token.Groups["comentario"].Success)
            {
                regioes.Add(new(intervalo, RegiaoCodigo.Comentario));
                trechos.Add(new(CategoriaComentario, intervalo, OrigemClassificacao.JsonLexico));
            }
            else if (token.Groups["palavra"].Success)
            {
                var palavra = texto.AsSpan(intervalo.Inicio, intervalo.Comprimento);
                if (palavra is "true" or "false" or "null")
                    trechos.Add(new(CategoriasLexicas.PalavrasChave, intervalo, OrigemClassificacao.JsonLexico));
                else if (Numero.IsMatch(palavra))
                    trechos.Add(new(CategoriasLexicas.Numeros, intervalo, OrigemClassificacao.JsonLexico));
            }
            else
            {
                trechos.Add(new(CategoriasLexicas.Operadores, intervalo, OrigemClassificacao.JsonLexico));
            }
        }

        return (trechos, regioes);
    }

    private static bool SeguidoPorDoisPontos(string texto, int posicao)
    {
        while (posicao < texto.Length && texto[posicao] is ' ' or '\t' or '\r' or '\n')
            posicao++;

        return posicao < texto.Length && texto[posicao] == ':';
    }
}
