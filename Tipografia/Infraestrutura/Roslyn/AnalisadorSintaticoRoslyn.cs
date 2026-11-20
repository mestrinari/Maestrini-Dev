using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MaestriniDev.Tipografia.Dominio.Contratos;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Infraestrutura.Roslyn;

/// <summary>
/// Implementação de <see cref="IAnalisadorSintatico"/> baseada na árvore sintática do Roslyn.
/// Extrai todos os <see cref="ElementoSintaticoCSharp"/> e as <see cref="RegiaoSintatica"/>
/// reais (comentários e strings, inclusive multilinha) sem aplicar formatação visual.
/// </summary>
public sealed class AnalisadorSintaticoRoslyn : IAnalisadorSintatico
{
    private static readonly CSharpParseOptions OpcoesAnalise = CSharpParseOptions.Default
        .WithLanguageVersion(LanguageVersion.Preview)
        .WithDocumentationMode(DocumentationMode.Parse);

    private static readonly HashSet<string> LinguagensCSharp = new(StringComparer.OrdinalIgnoreCase)
    {
        "CS", "C#", ".cs", "CSharp", "C#LogTOJSON"
    };

    private static readonly HashSet<SyntaxKind> PalavrasControleFluxo =
    [
        SyntaxKind.IfKeyword, SyntaxKind.ElseKeyword, SyntaxKind.SwitchKeyword,
        SyntaxKind.CaseKeyword, SyntaxKind.ForKeyword, SyntaxKind.ForEachKeyword,
        SyntaxKind.WhileKeyword, SyntaxKind.DoKeyword, SyntaxKind.BreakKeyword,
        SyntaxKind.ContinueKeyword, SyntaxKind.ReturnKeyword, SyntaxKind.YieldKeyword,
        SyntaxKind.TryKeyword, SyntaxKind.CatchKeyword, SyntaxKind.FinallyKeyword,
        SyntaxKind.ThrowKeyword, SyntaxKind.AwaitKeyword, SyntaxKind.GotoKeyword,
        SyntaxKind.WhenKeyword
    ];

    private static readonly HashSet<SyntaxKind> TiposPrimitivos =
    [
        SyntaxKind.BoolKeyword, SyntaxKind.ByteKeyword, SyntaxKind.SByteKeyword,
        SyntaxKind.ShortKeyword, SyntaxKind.UShortKeyword, SyntaxKind.IntKeyword,
        SyntaxKind.UIntKeyword, SyntaxKind.LongKeyword, SyntaxKind.ULongKeyword,
        SyntaxKind.FloatKeyword, SyntaxKind.DoubleKeyword, SyntaxKind.DecimalKeyword,
        SyntaxKind.CharKeyword, SyntaxKind.StringKeyword, SyntaxKind.ObjectKeyword,
        SyntaxKind.VoidKeyword
    ];

    private static readonly HashSet<SyntaxKind> LiteraisPalavraChave =
    [
        SyntaxKind.TrueKeyword, SyntaxKind.FalseKeyword,
        SyntaxKind.NullKeyword, SyntaxKind.DefaultKeyword
    ];

    private static readonly HashSet<SyntaxKind> DelimitadoresPontuacao =
    [
        SyntaxKind.OpenBraceToken, SyntaxKind.CloseBraceToken,
        SyntaxKind.OpenParenToken, SyntaxKind.CloseParenToken,
        SyntaxKind.OpenBracketToken, SyntaxKind.CloseBracketToken,
        SyntaxKind.SemicolonToken, SyntaxKind.CommaToken,
        SyntaxKind.DotToken, SyntaxKind.ColonToken
    ];

    public bool SuportaLinguagem(string linguagem) =>
        !string.IsNullOrWhiteSpace(linguagem) && LinguagensCSharp.Contains(linguagem.Trim());

