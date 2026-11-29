using System;
using System.Text.RegularExpressions;

namespace MaestriniDev.Tipografia.Dominio.ObjetosValor;

/// <summary>
/// Objeto de valor imutável que representa a aparência tipográfica de uma categoria ou trecho.
/// Independente de WPF/AvalonEdit para manter o Domínio puro e serializável.
/// </summary>
public sealed record EstiloTipografico
{
    private static readonly Regex RegexCorHex = new(
        @"^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private double? _tamanhoFonte;
    private string? _corHex;
    private string? _corFundoHex;

    public static EstiloTipografico Vazio { get; } = new();

    public string? FamiliaFonte { get; init; }
    public double? TamanhoFonte
    {
        get => _tamanhoFonte;
        init
        {
            if (value is double tamanho && (!double.IsFinite(tamanho) || tamanho is < 6 or > 128))
                throw new ArgumentOutOfRangeException(nameof(TamanhoFonte), "O tamanho da fonte deve estar entre 6 e 128.");

            _tamanhoFonte = value;
        }
    }
    public string? PesoFonte { get; init; }
    public string? CorHex
    {
        get => _corHex;
        init => _corHex = NormalizarCor(value, nameof(CorHex));
    }
    public string? CorFundoHex
    {
        get => _corFundoHex;
        init => _corFundoHex = NormalizarCor(value, nameof(CorFundoHex));
    }
    public bool? Italico { get; init; }
    public bool? Sublinhado { get; init; }
    public bool? Tachado { get; init; }

    public EstiloTipografico() { }

    public EstiloTipografico(
        string? familiaFonte = null,
        double? tamanhoFonte = null,
        string? pesoFonte = null,
        string? corHex = null,
        bool? italico = null,
        bool? sublinhado = null,
        string? corFundoHex = null,
        bool? tachado = null)
    {
        FamiliaFonte = string.IsNullOrWhiteSpace(familiaFonte) ? null : familiaFonte.Trim();
        TamanhoFonte = tamanhoFonte;
        PesoFonte = string.IsNullOrWhiteSpace(pesoFonte) ? null : pesoFonte.Trim();
        CorHex = corHex;
        Italico = italico;
        Sublinhado = sublinhado;
        CorFundoHex = corFundoHex;
        Tachado = tachado;
    }

    public bool PossuiAlgumValor =>
        FamiliaFonte != null ||
        TamanhoFonte.HasValue ||
        PesoFonte != null ||
        CorHex != null ||
        Italico.HasValue ||
        Sublinhado.HasValue ||
        CorFundoHex != null ||
        Tachado.HasValue;

    /// <summary>
    /// Combina este estilo base com uma sobreposição, mantendo os valores preenchidos na sobreposição.
    /// </summary>
    public EstiloTipografico MesclarCom(EstiloTipografico? sobreposicao)
    {
        if (sobreposicao == null || !sobreposicao.PossuiAlgumValor)
            return this;

        return new EstiloTipografico
        {
            FamiliaFonte = sobreposicao.FamiliaFonte ?? FamiliaFonte,
            TamanhoFonte = sobreposicao.TamanhoFonte ?? TamanhoFonte,
            PesoFonte = sobreposicao.PesoFonte ?? PesoFonte,
            CorHex = sobreposicao.CorHex ?? CorHex,
            Italico = sobreposicao.Italico ?? Italico,
            Sublinhado = sobreposicao.Sublinhado ?? Sublinhado,
            CorFundoHex = sobreposicao.CorFundoHex ?? CorFundoHex,
            Tachado = sobreposicao.Tachado ?? Tachado
        };
    }

    private static string? NormalizarCor(string? valor, string propriedade)
    {
        var cor = valor?.Trim();
        if (string.IsNullOrEmpty(cor)) return null;
        if (!RegexCorHex.IsMatch(cor))
            throw new ArgumentException("A cor deve estar no formato hexadecimal #RRGGBB ou #AARRGGBB.", propriedade);
        return cor.ToUpperInvariant();
    }
}

