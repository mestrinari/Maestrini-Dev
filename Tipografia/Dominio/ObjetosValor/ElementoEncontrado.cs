using MaestriniDev.Tipografia.Dominio.Enumeracoes;

namespace MaestriniDev.Tipografia.Dominio.ObjetosValor;

/// <summary>
/// Elemento sintático C# localizado pelo analisador no documento, ainda antes
/// de ser mapeado para uma categoria tipográfica do perfil.
/// </summary>
public readonly record struct ElementoEncontrado(
    ElementoSintaticoCSharp Elemento,
    IntervaloTexto Intervalo
);