    public SaidaAnaliseSintatica Analisar(
        string texto,
        string linguagem,
        CancellationToken cancelamento = default)
    {
        if (string.IsNullOrEmpty(texto) || !SuportaLinguagem(linguagem) || cancelamento.IsCancellationRequested)
            return SaidaAnaliseSintatica.Vazia;

        var arvore = CSharpSyntaxTree.ParseText(texto, OpcoesAnalise);
        if (cancelamento.IsCancellationRequested)
            return SaidaAnaliseSintatica.Vazia;

        var raiz = arvore.GetRoot();

        var elementos = new List<ElementoEncontrado>(Math.Max(32, texto.Length / 8));
        var regioes = new List<RegiaoSintatica>();

        ExtrairTrivia(raiz, texto, elementos, regioes, cancelamento);
        if (cancelamento.IsCancellationRequested)
            return SaidaAnaliseSintatica.Vazia;

        ExtrairTokens(raiz, elementos, regioes, cancelamento);
        if (cancelamento.IsCancellationRequested)
            return SaidaAnaliseSintatica.Vazia;

        return new SaidaAnaliseSintatica(elementos, regioes);
    }

    private static void ExtrairTrivia(
        SyntaxNode raiz,
        string texto,
        List<ElementoEncontrado> elementos,
        List<RegiaoSintatica> regioes,
        CancellationToken cancelamento)
    {
        foreach (var trivia in raiz.DescendantTrivia(descendIntoTrivia: false))
        {
            if (cancelamento.IsCancellationRequested)
                return;

            if (trivia.FullSpan.Length == 0)
                continue;

            var intervalo = new IntervaloTexto(trivia.Span.Start, trivia.Span.Length);
            var tipo = trivia.Kind();

            if (tipo == SyntaxKind.SingleLineCommentTrivia)
            {
                elementos.Add(new ElementoEncontrado(ElementoSintaticoCSharp.ComentarioLinha, intervalo));
                regioes.Add(new RegiaoSintatica(intervalo, RegiaoCodigo.Comentario));
            }
            else if (tipo == SyntaxKind.MultiLineCommentTrivia)
            {
                elementos.Add(new ElementoEncontrado(ElementoSintaticoCSharp.ComentarioBloco, intervalo));
                regioes.Add(new RegiaoSintatica(intervalo, RegiaoCodigo.Comentario));
            }
            else if (tipo is SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia)
            {
                // Em comentários XML (/// e /**), o prefixo inicial '///' fica no FullSpan (antes do Span).
                var spanCompleto = trivia.FullSpan;
                var inicioXml = spanCompleto.Start;
                var fimXml = spanCompleto.End;

                while (fimXml > inicioXml && (texto[fimXml - 1] == '\r' || texto[fimXml - 1] == '\n'))
                    fimXml--;

                if (fimXml > inicioXml)
                {
                    var intervaloXml = IntervaloTexto.PorLimites(inicioXml, fimXml);
                    elementos.Add(new ElementoEncontrado(ElementoSintaticoCSharp.ComentarioDocumentacaoXml, intervaloXml));
                    regioes.Add(new RegiaoSintatica(intervaloXml, RegiaoCodigo.Comentario));
                }
            }
            else if (tipo == SyntaxKind.DisabledTextTrivia)
            {
                elementos.Add(new ElementoEncontrado(ElementoSintaticoCSharp.CodigoDesativadoPreprocessador, intervalo));
            }
            else if (trivia.IsDirective)
            {
                elementos.Add(new ElementoEncontrado(ElementoSintaticoCSharp.DiretivaPreprocessador, intervalo));
            }
        }
    }

