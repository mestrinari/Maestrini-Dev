using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using MaestriniDev.Tipografia.Dominio.Catalogo;
using MaestriniDev.Tipografia.Dominio.Contratos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Infraestrutura.Css;

internal sealed class ClassificadorCss : IClassificadorCodigo
{
    public const string CategoriaVariavel = "Variáveis CSS";

    private const string Escape = """\\(?:[0-9a-fA-F]{1,6}(?:\r\n|[ \t\r\n\f])?|[^\r\n\f0-9a-fA-F])""";
    private const string InicioNome = "[A-Za-z_\u0080-\uffff]";
    private const string ParteNome = $"(?:{InicioNome}|[0-9-]|{Escape})";
    private const string Identificador = $"-?(?:{InicioNome}|-|{Escape}){ParteNome}*";
    private const string Numero = """[+-]?(?:[0-9]*\.[0-9]+|[0-9]+)(?:[eE][+-]?[0-9]+)?""";
    private const string StringCss = """(?:"(?:\\(?:\r\n|[\s\S])|[^"\\\r\n\f])*(?:"|\\)?|'(?:\\(?:\r\n|[\s\S])|[^'\\\r\n\f])*(?:'|\\)?)""";
    private static readonly Regex Tokens = new(
        $$"""
        (?<comentario>/\*[\s\S]*?(?:\*/|\z))
        |(?<texto>(?i:url)\([ \t\r\n\f]*(?:{{StringCss}}|(?:{{Escape}}|[^"'\\()\x00-\x20])*)[ \t\r\n\f]*\)?|{{StringCss}})
        |(?<diretiva>@{{Identificador}})
        |(?:\.{{Identificador}}|\#{{ParteNome}}+)
        |(?<variavel>--{{ParteNome}}+)
        |(?<numero>{{Numero}}(?:%|{{Identificador}})?)
        |{{Identificador}}
        |(?<pontuacao>[{}\[\]():;,.+*/%>~=|!&-])
        """,
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking | RegexOptions.IgnorePatternWhitespace);

    public bool DependeDaOpcaoRoslyn => false;

    public IEnumerable<DefinicaoCategoria> CriarCategorias(string linguagem) => CategoriasLexicas.Criar(
        OrigemClassificacao.CssLexico, CategoriaVariavel, CategoriasLexicas.Comentarios,
        CategoriasLexicas.Strings, CategoriasLexicas.PalavrasChave, CategoriasLexicas.Numeros, CategoriasLexicas.Operadores);

    public bool SuportaLinguagem(string linguagem) =>
        string.Equals(linguagem, "CSS", StringComparison.OrdinalIgnoreCase);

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
            var (categoria, regiao) = token switch
            {
                _ when token.Groups["comentario"].Success => (CategoriasLexicas.Comentarios, (RegiaoCodigo?)RegiaoCodigo.Comentario),
                _ when token.Groups["texto"].Success => (CategoriasLexicas.Strings, RegiaoCodigo.TextoLiteral),
                _ when token.Groups["variavel"].Success => (CategoriaVariavel, null),
                _ when token.Groups["diretiva"].Success => (CategoriasLexicas.PalavrasChave, null),
                _ when token.Groups["numero"].Success => (CategoriasLexicas.Numeros, null),
                _ when token.Groups["pontuacao"].Success => (CategoriasLexicas.Operadores, null),
                _ => (null, null)
            };
            if (categoria is not null)
                trechos.Add(new(categoria, intervalo, OrigemClassificacao.CssLexico));
            if (regiao is { } tipo)
                regioes.Add(new(intervalo, tipo));
        }

        return (trechos, regioes);
    }
}
