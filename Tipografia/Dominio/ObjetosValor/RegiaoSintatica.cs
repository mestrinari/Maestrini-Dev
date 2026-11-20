using MaestriniDev.Tipografia.Dominio.Enumeracoes;

namespace MaestriniDev.Tipografia.Dominio.ObjetosValor;

/// <summary>
/// Região sintática real do documento (ex.: comentário multilinha ou string verbatim/raw),
/// usada para que regras manuais respeitem o contexto real mesmo entre várias linhas.
/// </summary>
public readonly record struct RegiaoSintatica(
    IntervaloTexto Intervalo,
    RegiaoCodigo Tipo
);