    private static void ExtrairTokens(
        SyntaxNode raiz,
        List<ElementoEncontrado> elementos,
        List<RegiaoSintatica> regioes,
        CancellationToken cancelamento)
    {
        foreach (var token in raiz.DescendantTokens(descendIntoTrivia: false))
        {
            if (cancelamento.IsCancellationRequested)
                return;

            if (token.Span.Length == 0)
                continue;

            var intervalo = new IntervaloTexto(token.Span.Start, token.Span.Length);
            var tipo = token.Kind();

            // 1) Literais de string (normais, verbatim, raw e interpoladas)
            if (EhTokenStringLiteral(tipo))
            {
                var elementoString = EhTokenStringInterpolada(tipo)
                    ? ElementoSintaticoCSharp.StringInterpolada
                    : ElementoSintaticoCSharp.StringLiteral;

                elementos.Add(new ElementoEncontrado(elementoString, intervalo));
                regioes.Add(new RegiaoSintatica(intervalo, RegiaoCodigo.TextoLiteral));
                continue;
            }

            if (tipo == SyntaxKind.CharacterLiteralToken)
            {
                elementos.Add(new ElementoEncontrado(ElementoSintaticoCSharp.CaractereLiteral, intervalo));
                regioes.Add(new RegiaoSintatica(intervalo, RegiaoCodigo.TextoLiteral));
                continue;
            }

            if (tipo == SyntaxKind.NumericLiteralToken)
            {
                elementos.Add(new ElementoEncontrado(ElementoSintaticoCSharp.NumeroLiteral, intervalo));
                continue;
            }

            // 2) Palavras-chave (reservadas e contextuais)
            if (SyntaxFacts.IsKeywordKind(tipo))
            {
                var elementoPalavra = ClassificarPalavraChave(tipo);
                elementos.Add(new ElementoEncontrado(elementoPalavra, intervalo));
                continue;
            }

            // 3) Identificadores (classificados pelo nó pai na árvore sintática)
            if (tipo == SyntaxKind.IdentifierToken)
            {
                var elementoId = ClassificarIdentificador(token);
                elementos.Add(new ElementoEncontrado(elementoId, intervalo));
                continue;
            }

            // 4) Operadores e pontuação
            if (SyntaxFacts.IsPunctuation(tipo))
            {
                var elementoPontuacao = DelimitadoresPontuacao.Contains(tipo)
                    ? ElementoSintaticoCSharp.Pontuacao
                    : ElementoSintaticoCSharp.Operador;

                elementos.Add(new ElementoEncontrado(elementoPontuacao, intervalo));
            }
        }
    }

    private static bool EhTokenStringLiteral(SyntaxKind tipo) =>
        tipo is SyntaxKind.StringLiteralToken
            or SyntaxKind.SingleLineRawStringLiteralToken
            or SyntaxKind.MultiLineRawStringLiteralToken
            or SyntaxKind.Utf8StringLiteralToken
            or SyntaxKind.Utf8SingleLineRawStringLiteralToken
            or SyntaxKind.Utf8MultiLineRawStringLiteralToken
            or SyntaxKind.InterpolatedStringTextToken
            or SyntaxKind.InterpolatedStringStartToken
            or SyntaxKind.InterpolatedVerbatimStringStartToken
            or SyntaxKind.InterpolatedSingleLineRawStringStartToken
            or SyntaxKind.InterpolatedMultiLineRawStringStartToken
            or SyntaxKind.InterpolatedStringEndToken
            or SyntaxKind.InterpolatedRawStringEndToken;

    private static bool EhTokenStringInterpolada(SyntaxKind tipo) =>
        tipo is SyntaxKind.InterpolatedStringTextToken
            or SyntaxKind.InterpolatedStringStartToken
            or SyntaxKind.InterpolatedVerbatimStringStartToken
            or SyntaxKind.InterpolatedSingleLineRawStringStartToken
            or SyntaxKind.InterpolatedMultiLineRawStringStartToken
            or SyntaxKind.InterpolatedStringEndToken
            or SyntaxKind.InterpolatedRawStringEndToken;

