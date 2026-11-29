using System;
using System.Collections.Generic;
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

    private static readonly TimeSpan OrcamentoAnalise = TimeSpan.FromMilliseconds(500);
    internal const int LimiteCacheRegex = 128;
    internal const int LimiteTrechos = 10_000;
    private readonly object _travaCache = new();
    private readonly Dictionary<(string Padrao, bool IgnorarMaiusculas), Regex> _cacheRegex = new();
    private readonly Queue<(string Padrao, bool IgnorarMaiusculas)> _ordemCache = new();
    private readonly Func<Regex, string, IEnumerable<Match>> _encontrar;
    private readonly TimeProvider _relogio;

    public MotorRegrasManuaisRegex() : this(static (regex, texto) => regex.Matches(texto)) { }

    internal MotorRegrasManuaisRegex(Func<Regex, string, IEnumerable<Match>> encontrar, TimeProvider? relogio = null)
    {
        _encontrar = encontrar;
        _relogio = relogio ?? TimeProvider.System;
    }

    internal int QuantidadeExpressoesEmCache
    {
        get { lock (_travaCache) return _cacheRegex.Count; }
    }

    public IReadOnlyList<TrechoClassificado> Aplicar(
        string texto,
        string linguagem,
        PerfilTipografia perfil,
        IReadOnlyList<RegiaoSintatica>? regioes,
        CancellationToken cancelamento = default) =>
        AplicarComDiagnosticos(texto, linguagem, perfil, regioes, cancelamento).Trechos;

    public ResultadoRegrasManuais AplicarComDiagnosticos(
        string texto,
        string linguagem,
        PerfilTipografia perfil,
        IReadOnlyList<RegiaoSintatica>? regioes,
        CancellationToken cancelamento = default)
    {
        ArgumentNullException.ThrowIfNull(perfil);

        if (string.IsNullOrEmpty(texto) || perfil.RegrasManuais.Count == 0)
            return ResultadoRegrasManuais.Vazio;

        var inicioAnalise = _relogio.GetTimestamp();
        bool SemTempo() => _relogio.GetElapsedTime(inicioAnalise) >= OrcamentoAnalise;

        var regrasAtivas = perfil.RegrasManuais
            .Where(r => r.Ativa && r.AplicaSeALinguagem(linguagem))
            .Where(r => perfil.ObterCategoria(r.CategoriaId)?.Ativa == true)
            .OrderByDescending(r => r.Prioridade)
            .ToArray();

        if (regrasAtivas.Length == 0)
            return ResultadoRegrasManuais.Vazio;

        var trechos = new List<TrechoClassificado>();
        var diagnosticos = new List<DiagnosticoRegraManual>();

        foreach (var regra in regrasAtivas)
        {
            if (cancelamento.IsCancellationRequested) return ResultadoRegrasManuais.Vazio;
            if (SemTempo())
            {
                diagnosticos.Add(new(regra.Id, MotivoDiagnosticoRegra.OrcamentoDaAnalise));
                break;
            }

            if (regioes == null && regra.Regiao != RegiaoCodigo.Qualquer)
            {
                diagnosticos.Add(new(regra.Id, MotivoDiagnosticoRegra.RegioesIndisponiveis));
                continue;
            }

            Regex expressao;
            try
            {
                expressao = ObterOuCompilar(regra.PadraoRegex, regra.IgnorarMaiusculas);
            }
            catch (ArgumentException)
            {
                diagnosticos.Add(new(regra.Id, MotivoDiagnosticoRegra.ExpressaoInvalida));
                continue;
            }

            if (regra.GrupoCaptura is { } grupoConfigurado && expressao.GroupNumberFromName(grupoConfigurado) < 0)
            {
                diagnosticos.Add(new(regra.Id, MotivoDiagnosticoRegra.GrupoCapturaInexistente));
                continue;
            }

            var primeiroTrechoDaRegra = trechos.Count;
            try
            {
                using var correspondencias = _encontrar(expressao, texto).GetEnumerator();
                while (!SemTempo())
                {
                    if (cancelamento.IsCancellationRequested) return ResultadoRegrasManuais.Vazio;
                    if (!correspondencias.MoveNext()) break;
                    if (cancelamento.IsCancellationRequested) return ResultadoRegrasManuais.Vazio;
                    if (SemTempo()) break;

                    var correspondencia = correspondencias.Current;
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
                    var limites = ObterLimites(regra.Regiao, intervalo, regioes ?? [], texto.Length);
                    if (limites is not IntervaloTexto regiao)
                        continue;

                    var inicioExpandido = intervalo.Inicio - Math.Min(regra.MargemCaracteresAntes, intervalo.Inicio - regiao.Inicio);
                    var fimExpandido = intervalo.Fim + Math.Min(regra.MargemCaracteresDepois, regiao.Fim - intervalo.Fim);
                    intervalo = IntervaloTexto.PorLimites(inicioExpandido, fimExpandido);

                    trechos.Add(new TrechoClassificado(
                        regra.CategoriaId,
                        intervalo,
                        OrigemClassificacao.RegraManual,
                        regra.Prioridade) { RegraId = regra.Id });

                    if (trechos.Count == LimiteTrechos)
                    {
                        diagnosticos.Add(new(regra.Id, MotivoDiagnosticoRegra.LimiteDeTrechos));
                        return Concluir();
                    }
                }
                if (cancelamento.IsCancellationRequested) return ResultadoRegrasManuais.Vazio;
                if (SemTempo())
                {
                    trechos.RemoveRange(primeiroTrechoDaRegra, trechos.Count - primeiroTrechoDaRegra);
                    diagnosticos.Add(new(regra.Id, MotivoDiagnosticoRegra.OrcamentoDaAnalise));
                    return Concluir();
                }
            }
            catch (RegexMatchTimeoutException)
            {
                trechos.RemoveRange(primeiroTrechoDaRegra, trechos.Count - primeiroTrechoDaRegra);
                diagnosticos.Add(new(regra.Id, MotivoDiagnosticoRegra.TempoLimiteDaRegra));
            }
        }

        return Concluir();

        ResultadoRegrasManuais Concluir() => cancelamento.IsCancellationRequested
            ? ResultadoRegrasManuais.Vazio : new(trechos, diagnosticos);
    }

    private Regex ObterOuCompilar(string padrao, bool ignorarMaiusculas)
    {
        var chave = (padrao, ignorarMaiusculas);
        lock (_travaCache)
        {
            if (_cacheRegex.TryGetValue(chave, out var existente)) return existente;

            var opcoes = RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline;
            if (ignorarMaiusculas) opcoes |= RegexOptions.IgnoreCase;
            var expressao = new Regex(padrao, opcoes, TempoLimiteRegex);

            if (_cacheRegex.Count == LimiteCacheRegex)
                _cacheRegex.Remove(_ordemCache.Dequeue());
            _cacheRegex.Add(chave, expressao);
            _ordemCache.Enqueue(chave);
            return expressao;
        }
    }

    private static IntervaloTexto? ObterLimites(
        RegiaoCodigo tipo,
        IntervaloTexto candidato,
        IReadOnlyList<RegiaoSintatica> regioes,
        int comprimentoTexto)
    {
        if (tipo == RegiaoCodigo.Qualquer)
            return new IntervaloTexto(0, comprimentoTexto);

        if (tipo is RegiaoCodigo.Comentario or RegiaoCodigo.TextoLiteral)
        {
            foreach (var regiao in regioes)
            {
                if (regiao.Tipo == tipo && regiao.Intervalo.Contem(candidato))
                    return regiao.Intervalo;
            }

            return null;
        }

        if (tipo != RegiaoCodigo.Codigo)
            return null;

        var inicio = 0;
        var fim = comprimentoTexto;
        foreach (var regiao in regioes)
        {
            if (regiao.Tipo is not (RegiaoCodigo.Comentario or RegiaoCodigo.TextoLiteral))
                continue;

            var intervalo = regiao.Intervalo;
            if (intervalo.Cruza(candidato.Inicio, candidato.Fim))
                return null;

            if (intervalo.Fim <= candidato.Inicio)
                inicio = Math.Max(inicio, intervalo.Fim);
            else if (intervalo.Inicio >= candidato.Fim)
                fim = Math.Min(fim, intervalo.Inicio);
        }

        return IntervaloTexto.PorLimites(inicio, fim);
    }
}
