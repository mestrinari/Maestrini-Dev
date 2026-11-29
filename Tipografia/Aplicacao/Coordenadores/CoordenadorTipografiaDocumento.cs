using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Entidades;

namespace MaestriniDev.Tipografia.Aplicacao.Coordenadores;

/// <summary>
/// Mantém uma análise assíncrona ativa e uma solicitação pendente por editor.
/// </summary>
public sealed class CoordenadorTipografiaDocumento : IDisposable
{
    private readonly ServicoClassificacaoTipografia _servicoClassificacao;
    private readonly OpcoesCoordenadorTipografia _opcoes;
    private readonly object _trava = new();
    private readonly object _travaClassificacao = new();
    private readonly Timer _temporizadorDebounce;

    private Solicitacao? _solicitacaoAtual;
    private Solicitacao? _pendente;
    private CancellationTokenSource? _cancelamentoAtivo;
    private Task? _encerramentoCancelamento;
    private PerfilTipografia _perfilAtual;
    private PerfilTipografia _perfilAnalise;
    private ResultadoClassificacao _ultimoResultado = ResultadoClassificacao.Vazio;
    private long _ultimaVersaoSolicitada = long.MinValue;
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
        _perfilAnalise = perfilInicial.Clonar(perfilInicial.Nome);
        _opcoes = opcoes ?? OpcoesCoordenadorTipografia.Padrao;
        _temporizadorDebounce = new Timer(AoDispararDebounce);
    }

    public void DefinirPerfil(PerfilTipografia novoPerfil, InstantaneoDocumento? documentoAtual = null)
    {
        ArgumentNullException.ThrowIfNull(novoPerfil);
        ResultadoClassificacao? resultado = null;
        lock (_trava)
        {
            if (_descartado || (documentoAtual != null && documentoAtual.Versao < _ultimaVersaoSolicitada))
                return;

            var novoInstantaneoPerfil = novoPerfil.Clonar(novoPerfil.Nome);
            var manterAnalise = _perfilAnalise.TemMesmaConfiguracaoDeAnalise(novoInstantaneoPerfil)
                && (documentoAtual == null || _solicitacaoAtual?.Documento == documentoAtual);
            _perfilAnalise = novoInstantaneoPerfil;
            _perfilAtual = novoPerfil;

            if (manterAnalise)
                return;

            if (documentoAtual == null)
                Invalidar();
            else
                resultado = Agendar(documentoAtual, TimeSpan.Zero);
        }

        Notificar(resultado);
    }

    public void SolicitarAtualizacao(InstantaneoDocumento documento, bool imediata = false)
    {
        ArgumentNullException.ThrowIfNull(documento);
        ResultadoClassificacao? resultado;
        lock (_trava)
        {
            if (_descartado || documento.Versao < _ultimaVersaoSolicitada)
                return;

            var atraso = imediata ? TimeSpan.Zero : _opcoes.AtrasoAnalise;
            resultado = Agendar(documento, atraso);
        }

        Notificar(resultado);
    }

    public ResultadoClassificacao ClassificarSincrono(InstantaneoDocumento documento)
    {
        ArgumentNullException.ThrowIfNull(documento);
        Solicitacao solicitacao;
        lock (_trava)
        {
            if (_descartado || documento.Versao < _ultimaVersaoSolicitada)
                return ResultadoClassificacao.Vazio;

            solicitacao = Registrar(documento, TimeSpan.Zero);
        }

        ResultadoClassificacao resultado;
        try
        {
            resultado = documento.Texto.Length > _opcoes.LimiteCaracteres
                ? CriarResultadoVazio(documento)
                : Classificar(solicitacao, CancellationToken.None);
        }
        catch
        {
            AbandonarSeAtual(solicitacao);
            throw;
        }
        Publicar(solicitacao, resultado);
        return resultado;
    }

    public bool EhResultadoAtual(ResultadoClassificacao resultado)
    {
        lock (_trava)
            return !_descartado && ReferenceEquals(_ultimoResultado, resultado);
    }

    // Os métodos de agendamento e invalidação são chamados com _trava adquirida.
    private Solicitacao Registrar(InstantaneoDocumento documento, TimeSpan atraso)
    {
        Invalidar();
        _ultimaVersaoSolicitada = documento.Versao;
        var momentoAnalise = Environment.TickCount64 + (long)Math.Max(0, atraso.TotalMilliseconds);
        return _solicitacaoAtual = new Solicitacao(documento, _perfilAnalise, momentoAnalise);
    }

    private ResultadoClassificacao? Agendar(InstantaneoDocumento documento, TimeSpan atraso)
    {
        var solicitacao = Registrar(documento, atraso);
        if (documento.Texto.Length > _opcoes.LimiteCaracteres)
            return _ultimoResultado = CriarResultadoVazio(documento);

        _pendente = solicitacao;
        ProgramarDebounce();
        return null;
    }

    private void Invalidar()
    {
        _solicitacaoAtual = null;
        _pendente = null;
        _ultimoResultado = ResultadoClassificacao.Vazio;
        _temporizadorDebounce.Change(Timeout.Infinite, Timeout.Infinite);
        if (_cancelamentoAtivo != null)
            _encerramentoCancelamento ??= _cancelamentoAtivo.CancelAsync();
    }

    private void ProgramarDebounce()
    {
        if (_pendente != null && _cancelamentoAtivo == null)
        {
            var atraso = Math.Max(0, _pendente.MomentoAnalise - Environment.TickCount64);
            _temporizadorDebounce.Change(Math.Min(atraso, int.MaxValue), Timeout.Infinite);
        }
    }

    private void AoDispararDebounce(object? estado)
    {
        Solicitacao solicitacao;
        CancellationTokenSource cancelamento;
        lock (_trava)
        {
            if (_descartado || _cancelamentoAtivo != null || _pendente == null)
                return;

            if (_pendente.MomentoAnalise > Environment.TickCount64)
            {
                ProgramarDebounce();
                return;
            }

            solicitacao = _pendente;
            _pendente = null;
            _cancelamentoAtivo = cancelamento = new CancellationTokenSource();
        }

        _ = ExecutarAsync(solicitacao, cancelamento);
    }

    private async Task ExecutarAsync(Solicitacao solicitacao, CancellationTokenSource cancelamento)
    {
        try
        {
            var resultado = Classificar(solicitacao, cancelamento.Token);
            if (!cancelamento.IsCancellationRequested)
                Publicar(solicitacao, resultado);
        }
        catch (OperationCanceledException) when (cancelamento.IsCancellationRequested)
        {
        }
        catch (Exception erro)
        {
            AbandonarSeAtual(solicitacao);
            Trace.TraceError("A classificação tipográfica falhou: {0}", erro);
        }
        finally
        {
            Task? encerramento;
            lock (_trava)
            {
                encerramento = _encerramentoCancelamento;
                _encerramentoCancelamento = null;
                _cancelamentoAtivo = null;
                if (!_descartado)
                    ProgramarDebounce();
            }

            try
            {
                if (encerramento != null)
                    await encerramento.ConfigureAwait(false);
            }
            catch (Exception erro)
            {
                Trace.TraceError("O cancelamento da classificação tipográfica falhou: {0}", erro);
            }
            finally
            {
                cancelamento.Dispose();
            }
        }
    }

    private ResultadoClassificacao Classificar(Solicitacao solicitacao, CancellationToken cancelamento)
    {
        lock (_travaClassificacao)
        {
            cancelamento.ThrowIfCancellationRequested();
            return _servicoClassificacao.Classificar(solicitacao.Documento, solicitacao.Perfil, cancelamento);
        }
    }

    private void Publicar(Solicitacao solicitacao, ResultadoClassificacao resultado)
    {
        lock (_trava)
        {
            if (!ReferenceEquals(solicitacao, _solicitacaoAtual))
                return;

            _ultimoResultado = resultado;
        }

        Notificar(resultado);
    }

    private void AbandonarSeAtual(Solicitacao solicitacao)
    {
        lock (_trava)
        {
            if (ReferenceEquals(solicitacao, _solicitacaoAtual) && ReferenceEquals(_ultimoResultado, ResultadoClassificacao.Vazio))
                _solicitacaoAtual = null;
        }
    }

    private void Notificar(ResultadoClassificacao? resultado)
    {
        if (resultado != null && EhResultadoAtual(resultado))
            ClassificacaoAtualizada?.Invoke(this, resultado);
    }

    private static ResultadoClassificacao CriarResultadoVazio(InstantaneoDocumento documento) =>
        new(documento.Versao, documento.Linguagem, [], []);

    public void Dispose()
    {
        lock (_trava)
        {
            if (_descartado)
                return;

            _descartado = true;
            Invalidar();
            _temporizadorDebounce.Dispose();
        }
    }

    private sealed record Solicitacao(InstantaneoDocumento Documento, PerfilTipografia Perfil, long MomentoAnalise);
}
