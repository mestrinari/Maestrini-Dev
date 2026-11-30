using System;
using System.Collections.Generic;
using System.Linq;

namespace MaestriniDev.Services.MusicTutor;

/// <summary>
/// Cálculos determinísticos de afinação padrão de violão (EADGBE) e detecção de erro de oitava.
/// </summary>
public static class GuitarTuningCalculator
{
    public const double InTuneToleranceCents = 5.0;
    public const double SlightlyOutToleranceCents = 15.0;

    public static IReadOnlyList<GuitarStringTarget> StandardGuitarTuning { get; } =
    [
        new("E2", 82.41),
        new("A2", 110.00),
        new("D3", 146.83),
        new("G3", 196.00),
        new("B3", 246.94),
        new("E4", 329.63)
    ];

    public static double ComputeCents(double detectedHz, double targetHz)
    {
        if (detectedHz <= 0 || !double.IsFinite(detectedHz))
            throw new ArgumentOutOfRangeException(nameof(detectedHz), "Frequência detectada deve ser positiva.");
        if (targetHz <= 0 || !double.IsFinite(targetHz))
            throw new ArgumentOutOfRangeException(nameof(targetHz), "Frequência alvo deve ser positiva.");

        return 1200.0 * Math.Log2(detectedHz / targetHz);
    }

    public static TuningDeviationResult Evaluate(double detectedHz, double confidence, string? expectedString = null)
    {
        if (detectedHz <= 0 || !double.IsFinite(detectedHz))
            throw new ArgumentOutOfRangeException(nameof(detectedHz), "Frequência detectada deve ser positiva.");

        var target = ResolveTarget(detectedHz, expectedString);
        var cents = ComputeCents(detectedHz, target.TargetHz);
        var possibleOctaveError = IsPossibleOctaveError(cents);

        var absCents = Math.Abs(cents);
        string status;
        string action;
        if (absCents <= InTuneToleranceCents)
        {
            status = "ok";
            action = "manter";
        }
        else if (cents < 0)
        {
            status = absCents <= SlightlyOutToleranceCents ? "ligeiramente_baixo" : "baixo";
            action = "apertar_tarraxa";
        }
        else
        {
            status = absCents <= SlightlyOutToleranceCents ? "ligeiramente_alto" : "alto";
            action = "afrouxar_tarraxa";
        }

        return new TuningDeviationResult(
            target.Name,
            target.TargetHz,
            Math.Round(detectedHz, 2),
            Math.Round(cents, 1),
            Math.Round(Math.Clamp(confidence, 0.0, 1.0), 4),
            status,
            action,
            possibleOctaveError);
    }

    private static GuitarStringTarget ResolveTarget(double detectedHz, string? expectedString)
    {
        if (!string.IsNullOrWhiteSpace(expectedString))
        {
            var match = StandardGuitarTuning.FirstOrDefault(
                s => s.Name.Equals(expectedString.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return match;

            throw new ArgumentException($"Corda desconhecida para afinação padrão: '{expectedString}'.", nameof(expectedString));
        }

        return StandardGuitarTuning.MinBy(s => Math.Abs(ComputeCents(detectedHz, s.TargetHz)))!;
    }

    private static bool IsPossibleOctaveError(double cents) =>
        Math.Abs(Math.Abs(cents) - 1200.0) <= 60.0;
}

