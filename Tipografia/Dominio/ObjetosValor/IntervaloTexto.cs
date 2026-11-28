using System;

namespace MaestriniDev.Tipografia.Dominio.ObjetosValor;

/// <summary>
/// Intervalo imutável de caracteres no documento, baseado em deslocamento inicial e comprimento.
/// </summary>
public readonly record struct IntervaloTexto
{
    public int Inicio { get; }
    public int Comprimento { get; }
    public int Fim => Inicio + Comprimento;
    public bool EhVazio => Comprimento == 0;

    public IntervaloTexto(int inicio, int comprimento)
    {
        if (inicio < 0)
            throw new ArgumentOutOfRangeException(nameof(inicio), "O início do intervalo não pode ser negativo.");
        if (comprimento < 0)
            throw new ArgumentOutOfRangeException(nameof(comprimento), "O comprimento do intervalo não pode ser negativo.");

        Inicio = inicio;
        Comprimento = comprimento;
    }

    public static IntervaloTexto PorLimites(int inicio, int fim)
    {
        if (fim < inicio)
            throw new ArgumentOutOfRangeException(nameof(fim), "O fim do intervalo deve ser maior ou igual ao início.");

        return new IntervaloTexto(inicio, fim - inicio);
    }

    public bool Cruza(int inicio, int fim) =>
        Comprimento > 0 && Inicio < fim && Fim > inicio;

    public bool Contem(IntervaloTexto outro) =>
        outro.Inicio >= Inicio && outro.Fim <= Fim;

    public IntervaloTexto? Recortar(int inicio, int fim)
    {
        var novoInicio = Math.Max(Inicio, inicio);
        var novoFim = Math.Min(Fim, fim);
        return novoInicio < novoFim ? PorLimites(novoInicio, novoFim) : null;
    }
}

