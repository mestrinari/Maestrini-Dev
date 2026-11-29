using System;
using System.Collections.Generic;
using System.Linq;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Aplicacao.Modelos;

/// <summary>
/// Resultado imutável de uma classificação completa do documento, otimizado para
/// consultas rápidas por linha durante a renderização do editor.
/// </summary>
public sealed class ResultadoClassificacao
{
    public static ResultadoClassificacao Vazio { get; } = new(0, string.Empty, [], []);

    private readonly TrechoClassificado[] _trechosOrdenados;
    private readonly int[] _maiorFimPrefixo;

    public long Versao { get; }
    public string Linguagem { get; }
    public IReadOnlyList<TrechoClassificado> Trechos => _trechosOrdenados;
    public IReadOnlyList<RegiaoSintatica> Regioes { get; }
    public IReadOnlyList<DiagnosticoRegraManual> DiagnosticosRegras { get; }

    public ResultadoClassificacao(
        long versao,
        string linguagem,
        IEnumerable<TrechoClassificado> trechos,
        IEnumerable<RegiaoSintatica> regioes,
        IEnumerable<DiagnosticoRegraManual>? diagnosticosRegras = null)
    {
        Versao = versao;
        Linguagem = linguagem ?? string.Empty;
        Regioes = regioes.ToArray();
        DiagnosticosRegras = diagnosticosRegras?.ToArray() ?? [];

        _trechosOrdenados = trechos
            .Where(t => !t.Intervalo.EhVazio)
            .OrderBy(t => t.Intervalo.Inicio)
            .ThenBy(t => (int)t.Origem)
            .ThenBy(t => t.Prioridade)
            .ToArray();

        _maiorFimPrefixo = new int[_trechosOrdenados.Length];
        var maiorFim = 0;
        for (var i = 0; i < _trechosOrdenados.Length; i++)
        {
            var fimAtual = _trechosOrdenados[i].Intervalo.Fim;
            if (fimAtual > maiorFim)
                maiorFim = fimAtual;
            _maiorFimPrefixo[i] = maiorFim;
        }
    }

    /// <summary>
    /// Retorna apenas os trechos que cruzam o intervalo [inicio, fim), já ordenados
    /// por precedência (Origem -> Prioridade -> Inicio) para aplicação direta na linha.
    /// Suporta trechos multilinha (comentários de bloco, raw strings) sem perder interseções.
    /// </summary>
    public IReadOnlyList<TrechoClassificado> ObterTrechosNoIntervalo(int inicio, int fim)
    {
        if (_trechosOrdenados.Length == 0 || fim <= inicio)
            return [];

        // Encontra o primeiro índice cujo maiorFimPrefixo > inicio (busca binária).
        var esquerda = 0;
        var direita = _trechosOrdenados.Length - 1;
        var primeiroCandidato = _trechosOrdenados.Length;

        while (esquerda <= direita)
        {
            var meio = esquerda + ((direita - esquerda) / 2);
            if (_maiorFimPrefixo[meio] > inicio)
            {
                primeiroCandidato = meio;
                direita = meio - 1;
            }
            else
            {
                esquerda = meio + 1;
            }
        }

        if (primeiroCandidato >= _trechosOrdenados.Length)
            return [];

        List<TrechoClassificado>? encontrados = null;

        for (var i = primeiroCandidato; i < _trechosOrdenados.Length; i++)
        {
            var trecho = _trechosOrdenados[i];
            if (trecho.Intervalo.Inicio >= fim)
                break;

            if (trecho.Intervalo.Cruza(inicio, fim))
            {
                encontrados ??= new List<TrechoClassificado>();
                encontrados.Add(trecho);
            }
        }

        if (encontrados == null)
            return [];

        // Stable ordering keeps profile order when rules overlap with identical precedence and start.
        return encontrados.OrderBy(trecho => trecho.Origem)
            .ThenBy(trecho => trecho.Prioridade)
            .ThenBy(trecho => trecho.Intervalo.Inicio)
            .ToArray();
    }
}

