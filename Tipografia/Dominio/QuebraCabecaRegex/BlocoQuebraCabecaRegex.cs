using System;
using MaestriniDev.Windows;

namespace MaestriniDev.Tipografia.Dominio.QuebraCabecaRegex;

/// <summary>
/// Representa um bloco encaixado na sequência do quebra-cabeça de expressões.
/// </summary>
public sealed record BlocoQuebraCabecaRegex
{
    public string PecaId { get; init; } = string.Empty;
    public OperadorCombinacaoPeca Operador { get; init; } = OperadorCombinacaoPeca.SeguidoDe;
    public string? ParametroTexto { get; init; }
    public TipoQuantificadorRegex Quantificador { get; init; } = TipoQuantificadorRegex.UmaVez;
    public int QuantidadeMinima { get; init; } = 1;
    public int QuantidadeMaxima { get; init; } = 2;
    public bool Guloso { get; init; } = true;
    public TipoEnvoltorioRegex Envoltorio { get; init; } = TipoEnvoltorioRegex.Nenhum;
    public string? NomeGrupoCaptura { get; init; }

    public RegexPeca Compilar(DefinicaoPecaRegex definicao)
    {
        ArgumentNullException.ThrowIfNull(definicao);

        var peca = definicao.GerarPeca(ParametroTexto);

        peca = Quantificador switch
        {
            TipoQuantificadorRegex.UmaVez => peca,
            TipoQuantificadorRegex.Opcional => peca.Opcional(Guloso),
            TipoQuantificadorRegex.ZeroOuMais => peca.ZeroOuMais(Guloso),
            TipoQuantificadorRegex.UmOuMais => peca.UmOuMais(Guloso),
            TipoQuantificadorRegex.Exatamente => peca.Exatamente(Math.Max(0, QuantidadeMinima)),
            TipoQuantificadorRegex.Entre => peca.Entre(
                Math.Max(0, QuantidadeMinima),
                Math.Max(Math.Max(0, QuantidadeMinima), QuantidadeMaxima),
                Guloso),
            TipoQuantificadorRegex.NoMinimo => peca.NoMinimo(Math.Max(0, QuantidadeMinima), Guloso),
            TipoQuantificadorRegex.NoMaximo => peca.NoMaximo(Math.Max(0, QuantidadeMaxima), Guloso),
            _ => peca
        };

        peca = Envoltorio switch
        {
            TipoEnvoltorioRegex.Nenhum => peca,
            TipoEnvoltorioRegex.GrupoNaoCapturante => peca.Grupo(),
            TipoEnvoltorioRegex.GrupoCaptura => peca.Captura(),
            TipoEnvoltorioRegex.GrupoCapturaNomeado => peca.Captura(NomeGrupoCaptura ?? "captura"),
            TipoEnvoltorioRegex.GrupoAtomico => peca.GrupoAtomico(),
            TipoEnvoltorioRegex.ExigirAFrente => peca.ExigirAFrente(),
            TipoEnvoltorioRegex.ProibirAFrente => peca.ProibirAFrente(),
            TipoEnvoltorioRegex.ExigirAtras => peca.ExigirAtras(),
            TipoEnvoltorioRegex.ProibirAtras => peca.ProibirAtras(),
            TipoEnvoltorioRegex.IgnorandoMaiusculas => peca.IgnorandoMaiusculas(),
            TipoEnvoltorioRegex.DiferenciandoMaiusculas => peca.DiferenciandoMaiusculas(),
            _ => peca
        };

        return peca;
    }

    public string Descrever(int indice, DefinicaoPecaRegex definicao)
    {
        var prefixo = indice == 0
            ? $"{indice + 1}."
            : Operador == OperadorCombinacaoPeca.Ou
                ? $"{indice + 1}. [OU]"
                : $"{indice + 1}. [+]";

        var detalheParametro = definicao.PrecisaParametro && !string.IsNullOrWhiteSpace(ParametroTexto)
            ? $" «{ParametroTexto.Trim()}»"
            : string.Empty;

        var detalheQuantificador = Quantificador switch
        {
            TipoQuantificadorRegex.UmaVez => string.Empty,
            TipoQuantificadorRegex.Opcional => Guloso ? " (opcional)" : " (opcional mínimo)",
            TipoQuantificadorRegex.ZeroOuMais => Guloso ? " (0 ou mais)" : " (0 ou mais mínimo)",
            TipoQuantificadorRegex.UmOuMais => Guloso ? " (1 ou mais)" : " (1 ou mais mínimo)",
            TipoQuantificadorRegex.Exatamente => $" (exatamente {QuantidadeMinima}x)",
            TipoQuantificadorRegex.Entre => $" (entre {QuantidadeMinima} e {QuantidadeMaxima}x)",
            TipoQuantificadorRegex.NoMinimo => $" (mínimo {QuantidadeMinima}x)",
            TipoQuantificadorRegex.NoMaximo => $" (máximo {QuantidadeMaxima}x)",
            _ => string.Empty
        };

        var detalheEnvoltorio = Envoltorio switch
        {
            TipoEnvoltorioRegex.Nenhum => string.Empty,
            TipoEnvoltorioRegex.GrupoNaoCapturante => " [Grupo]",
            TipoEnvoltorioRegex.GrupoCaptura => " [Captura]",
            TipoEnvoltorioRegex.GrupoCapturaNomeado => $" [Captura:{NomeGrupoCaptura}]",
            TipoEnvoltorioRegex.GrupoAtomico => " [Atômico]",
            TipoEnvoltorioRegex.ExigirAFrente => " [Exigir à frente]",
            TipoEnvoltorioRegex.ProibirAFrente => " [Proibir à frente]",
            TipoEnvoltorioRegex.ExigirAtras => " [Exigir atrás]",
            TipoEnvoltorioRegex.ProibirAtras => " [Proibir atrás]",
            TipoEnvoltorioRegex.IgnorandoMaiusculas => " [Ignorar maiúsculas]",
            TipoEnvoltorioRegex.DiferenciandoMaiusculas => " [Diferenciar maiúsculas]",
            _ => string.Empty
        };

        return $"{prefixo} {definicao.NomeExibicao}{detalheParametro}{detalheQuantificador}{detalheEnvoltorio}";
    }
}

