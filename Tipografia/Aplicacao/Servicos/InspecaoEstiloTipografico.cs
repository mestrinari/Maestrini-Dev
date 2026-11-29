using System;
using System.Collections.Generic;
using System.Linq;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Aplicacao.Servicos;

internal sealed record ContribuicaoTipografica(
    IdentificadorCategoria CategoriaId, OrigemClassificacao Origem, int? Prioridade, string? RegraId, EstiloTipografico? Estilo);

internal sealed record PropriedadeInspecionada(string Nome, object? Valor, ContribuicaoTipografica? Fonte);

internal sealed record InspecaoEstiloTipografico(
    IReadOnlyList<ContribuicaoTipografica> Contribuicoes,
    IReadOnlyList<PropriedadeInspecionada> Propriedades)
{
    internal static InspecaoEstiloTipografico Gerar(PerfilTipografia perfil, ResultadoClassificacao resultado, int offset)
    {
        var contribuicoes = new List<ContribuicaoTipografica>();
        var idBase = PerfilTipografia.IdCategoriaTextoComum;
        var estiloBase = perfil.ObterEstiloEfetivo(idBase);
        if (estiloBase is not null)
            contribuicoes.Add(new(idBase, OrigemClassificacao.Base, null, null, estiloBase));

        // Usa a mesma ordenação por origem, prioridade e posição usada pelo AvalonEdit.
        foreach (var trecho in resultado.ObterTrechosNoIntervalo(offset, offset + 1))
            contribuicoes.Add(new(trecho.CategoriaId, trecho.Origem, trecho.Prioridade, trecho.RegraId,
                perfil.ObterEstiloEfetivo(trecho.CategoriaId)));

        PropriedadeInspecionada[] propriedades =
        [
            Resolver("Família", estilo => estilo.FamiliaFonte),
            Resolver("Tamanho", estilo => estilo.TamanhoFonte),
            Resolver("Peso", estilo => estilo.PesoFonte),
            Resolver("Cor do texto", estilo => estilo.CorHex),
            Resolver("Cor de fundo", estilo => estilo.CorFundoHex),
            Resolver("Itálico", estilo => estilo.Italico),
            Resolver("Sublinhado", estilo => estilo.Sublinhado),
            Resolver("Tachado", estilo => estilo.Tachado)
        ];
        return new(contribuicoes, propriedades);

        PropriedadeInspecionada Resolver(string nome, Func<EstiloTipografico, object?> ler)
        {
            for (var i = contribuicoes.Count - 1; i >= 0; i--)
            {
                var fonte = contribuicoes[i];
                if (fonte.Estilo is { } estilo && ler(estilo) is { } valor)
                    return new(nome, valor, fonte);
            }
            return new(nome, null, null);
        }
    }
}