    private static ElementoSintaticoCSharp ClassificarPalavraChave(SyntaxKind tipo)
    {
        if (TiposPrimitivos.Contains(tipo))
            return ElementoSintaticoCSharp.TipoPrimitivo;

        if (LiteraisPalavraChave.Contains(tipo))
            return ElementoSintaticoCSharp.LiteralBooleanoOuNulo;

        if (PalavrasControleFluxo.Contains(tipo))
            return ElementoSintaticoCSharp.PalavraChaveControleFluxo;

        if (SyntaxFacts.IsContextualKeyword(tipo))
            return ElementoSintaticoCSharp.PalavraChaveContextual;

        return ElementoSintaticoCSharp.PalavraChave;
    }

    private static ElementoSintaticoCSharp ClassificarIdentificador(SyntaxToken token)
    {
        var pai = token.Parent;
        if (pai == null)
            return ElementoSintaticoCSharp.IdentificadorComum;

        // Declarações diretas de tipos e membros
        switch (pai)
        {
            case ClassDeclarationSyntax c when c.Identifier == token:
                return ElementoSintaticoCSharp.DeclaracaoClasse;
            case InterfaceDeclarationSyntax i when i.Identifier == token:
                return ElementoSintaticoCSharp.DeclaracaoInterface;
            case StructDeclarationSyntax s when s.Identifier == token:
                return ElementoSintaticoCSharp.DeclaracaoStruct;
            case RecordDeclarationSyntax r when r.Identifier == token:
                return ElementoSintaticoCSharp.DeclaracaoRecord;
            case EnumDeclarationSyntax e when e.Identifier == token:
                return ElementoSintaticoCSharp.DeclaracaoEnum;
            case DelegateDeclarationSyntax d when d.Identifier == token:
                return ElementoSintaticoCSharp.DeclaracaoDelegate;
            case TypeParameterSyntax tp when tp.Identifier == token:
                return ElementoSintaticoCSharp.ParametroTipoGenerico;
            case MethodDeclarationSyntax m when m.Identifier == token:
            case LocalFunctionStatementSyntax lf when lf.Identifier == token:
                return ElementoSintaticoCSharp.DeclaracaoMetodo;
            case ConstructorDeclarationSyntax ctor when ctor.Identifier == token:
            case DestructorDeclarationSyntax dtor when dtor.Identifier == token:
                return ElementoSintaticoCSharp.DeclaracaoConstrutor;
            case PropertyDeclarationSyntax p when p.Identifier == token:
                return ElementoSintaticoCSharp.DeclaracaoPropriedade;
            case EventDeclarationSyntax ev when ev.Identifier == token:
                return ElementoSintaticoCSharp.DeclaracaoEvento;
            case EnumMemberDeclarationSyntax em when em.Identifier == token:
                return ElementoSintaticoCSharp.DeclaracaoMembroEnum;
            case ParameterSyntax param when param.Identifier == token:
                return ElementoSintaticoCSharp.DeclaracaoParametro;
            case VariableDeclaratorSyntax vd when vd.Identifier == token:
                return vd.Parent?.Parent switch
                {
                    FieldDeclarationSyntax => ElementoSintaticoCSharp.DeclaracaoCampo,
                    EventFieldDeclarationSyntax => ElementoSintaticoCSharp.DeclaracaoEvento,
                    _ => ElementoSintaticoCSharp.DeclaracaoVariavelLocal
                };
            case ForEachStatementSyntax fe when fe.Identifier == token:
            case SingleVariableDesignationSyntax svd when svd.Identifier == token:
                return ElementoSintaticoCSharp.DeclaracaoVariavelLocal;
        }

        // Identificadores dentro de nomes (SimpleNameSyntax: IdentifierNameSyntax / GenericNameSyntax)
        if (pai is SimpleNameSyntax nome)
        {
            var avo = nome.Parent;

            // Namespaces
            if (nome.Ancestors().Any(n => n is BaseNamespaceDeclarationSyntax ns && ns.Name.Contains(nome)))
                return ElementoSintaticoCSharp.DeclaracaoNamespace;

            // Atributos: [Obsolete], [HttpGet("...")]
            if (avo is AttributeSyntax attr && attr.Name == nome)
                return ElementoSintaticoCSharp.Atributo;
            if (avo is QualifiedNameSyntax qn && qn.Right == nome && qn.Parent is AttributeSyntax)
                return ElementoSintaticoCSharp.Atributo;

            // Invocações de método: Foo() ou obj.Foo()
            if (avo is InvocationExpressionSyntax inv && inv.Expression == nome)
                return ElementoSintaticoCSharp.InvocacaoMetodo;
            if (avo is MemberAccessExpressionSyntax ma && ma.Name == nome)
            {
                return ma.Parent is InvocationExpressionSyntax invMembro && invMembro.Expression == ma
                    ? ElementoSintaticoCSharp.InvocacaoMetodo
                    : ElementoSintaticoCSharp.AcessoMembro;
            }
            if (avo is MemberBindingExpressionSyntax mb && mb.Name == nome)
            {
                return mb.Parent is InvocationExpressionSyntax invCond && invCond.Expression == mb
                    ? ElementoSintaticoCSharp.InvocacaoMetodo
                    : ElementoSintaticoCSharp.AcessoMembro;
            }

            // Posições de referência de tipo (var, retorno, parâmetro, herança, new, cast, genérico, typeof)
            if (EstaEmPosicaoDeTipo(nome))
            {
                if (string.Equals(token.ValueText, "var", StringComparison.Ordinal))
                    return ElementoSintaticoCSharp.PalavraChaveContextual;

                return ElementoSintaticoCSharp.ReferenciaTipo;
            }
        }

        return ElementoSintaticoCSharp.IdentificadorComum;
    }

