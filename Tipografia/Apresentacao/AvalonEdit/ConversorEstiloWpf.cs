using System;
using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Apresentacao.AvalonEdit;

/// <summary>
/// Converte <see cref="EstiloTipografico"/> (Domínio puro) para recursos WPF
/// com cache de pincéis congelados (<see cref="SolidColorBrush"/>) e famílias de fonte.
/// </summary>
public static class ConversorEstiloWpf
{
    private static readonly ConcurrentDictionary<string, SolidColorBrush?> CachePinceis =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, FontFamily> CacheFontes =
        new(StringComparer.OrdinalIgnoreCase);

    public static SolidColorBrush? ConverterCor(string? corHex)
    {
        if (string.IsNullOrWhiteSpace(corHex))
            return null;

        return CachePinceis.GetOrAdd(corHex.Trim(), static hex =>
        {
            try
            {
                if (ColorConverter.ConvertFromString(hex) is Color cor)
                {
                    var pincel = new SolidColorBrush(cor);
                    pincel.Freeze();
                    return pincel;
                }
            }
            catch
            {
                // Ignora cor inválida para não interromper a renderização do editor.
            }

            return null;
        });
    }

    public static FontFamily? ConverterFamiliaFonte(string? familia)
    {
        if (string.IsNullOrWhiteSpace(familia))
            return null;

        return CacheFontes.GetOrAdd(familia.Trim(), static nome => new FontFamily(nome));
    }

    public static FontWeight? ConverterPesoFonte(string? peso)
    {
        if (string.IsNullOrWhiteSpace(peso))
            return null;

        return peso.Trim().ToLowerInvariant() switch
        {
            "thin" or "fino" => FontWeights.Thin,
            "extralight" or "extralive" => FontWeights.ExtraLight,
            "light" or "leve" => FontWeights.Light,
            "normal" or "regular" => FontWeights.Normal,
            "medium" or "medio" or "médio" => FontWeights.Medium,
            "semibold" or "seminegrito" => FontWeights.SemiBold,
            "bold" or "negrito" => FontWeights.Bold,
            "extrabold" or "extranegrito" => FontWeights.ExtraBold,
            "black" or "pesado" => FontWeights.Black,
            _ => FontWeights.Normal
        };
    }
}

