using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using MaestriniDev.Tipografia.Dominio.Contratos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Infraestrutura.RegrasManuais;

/// <summary>
/// Motor de regras manuais baseado em expressões regulares com proteção contra
/// backtracking (timeout) e validação contra as regiões reais do documento (comentários e strings multilinha).
/// </summary>
public sealed class MotorRegrasManuaisRegex : IMotorRegrasManuais
{
    private static readonly TimeSpan TempoLimiteRegex = TimeSpan.FromMilliseconds(150);

    private readonly ConcurrentDictionary<(string Padrao, bool IgnorarMaiusculas), Regex> _cacheRegex = new();

    public IReadOnlyList<TrechoClassificado> Aplicar(
        string texto,
        string linguagem,
        PerfilTipografia perfil,
        IReadOnlyList<RegiaoSintatica> regioes,
        CancellationToken cancelamento = default)
    {
        ArgumentNullException.ThrowIfNull(perfil);

        if (string.IsNullOrEmpty(texto) || perfil.RegrasManuais.Count == 0)
            return [];

        var regrasAtivas = perfil.RegrasManuais
            .Where(r => r.Ativa && r.AplicaSeALinguagem(linguagem))
            .Where(r => perfil.ObterCategoria(r.CategoriaId)?.Ativa == true)
            .OrderBy(r => r.Prioridade)
            .ToArray();

        if (regrasAtivas.Length == 0)
            return [];

        var trechos = new List<TrechoClassificado>();

        foreach (var regra in regrasAtivas)
        {
            if (cancelamento.IsCancellationRequested)
                return [];

            Regex expressao;
            try
            {
                expressao = ObterOuCompilar(regra.PadraoRegex, regra.IgnorarMaiusculas);
            }
            catch (ArgumentException erro)
            {
                Debug.WriteLine($"[Tipografia.RegraManual] Regex inválida em '{regra.Id}': {erro.Message}");
                continue;
            }

            try
            {
                foreach (Match correspondencia in expressao.Matches(texto))
                {
                    if (cancelamento.IsCancellationRequested)
                        return [];

                    var inicio = correspondencia.Index;
                    var comprimento = correspondencia.Length;

                    if (regra.GrupoCaptura != null)
                    {
                        var grupo = correspondencia.Groups[regra.GrupoCaptura];
                        if (!grupo.Success)
                            continue;

                        inicio = grupo.Index;
                        comprimento = grupo.Length;
                    }

                    if (comprimento <= 0)
                        continue;

                    var intervalo = new IntervaloTexto(inicio, comprimento);
                    if (!PermitidoNaRegiao(regra.Regiao, intervalo, regioes))
                        continue;

                    if (regra.MargemCaracteresAntes > 0 || regra.MargemCaracteresDepois > 0)
                    {
                        var inicioExpandido = Math.Max(0, intervalo.Inicio - regra.MargemCaracteresAntes);
                        var fimExpandido = Math.Min(texto.Length, intervalo.Fim + regra.MargemCaracteresDepois);
                        intervalo = IntervaloTexto.PorLimites(inicioExpandido, fimExpandido);
                    }

                    trechos.Add(new TrechoClassificado(
                        regra.CategoriaId,
                        intervalo,
                        OrigemClassificacao.RegraManual,
                        regra.Prioridade));
                }
            }
            catch (RegexMatchTimeoutException erro)
            {
                Debug.WriteLine($"[Tipografia.RegraManual] Timeout em '{regra.Id}': {erro.Message}");
            }
        }

        return trechos;
    }

    private Regex ObterOuCompilar(string padrao, bool ignorarMaiusculas) =>
        _cacheRegex.GetOrAdd((padrao, ignorarMaiusculas), static chave =>
        {
            var opcoes = RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline;
            if (chave.IgnorarMaiusculas)
                opcoes |= RegexOptions.IgnoreCase;

            return new Regex(chave.Padrao, opcoes, TempoLimiteRegex);
        });

    private static bool PermitidoNaRegiao(
        RegiaoCodigo regiaoExigida,
        IntervaloTexto candidato,
        IReadOnlyList<RegiaoSintatica> regioes)
    {
        if (regiaoExigida == RegiaoCodigo.Qualquer)
            return true;

        return regiaoExigida switch
        {
            RegiaoCodigo.Comentario => EstaContidoEm(candidato, RegiaoCodigo.Comentario, regioes),
            RegiaoCodigo.TextoLiteral => EstaContidoEm(candidato, RegiaoCodigo.TextoLiteral, regioes),
            RegiaoCodigo.Codigo => !CruzaAlgumaRegiaoNaoCodigo(candidato, regioes),
            _ => false
        };
    }

    private static bool EstaContidoEm(
        IntervaloTexto candidato,
        RegiaoCodigo tipoEsperado,
        IReadOnlyList<RegiaoSintatica> regioes)
    {
        for (var i = 0; i < regioes.Count; i++)
        {
            var regiao = regioes[i];
            if (regiao.Tipo == tipoEsperado && regiao.Intervalo.Contem(candidato))
                return true;
        }

        return false;
    }

    private static bool CruzaAlgumaRegiaoNaoCodigo(
        IntervaloTexto candidato,
        IReadOnlyList<RegiaoSintatica> regioes)
    {
        for (var i = 0; i < regioes.Count; i++)
        {
            var regiao = regioes[i];
            if (regiao.Tipo is RegiaoCodigo.Comentario or RegiaoCodigo.TextoLiteral &&
                regiao.Intervalo.Cruza(candidato.Inicio, candidato.Fim))
            {
                return true;
            }
        }

        return false;
    }
}