    private static bool EstaEmPosicaoDeTipo(SimpleNameSyntax nome)
    {
        SyntaxNode atual = nome;
        while (atual.Parent is QualifiedNameSyntax or AliasQualifiedNameSyntax or NullableTypeSyntax or ArrayTypeSyntax or PointerTypeSyntax or RefTypeSyntax)
            atual = atual.Parent;

        return atual.Parent switch
        {
            VariableDeclarationSyntax vd => vd.Type == atual,
            ParameterSyntax p => p.Type == atual,
            MethodDeclarationSyntax m => m.ReturnType == atual,
            LocalFunctionStatementSyntax lf => lf.ReturnType == atual,
            PropertyDeclarationSyntax prop => prop.Type == atual,
            EventDeclarationSyntax ev => ev.Type == atual,
            DelegateDeclarationSyntax del => del.ReturnType == atual,
            IndexerDeclarationSyntax idx => idx.Type == atual,
            ConversionOperatorDeclarationSyntax conv => conv.Type == atual,
            OperatorDeclarationSyntax op => op.ReturnType == atual,
            BaseTypeSyntax bt => bt.Type == atual,
            ObjectCreationExpressionSyntax oc => oc.Type == atual,
            TypeOfExpressionSyntax to => to.Type == atual,
            DefaultExpressionSyntax def => def.Type == atual,
            SizeOfExpressionSyntax sz => sz.Type == atual,
            CastExpressionSyntax cast => cast.Type == atual,
            TypeArgumentListSyntax => true,
            TypeConstraintSyntax => true,
            CatchDeclarationSyntax cd => cd.Type == atual,
            ForEachStatementSyntax fe => fe.Type == atual,
            DeclarationPatternSyntax dp => dp.Type == atual,
            TypePatternSyntax tp => tp.Type == atual,
            DeclarationExpressionSyntax de => de.Type == atual,
            BinaryExpressionSyntax bin when bin.Kind() is SyntaxKind.IsExpression or SyntaxKind.AsExpression => bin.Right == atual,
            _ => atual is GenericNameSyntax
        };
    }
}

