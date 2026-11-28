using System.Collections.Generic;
using System.Threading;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Dominio.Contratos;

/// <summary>
/// Contrato de domínio para aplicar regras manuais (regex) sobre o texto,
/// respeitando as regiões reais (comentários, strings, código) detectadas no documento.
/// </summary>
public interface IMotorRegrasManuais
{
    IReadOnlyList<TrechoClassificado> Aplicar(
        string texto,
        string linguagem,
        PerfilTipografia perfil,
        IReadOnlyList<RegiaoSintatica> regioes,
        CancellationToken cancelamento = default);
}

