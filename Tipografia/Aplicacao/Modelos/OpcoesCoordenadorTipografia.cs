using System;

namespace MaestriniDev.Tipografia.Aplicacao.Modelos;

/// <summary>
/// Opções de execução e desempenho do coordenador de tipografia.
/// </summary>
public sealed record OpcoesCoordenadorTipografia
{
    public static OpcoesCoordenadorTipografia Padrao { get; } = new();

    /// <summary>
    /// Atraso inicial (debounce) antes de disparar o parsing em segundo plano durante digitação contínua.
    /// </summary>
    public TimeSpan AtrasoAnalise { get; init; } = TimeSpan.FromMilliseconds(90);

    /// <summary>
    /// Limite de segurança de caracteres para evitar bloqueios em arquivos gigantescos.
    /// </summary>
    public int LimiteCaracteres { get; init; } = 1_500_000;
}

