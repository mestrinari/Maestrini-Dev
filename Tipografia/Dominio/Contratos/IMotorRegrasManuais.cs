using System.Collections.Generic;
using System.Threading;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Dominio.Contratos;

/// <summary>
/// Contrato de domínio para aplicar regras manuais (regex) sobre o texto,
/// respeitando as regiões reais detectadas no documento. Uma lista vazia indica
/// uma análise sem regiões especiais. Null indica que a informação não existe.
/// </summary>
public interface IMotorRegrasManuais
{
    IReadOnlyList<TrechoClassificado> Aplicar(
        string texto,
        string linguagem,
        PerfilTipografia perfil,
        IReadOnlyList<RegiaoSintatica>? regioes,
        CancellationToken cancelamento = default);

    ResultadoRegrasManuais AplicarComDiagnosticos(
        string texto,
        string linguagem,
        PerfilTipografia perfil,
        IReadOnlyList<RegiaoSintatica>? regioes,
        CancellationToken cancelamento = default) =>
        new(Aplicar(texto, linguagem, perfil, regioes, cancelamento), []);
}

