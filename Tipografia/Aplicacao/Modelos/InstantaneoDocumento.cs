namespace MaestriniDev.Tipografia.Aplicacao.Modelos;

/// <summary>
/// Fotografia imutável do estado do documento em um instante específico.
/// Permite validar se uma análise em segundo plano ainda corresponde ao texto atual.
/// </summary>
public sealed record InstantaneoDocumento(
    string Texto,
    string Linguagem,
    long Versao
);

