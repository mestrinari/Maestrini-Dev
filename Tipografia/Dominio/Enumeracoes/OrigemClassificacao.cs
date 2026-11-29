namespace MaestriniDev.Tipografia.Dominio.Enumeracoes;

/// <summary>
/// Origem de um trecho classificado. Também define a ordem natural de precedência
/// na renderização (valores maiores sobrescrevem valores menores).
/// </summary>
public enum OrigemClassificacao
{
    /// <summary>Estilo base aplicado ao documento inteiro.</summary>
    Base = 0,

    /// <summary>Classificação sintática gerada pela árvore sintática do Roslyn.</summary>
    RoslynSintatico = 10,

    /// <summary>Reservado para evolução futura com SemanticModel / Workspaces do Roslyn.</summary>
    RoslynSemantico = 20,

    MarkdownSintatico = 25,
    JsonLexico = 26,
    CssLexico = 27,
    JavaScriptLexico = 28,

    /// <summary>Regras manuais adicionadas pelo usuário (regex, marcadores, padrões próprios).</summary>
    RegraManual = 30,

    /// <summary>Sobreposição manual aplicada diretamente sobre uma seleção de texto.</summary>
    SelecaoManual = 40
}

