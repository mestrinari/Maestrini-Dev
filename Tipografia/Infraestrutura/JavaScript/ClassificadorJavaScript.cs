using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using MaestriniDev.Tipografia.Dominio.Catalogo;
using MaestriniDev.Tipografia.Dominio.Contratos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Infraestrutura.JavaScript;

internal sealed partial class ClassificadorJavaScript : IClassificadorCodigo
{
    private static readonly HashSet<string> Linguagens = new(StringComparer.OrdinalIgnoreCase)
    {
        "JS", "JSX", "TS", "TSX", "TYPES.TS", "SCHEMA.TS", "STYLES.TS", "TEST.TS", "SPEC.TS", "CONFIG.TS", "D.TS"
    };
    private static readonly HashSet<string> PalavrasJavaScript = new(
        "async await break case catch class const continue debugger default delete do else export extends false finally for from function get if import in instanceof let new null of return set static super switch this throw true try typeof undefined var void while with yield".Split(' '),
        StringComparer.Ordinal);
    private static readonly HashSet<string> PalavrasTypeScript = new(
        "abstract any as asserts bigint boolean constructor declare enum implements infer interface intrinsic is keyof module namespace never number object override private protected public readonly require satisfies string symbol type unique unknown using accessor".Split(' '),
        StringComparer.Ordinal);

    private const string Digitos = """[0-9](?:_?[0-9])*""";
    private static readonly Regex Tokens = new(
        $$"""
        (?<comentario>\A\#![^\r\n]*|//[^\r\n\u2028\u2029]*|/\*[\s\S]*?(?:\*/|\z))
        |(?<texto>"(?:\\(?:\r\n|[\s\S])|[^"\\\r\n])*(?:"|\\)?|'(?:\\(?:\r\n|[\s\S])|[^'\\\r\n])*(?:'|\\)?)
        |(?<numero>0[xX][0-9a-fA-F](?:_?[0-9a-fA-F])*n?|0[bB][01](?:_?[01])*n?|0[oO][0-7](?:_?[0-7])*n?|{{Digitos}}n|(?:{{Digitos}}(?:\.(?:{{Digitos}})?)?|\.{{Digitos}})(?:[eE][+-]?{{Digitos}})?)
        |(?<nome>[\p{L}\p{Nl}_$][\p{L}\p{Nl}\p{M}\p{Nd}\p{Pc}\u200c\u200d$]*)
        |(?<operador>\?\.|=>|\+\+|--|<<|>>>?|[=+*/%!?&|<>^~:-])
        |\S
        """,
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking | RegexOptions.IgnorePatternWhitespace);

    public bool DependeDaOpcaoRoslyn => false;

    public IEnumerable<DefinicaoCategoria> CriarCategorias(string linguagem)
    {
        foreach (var categoria in CategoriasLexicas.Criar(OrigemClassificacao.JavaScriptLexico,
            CategoriasLexicas.Comentarios, CategoriasLexicas.Strings, CategoriasLexicas.Numeros, CategoriasLexicas.PalavrasChave,
            CategoriasLexicas.Tipos, CategoriasLexicas.Membros, CategoriasLexicas.Operadores))
            yield return categoria;

        if (UsaJsx(linguagem))
            foreach (var categoria in CategoriasLexicas.Criar(OrigemClassificacao.JavaScriptLexico, CategoriaTag, CategoriaAtributo))
                yield return categoria;
    }

    public bool SuportaLinguagem(string linguagem) => Linguagens.Contains(linguagem);

