using System;
using System.Collections.Generic;
using System.Linq;
using MaestriniDev.Tipografia.Dominio.QuebraCabecaRegex;
using MaestriniDev.Windows;

namespace MaestriniDev.Tipografia.Aplicacao.Servicos;

/// <summary>
/// Resultado da montagem de um quebra-cabeça de peças em uma expressão regular pronta.
/// </summary>
public sealed record ResultadoMontagemRegex(
    string PadraoGerado,
    IReadOnlyList<string> GruposCapturaNomeados
);

/// <summary>
/// Compila uma sequência de <see cref="BlocoQuebraCabecaRegex"/> usando as peças
/// de <see cref="CatalogoPecasRegex"/> e os operadores de <see cref="RegexPeca"/>.
/// </summary>
public static class MontadorQuebraCabecaRegex
{
    public static ResultadoMontagemRegex Montar(IReadOnlyList<BlocoQuebraCabecaRegex> blocos)
    {
        ArgumentNullException.ThrowIfNull(blocos);

        if (blocos.Count == 0)
            return new ResultadoMontagemRegex(string.Empty, []);

        var gruposNomeados = new List<string>();
        RegexPeca? acumulada = null;

        for (var i = 0; i < blocos.Count; i++)
        {
            var bloco = blocos[i];
            var definicao = CatalogoPecasRegex.ObterPorId(bloco.PecaId)
                ?? throw new InvalidOperationException($"Peça '{bloco.PecaId}' não encontrada no catálogo.");

            var pecaAtual = bloco.Compilar(definicao);

            if (bloco.Envoltorio == TipoEnvoltorioRegex.GrupoCapturaNomeado &&
                !string.IsNullOrWhiteSpace(bloco.NomeGrupoCaptura))
            {
                gruposNomeados.Add(bloco.NomeGrupoCaptura.Trim());
            }

            if (!acumulada.HasValue)
            {
                acumulada = pecaAtual;
            }
            else
            {
                acumulada = bloco.Operador == OperadorCombinacaoPeca.Ou
                    ? acumulada.Value | pecaAtual
                    : acumulada.Value + pecaAtual;
            }
        }

        return new ResultadoMontagemRegex(
            acumulada?.Padrao ?? string.Empty,
            gruposNomeados.Distinct(StringComparer.Ordinal).ToArray());
    }
}

