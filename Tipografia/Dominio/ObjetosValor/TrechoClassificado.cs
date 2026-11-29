using MaestriniDev.Tipografia.Dominio.Enumeracoes;

namespace MaestriniDev.Tipografia.Dominio.ObjetosValor;

/// <summary>
/// Representa um trecho do documento já classificado em uma categoria tipográfica.
/// </summary>
public readonly record struct TrechoClassificado(
    IdentificadorCategoria CategoriaId,
    IntervaloTexto Intervalo,
    OrigemClassificacao Origem,
    int Prioridade = 0
)
{
    public string? RegraId { get; init; }
}