    public (IReadOnlyList<TrechoClassificado> Trechos, IReadOnlyList<RegiaoSintatica> Regioes) Classificar(
        string texto,
        string linguagem,
        PerfilTipografia perfil,
        CancellationToken cancelamento = default)
    {
        if (texto.Length == 0 || !SuportaLinguagem(linguagem))
            return ([], []);

        cancelamento.ThrowIfCancellationRequested();
        var typescript = !linguagem.Equals("JS", StringComparison.OrdinalIgnoreCase)
            && !linguagem.Equals("JSX", StringComparison.OrdinalIgnoreCase);
        var trechos = new List<TrechoClassificado>();
        var regioes = new List<RegiaoSintatica>();
        var jsx = UsaJsx(linguagem)
            ? new LeitorJsx(typescript, trechos, regioes)
            : null;
        var interpolacoes = new Stack<(int Nivel, Contexto Retorno)>();
        var controles = new Stack<bool>();
        var chaves = 0;
        var esperaExpressao = true;
        // Limita releituras quando há várias barras em uma expressão ainda incompleta.
        var orcamentoRegex = texto.Length;
        var anterior = string.Empty;
        var fim = 0;

        while (fim < texto.Length)
        {
            cancelamento.ThrowIfCancellationRequested();
            if (jsx is { Modo: not Contexto.Codigo })
            {
                var contexto = jsx.Modo;
                fim = jsx.Avancar(texto, fim, cancelamento, out var expressaoJsx);
                if (expressaoJsx) interpolacoes.Push((chaves, contexto));
                esperaExpressao = expressaoJsx;
                anterior = string.Empty;
                continue;
            }

            var token = Tokens.Match(texto, fim);
            if (!token.Success) break;
            fim = token.Index + token.Length;
            var valor = token.Value;
            var acessoMembro = anterior is "." or "?.";

            if (token.Groups["comentario"].Success)
            {
                AdicionarRegiao(CategoriasLexicas.Comentarios, RegiaoCodigo.Comentario, token.Index);
                continue;
            }

            if (valor == "<" && esperaExpressao && jsx is not null
                && jsx.TentarAbrir(texto, token.Index, cancelamento, out var fimTag))
            {
                fim = fimTag;
                esperaExpressao = false;
            }
            else if (valor == "}" && interpolacoes.TryPeek(out var interpolacao) && interpolacao.Nivel == chaves)
            {
                interpolacoes.Pop();
                if (interpolacao.Retorno == Contexto.Template)
                    ContinuarTemplate(token.Index);
                else
                    jsx!.Retomar(interpolacao.Retorno);
            }
            else if (valor == "`")
            {
                ContinuarTemplate(token.Index);
            }
            else if (token.Groups["texto"].Success)
            {
                AdicionarRegiao(CategoriasLexicas.Strings, RegiaoCodigo.TextoLiteral, token.Index);
                esperaExpressao = false;
            }
            else if (valor == "/" && esperaExpressao
                && TentarLerRegex(texto, fim, ref orcamentoRegex, cancelamento, out var fimRegex))
            {
                fim = fimRegex;
                AdicionarRegiao(CategoriasLexicas.Strings, RegiaoCodigo.TextoLiteral, token.Index);
                esperaExpressao = false;
            }
            else if (token.Groups["numero"].Success)
            {
                Adicionar(CategoriasLexicas.Numeros, token.Index);
                esperaExpressao = false;
            }
            else if (token.Groups["nome"].Success)
            {
                var palavraChave = !acessoMembro
                    && (PalavrasJavaScript.Contains(valor) || (typescript && PalavrasTypeScript.Contains(valor)));
                if (palavraChave)
                    Adicionar(CategoriasLexicas.PalavrasChave, token.Index);
                else
                {
                    if (char.IsUpper(valor[0]))
                        Adicionar(CategoriasLexicas.Tipos, token.Index);
                    if (acessoMembro || SeguidoPorAberturaDeChamada(texto, fim))
                        Adicionar(CategoriasLexicas.Membros, token.Index, prioridade: 1);
                }

                esperaExpressao = palavraChave && valor is "await" or "case" or "delete" or "else" or "in"
                    or "instanceof" or "new" or "of" or "return" or "throw" or "typeof" or "void" or "yield";
                anterior = !palavraChave && valor is ("if" or "while" or "for" or "with" or "switch" or "catch")
                    ? string.Empty : valor;
                continue;
            }
            else
            {
                if (token.Groups["operador"].Success)
                    Adicionar(CategoriasLexicas.Operadores, token.Index);

                if (valor == "{") chaves++;
                if (valor == "}" && chaves > 0) chaves--;
                if (valor == "(") controles.Push(anterior is "if" or "while" or "for" or "with" or "switch" or "catch");

                esperaExpressao = valor == ")"
                    ? controles.TryPop(out var controle) && controle
                    : valor is not ("." or "?." or "]" or "}" or "++" or "--");
            }

            anterior = valor;
        }

        return (trechos, regioes);

        void Adicionar(string categoria, int inicio, int prioridade = 0) =>
            trechos.Add(new(categoria, IntervaloTexto.PorLimites(inicio, fim), OrigemClassificacao.JavaScriptLexico, prioridade));

        void AdicionarRegiao(string categoria, RegiaoCodigo tipo, int inicio)
        {
            Adicionar(categoria, inicio);
            regioes.Add(new(IntervaloTexto.PorLimites(inicio, fim), tipo));
        }

        void ContinuarTemplate(int inicio)
        {
            fim = LerParteTemplate(texto, fim, cancelamento, out var interpolar);
            AdicionarRegiao(CategoriasLexicas.Strings, RegiaoCodigo.TextoLiteral, inicio);
            if (interpolar) interpolacoes.Push((chaves, Contexto.Template));
            esperaExpressao = interpolar;
        }
    }

    private static bool UsaJsx(string linguagem) =>
        linguagem.Equals("JSX", StringComparison.OrdinalIgnoreCase) || linguagem.Equals("TSX", StringComparison.OrdinalIgnoreCase);

    private static int LerParteTemplate(string texto, int posicao, CancellationToken cancelamento, out bool interpolar)
    {
        interpolar = false;
        for (; posicao < texto.Length; posicao++)
        {
            if ((posicao & 4095) == 0) cancelamento.ThrowIfCancellationRequested();
            var atual = texto[posicao];
            if (atual == '`') return posicao + 1;
            if (atual == '\\' && posicao + 1 < texto.Length)
            {
                posicao++;
                continue;
            }
            if (atual == '$' && posicao + 1 < texto.Length && texto[posicao + 1] == '{')
            {
                interpolar = true;
                return posicao + 2;
            }
        }
        return posicao;
    }

    private static bool TentarLerRegex(string texto, int posicao, ref int orcamento, CancellationToken cancelamento, out int fim)
    {
        var classe = false;
        fim = posicao;
        for (; posicao < texto.Length && orcamento > 0; posicao++, orcamento--)
        {
            if ((posicao & 4095) == 0) cancelamento.ThrowIfCancellationRequested();
            var atual = texto[posicao];
            if (EhQuebraDeLinha(atual)) return false;
            if (atual == '\\')
            {
                if (posicao + 1 == texto.Length || EhQuebraDeLinha(texto[posicao + 1])) return false;
                posicao++;
                continue;
            }
            if (atual == '[') classe = true;
            if (atual == ']') classe = false;
            if (atual != '/' || classe) continue;

            fim = posicao + 1;
            while (fim < texto.Length && char.IsAsciiLetter(texto[fim])) fim++;
            return true;
        }
        return false;
    }

    private static bool EhQuebraDeLinha(char caractere) => caractere is '\r' or '\n' or '\u2028' or '\u2029';

    private static bool SeguidoPorAberturaDeChamada(string texto, int posicao)
    {
        while (posicao < texto.Length && char.IsWhiteSpace(texto[posicao])) posicao++;
        return posicao < texto.Length && texto[posicao] == '(';
    }
}
