namespace MaestriniDev.Tipografia.Dominio.QuebraCabecaRegex;

/// <summary>
/// Grupo visual para organizar o select de peças do quebra-cabeça de expressões.
/// </summary>
public enum GrupoPecaRegex
{
    TextoELiterais = 0,
    Caracteres = 1,
    EspacosEQuebras = 2,
    Pontos = 3,
    Simbolos = 4,
    Delimitadores = 5,
    Operadores = 6,
    Posicoes = 7,
    PadroesProntos = 8,
    Referencias = 9
}

/// <summary>
/// Quantas vezes a peça deve se repetir no padrão.
/// </summary>
public enum TipoQuantificadorRegex
{
    UmaVez = 0,
    Opcional = 1,
    ZeroOuMais = 2,
    UmOuMais = 3,
    Exatamente = 4,
    Entre = 5,
    NoMinimo = 6,
    NoMaximo = 7
}

/// <summary>
/// Envoltório opcional aplicado em volta da peça (grupos, capturas ou lookarounds).
/// </summary>
public enum TipoEnvoltorioRegex
{
    Nenhum = 0,
    GrupoNaoCapturante = 1,
    GrupoCaptura = 2,
    GrupoCapturaNomeado = 3,
    GrupoAtomico = 4,
    ExigirAFrente = 5,
    ProibirAFrente = 6,
    ExigirAtras = 7,
    ProibirAtras = 8,
    IgnorandoMaiusculas = 9,
    DiferenciandoMaiusculas = 10
}

/// <summary>
/// Como a nova peça se conecta com a peça anterior no quebra-cabeça.
/// </summary>
public enum OperadorCombinacaoPeca
{
    /// <summary>Concatena em sequência (operador +).</summary>
    SeguidoDe = 0,

    /// <summary>Cria alternativa OU (operador |).</summary>
    Ou = 1
}

