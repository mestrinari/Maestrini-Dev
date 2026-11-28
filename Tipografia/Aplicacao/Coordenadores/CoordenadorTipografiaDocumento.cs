using System;
using System.Threading;
using System.Threading.Tasks;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Entidades;

namespace MaestriniDev.Tipografia.Aplicacao.Coordenadores;

/// <summary>
/// Coordena a análise assíncrona de um documento:
/// - Debounce configurável durante a digitação
/// - Execução fora da thread de interface
/// - Cancelamento automático de análises obsoletas
/// - Validação por versão para nunca sobrescrever edições mais recentes
/// </summary>
public sealed class CoordenadorTipografiaDocumento : IDisposable
{
    private readonly ServicoClassificacaoTipografia _servicoClassificacao;
    private readonly OpcoesCoordenadorTipografia _opcoes;
    private readonly object _trava = new();
    private readonly Timer _temporizadorDebounce;

    private CancellationTokenSource? _cancelamentoAtual;
    private InstantaneoDocumento? _documentoPendente;
    private PerfilTipografia _perfilAtual;
    private ResultadoClassificacao _ultimoResultado = ResultadoClassificacao.Vazio;
    private long _ultimaVersaoSolicitada;
    private bool _descartado;

    public event EventHandler<ResultadoClassificacao>? ClassificacaoAtualizada;

    public PerfilTipografia PerfilAtual
    {
        get { lock (_trava) return _perfilAtual; }
    }

    public ResultadoClassificacao UltimoResultado
    {
        get { lock (_trava) return _ultimoResultado; }
    }

    public CoordenadorTipografiaDocumento(
        ServicoClassificacaoTipografia servicoClassificacao,
        PerfilTipografia perfilInicial,
        OpcoesCoordenadorTipografia? opcoes = null)
    {
        ArgumentNullException.ThrowIfNull(servicoClassificacao);
        ArgumentNullException.ThrowIfNull(perfilInicial);

        _servicoClassificacao = servicoClassificacao;
        _perfilAtual = perfilInicial;
        _opcoes = opcoes ?? OpcoesCoordenadorTipografia.Padrao;
        _temporizadorDebounce = new Timer(AoDispararDebounce, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// Troca o perfil ativo (ex.: de um perfil padrão para um perfil criado do zero)
    /// e opcionalmente dispara uma nova classificação imediata.
    /// </summary>
    public void DefinirPerfil(PerfilTipografia novoPerfil, InstantaneoDocumento? documentoAtual = null)
    {
        ArgumentNullException.ThrowIfNull(novoPerfil);

        lock (_trava)
        {
            _perfilAtual = novoPerfil;
        }

        if (documentoAtual != null)
            SolicitarAtualizacao(documentoAtual, imediata: true);
    }

    /// <summary>
    /// Agenda a análise do documento em segundo plano, cancelando cooperativamente qualquer análise anterior
    /// (sem lançar OperationCanceledException / TaskCanceledException durante a digitação).
    /// </summary>
    public void SolicitarAtualizacao(InstantaneoDocumento documento, bool imediata = false)
    {
        ArgumentNullException.ThrowIfNull(documento);

        if (_descartado)
            return;

        if (documento.Texto.Length > _opcoes.LimiteCaracteres)
        {
            PublicarResultado(new ResultadoClassificacao(documento.Versao, documento.Linguagem, [], []), documento.Versao);
            return;
        }

        lock (_trava)
        {
            if (_descartado)
                return;

            _ultimaVersaoSolicitada = documento.Versao;
            _documentoPendente = documento;

            _cancelamentoAtual?.Cancel();
            _cancelamentoAtual?.Dispose();
            _cancelamentoAtual = new CancellationTokenSource();

            var atraso = imediata || _opcoes.AtrasoAnalise <= TimeSpan.Zero
                ? TimeSpan.Zero
                : _opcoes.AtrasoAnalise;

            _temporizadorDebounce.Change(atraso, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Executa a classificação de forma síncrona (útil em testes ou carga inicial pequena).
    /// </summary>
    public ResultadoClassificacao ClassificarSincrono(InstantaneoDocumento documento)
    {
        ArgumentNullException.ThrowIfNull(documento);

        PerfilTipografia perfilSnapshot;
        lock (_trava)
        {
            _ultimaVersaoSolicitada = documento.Versao;
            perfilSnapshot = _perfilAtual;
        }

        var resultado = _servicoClassificacao.Classificar(documento, perfilSnapshot);
        PublicarResultado(resultado, documento.Versao);
        return resultado;
    }

    private void AoDispararDebounce(object? estado)
    {
        InstantaneoDocumento? documento;
        PerfilTipografia perfil;
        CancellationToken cancelamento;

        lock (_trava)
        {
            if (_descartado || _documentoPendente == null || _cancelamentoAtual == null)
                return;

            documento = _documentoPendente;
            _documentoPendente = null;
            perfil = _perfilAtual;
            cancelamento = _cancelamentoAtual.Token;
        }

        if (cancelamento.IsCancellationRequested)
            return;

        _ = Task.Run(() =>
        {
            if (cancelamento.IsCancellationRequested)
                return;

            var resultado = _servicoClassificacao.Classificar(documento, perfil, cancelamento);

            if (cancelamento.IsCancellationRequested)
                return;

            PublicarResultado(resultado, documento.Versao);
        });
    }

    private void PublicarResultado(ResultadoClassificacao resultado, long versaoEsperada)
    {
        lock (_trava)
        {
            if (_descartado || versaoEsperada < _ultimaVersaoSolicitada)
                return;

            _ultimoResultado = resultado;
        }

        ClassificacaoAtualizada?.Invoke(this, resultado);
    }

    public void Dispose()
    {
        lock (_trava)
        {
            if (_descartado)
                return;

            _descartado = true;
            _documentoPendente = null;
            _temporizadorDebounce.Dispose();
            _cancelamentoAtual?.Cancel();
            _cancelamentoAtual?.Dispose();
            _cancelamentoAtual = null;
        }
    }
}

