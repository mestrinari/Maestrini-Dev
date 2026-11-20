using System;
using System.Collections.Generic;
using System.Threading;
using MaestriniDev.Tipografia.Dominio.Contratos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Infraestrutura.Roslyn;

/// <summary>
/// Implementação de <see cref="IClassificadorCodigo"/> para C# que consome um
/// <see cref="IAnalisadorSintatico"/> (Roslyn) e traduz cada elemento encontrado
/// para a categoria configurada no <see cref="PerfilTipografia"/> ativo.
/// </summary>
public sealed class ClassificadorSintaticoRoslyn : IClassificadorCodigo
{
    private readonly IAnalisadorSintatico _analisador;

    public ClassificadorSintaticoRoslyn(IAnalisadorSintatico analisador)
    {
        ArgumentNullException.ThrowIfNull(analisador);
        _analisador = analisador;
    }

    public bool SuportaLinguagem(string linguagem) =>
        _analisador.SuportaLinguagem(linguagem);

    public (IReadOnlyList<TrechoClassificado> Trechos, IReadOnlyList<RegiaoSintatica> Regioes) Classificar(
        string texto,
        string linguagem,
        PerfilTipografia perfil,
        CancellationToken cancelamento = default)
    {
        ArgumentNullException.ThrowIfNull(perfil);

        if (string.IsNullOrEmpty(texto) || !SuportaLinguagem(linguagem))
            return ([], []);

        var saida = _analisador.Analisar(texto, linguagem, cancelamento);
        if (saida.Elementos.Count == 0)
            return ([], saida.Regioes);

        var trechos = new List<TrechoClassificado>(saida.Elementos.Count);

        foreach (var item in saida.Elementos)
        {
            if (cancelamento.IsCancellationRequested)
                return ([], []);

            var categoriaId = perfil.ResolverCategoriaParaElemento(item.Elemento);
            if (!categoriaId.HasValue)
                continue;

            var definicao = perfil.ObterCategoria(categoriaId.Value);
            var prioridade = definicao?.Prioridade ?? 0;

            trechos.Add(new TrechoClassificado(
                categoriaId.Value,
                item.Intervalo,
                OrigemClassificacao.RoslynSintatico,
                prioridade));
        }

        return (trechos, saida.Regioes);
    }
}

