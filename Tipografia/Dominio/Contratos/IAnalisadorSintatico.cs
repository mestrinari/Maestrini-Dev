using System.Collections.Generic;
using System.Threading;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Dominio.Contratos;

/// <summary>
/// Resultado bruto produzido por um analisador sintático (ex.: Roslyn) em termos puros de domínio.
/// </summary>
public sealed record SaidaAnaliseSintatica(
    IReadOnlyList<ElementoEncontrado> Elementos,
    IReadOnlyList<RegiaoSintatica> Regioes
)
{
    public static SaidaAnaliseSintatica Vazia { get; } = new([], []);
}

/// <summary>
/// Contrato de domínio para analisadores sintáticos que extraem elementos e regiões reais do texto.
/// </summary>
public interface IAnalisadorSintatico
{
    bool SuportaLinguagem(string linguagem);

    SaidaAnaliseSintatica Analisar(
        string texto,
        string linguagem,
        CancellationToken cancelamento = default);
}

