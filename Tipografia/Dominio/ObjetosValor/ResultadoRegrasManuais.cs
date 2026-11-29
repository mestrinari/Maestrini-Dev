using System.Collections.Generic;

namespace MaestriniDev.Tipografia.Dominio.ObjetosValor;

public enum MotivoDiagnosticoRegra
{
    RegioesIndisponiveis,
    ExpressaoInvalida,
    GrupoCapturaInexistente,
    TempoLimiteDaRegra,
    OrcamentoDaAnalise,
    LimiteDeTrechos
}

public readonly record struct DiagnosticoRegraManual(string RegraId, MotivoDiagnosticoRegra Motivo);

public sealed record ResultadoRegrasManuais(
    IReadOnlyList<TrechoClassificado> Trechos,
    IReadOnlyList<DiagnosticoRegraManual> Diagnosticos)
{
    public static ResultadoRegrasManuais Vazio { get; } = new([], []);
}
