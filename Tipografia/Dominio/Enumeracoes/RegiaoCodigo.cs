namespace MaestriniDev.Tipografia.Dominio.Enumeracoes;

/// <summary>
/// Define em qual região sintática do documento uma regra manual pode atuar.
/// </summary>
public enum RegiaoCodigo
{
    /// <summary>Aplica-se em qualquer posição do documento.</summary>
    Qualquer = 0,

    /// <summary>Aplica-se somente fora de comentários e literais de texto.</summary>
    Codigo = 1,

    /// <summary>Aplica-se somente dentro de comentários (linha, bloco ou XML).</summary>
    Comentario = 2,

    /// <summary>Aplica-se somente dentro de strings e literais de texto.</summary>
    TextoLiteral = 3
}

