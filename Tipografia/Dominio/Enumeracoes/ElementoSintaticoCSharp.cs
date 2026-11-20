namespace MaestriniDev.Tipografia.Dominio.Enumeracoes;

/// <summary>
/// Catálogo completo de elementos sintáticos C# identificados pelo analisador Roslyn.
/// Você pode mapear cada elemento para uma categoria exclusiva ou agrupar vários
/// elementos em uma mesma categoria dentro do seu <see cref="Entidades.PerfilTipografia"/>.
/// </summary>
public enum ElementoSintaticoCSharp
{
    // Palavras-chave
    PalavraChave = 0,
    PalavraChaveControleFluxo = 1,
    PalavraChaveContextual = 2,
    TipoPrimitivo = 3,
    LiteralBooleanoOuNulo = 4,

    // Declarações de tipos e estrutura
    DeclaracaoNamespace = 10,
    DeclaracaoClasse = 11,
    DeclaracaoInterface = 12,
    DeclaracaoStruct = 13,
    DeclaracaoRecord = 14,
    DeclaracaoEnum = 15,
    DeclaracaoDelegate = 16,
    ParametroTipoGenerico = 17,
    ReferenciaTipo = 18,

    // Membros, chamadas e identificadores
    DeclaracaoMetodo = 20,
    DeclaracaoConstrutor = 21,
    InvocacaoMetodo = 22,
    DeclaracaoPropriedade = 23,
    DeclaracaoCampo = 24,
    DeclaracaoEvento = 25,
    DeclaracaoMembroEnum = 26,
    AcessoMembro = 27,
    DeclaracaoParametro = 28,
    DeclaracaoVariavelLocal = 29,
    IdentificadorComum = 30,

    // Atributos e pré-processador
    Atributo = 40,
    DiretivaPreprocessador = 41,
    CodigoDesativadoPreprocessador = 42,

    // Literais
    StringLiteral = 50,
    StringInterpolada = 51,
    CaractereLiteral = 52,
    NumeroLiteral = 53,

    // Comentários
    ComentarioLinha = 60,
    ComentarioBloco = 61,
    ComentarioDocumentacaoXml = 62,

    // Operadores e pontuação
    Operador = 70,
    Pontuacao = 71
}

