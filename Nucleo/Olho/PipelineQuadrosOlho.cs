using System.Diagnostics;

namespace MaestriniDev.Nucleo.Olho;

internal readonly record struct PreviaQuadroOlho(QuadroCamera Quadro, AmostraRastreamento? Amostra);

internal readonly record struct ContadoresQuadrosOlho(int Locacoes, long EntradaSubstituida, long PreviaSubstituida,
    long AmostrasRejeitadas);

internal sealed class PipelineQuadrosOlho
{
    private static readonly TimeSpan IntervaloAnalise = TimeSpan.FromMilliseconds(50);

    private readonly object _sincronizacao = new();
    private readonly long _sessaoId;
    private readonly TimeProvider _relogio;
    private readonly CancellationToken _cancelamento;
    private SemaphoreSlim? _quadroDisponivel;
    private QuadroCamera? _entrada;
    private PreviaQuadroOlho? _previa;
    private long _sequencia;
    private int _locacoes;
    private long _entradaSubstituida;
    private long _previaSubstituida;
    private long _amostrasRejeitadas;
    private bool _encerrado;

    public PipelineQuadrosOlho(long sessaoId, TimeProvider relogio, IRastreadorMao? rastreador,
        CancellationToken cancelamento)
    {
        _sessaoId = sessaoId;
        _relogio = relogio;
        _cancelamento = cancelamento;
        if (rastreador is not null)
            AtivarRastreamento(rastreador);
    }

    public Task AnaliseEncerrada { get; private set; } = Task.CompletedTask;

    public bool AtivarRastreamento(IRastreadorMao rastreador)
    {
        lock (_sincronizacao)
        {
            if (_encerrado || _cancelamento.IsCancellationRequested || _quadroDisponivel is not null)
                return false;

            var disponivel = new SemaphoreSlim(_entrada is null ? 0 : 1, 1);
            _quadroDisponivel = disponivel;
            AnaliseEncerrada = Task.Run(() => AnalisarAsync(rastreador, disponivel));
            return true;
        }
    }

    public ContadoresQuadrosOlho Contadores
    {
        get
        {
            lock (_sincronizacao)
                return new ContadoresQuadrosOlho(Volatile.Read(ref _locacoes), _entradaSubstituida,
                    _previaSubstituida, _amostrasRejeitadas);
        }
    }

    public void Receber(int largura, int altura, int stride, byte[] pixels, long recebidoEm)
    {
        lock (_sincronizacao)
        {
            if (_encerrado || _cancelamento.IsCancellationRequested)
                return;

            var anterior = _entrada;
            var identidade = new IdentidadeQuadro(_sessaoId, ++_sequencia, recebidoEm);
            Interlocked.Increment(ref _locacoes);
            _entrada = new QuadroCamera(identidade, largura, altura, stride, pixels, LiberarLocacao);
            if (anterior is null)
            {
                _quadroDisponivel?.Release();
            }
            else
            {
                anterior.Dispose();
                _entradaSubstituida++;
            }
        }
    }

    private void LiberarLocacao() => Interlocked.Decrement(ref _locacoes);

    private async Task AnalisarAsync(IRastreadorMao rastreador, SemaphoreSlim disponivel)
    {
        long? inicioAnterior = null;
        try
        {
            while (true)
            {
                await disponivel.WaitAsync(_cancelamento).ConfigureAwait(false);
                if (inicioAnterior is long inicio)
                {
                    var minimo = TimeSpan.FromMilliseconds(1);
                    var restante = IntervaloAnalise - _relogio.GetElapsedTime(inicio);
                    while (restante > TimeSpan.Zero)
                    {
                        await Task.Delay(restante < minimo ? minimo : restante,
                            _relogio, _cancelamento).ConfigureAwait(false);
                        restante = IntervaloAnalise - _relogio.GetElapsedTime(inicio);
                    }
                }

                QuadroCamera quadro;
                lock (_sincronizacao)
                {
                    if (_encerrado || _cancelamento.IsCancellationRequested || _entrada is null)
                        return;

                    quadro = _entrada;
                    _entrada = null;
                    inicioAnterior = _relogio.GetTimestamp();
                }

                await AnalisarQuadroAsync(rastreador, quadro).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_cancelamento.IsCancellationRequested)
        {
        }
        finally
        {
            Invalidar();
            disponivel.Dispose();
        }
    }

    private async Task AnalisarQuadroAsync(IRastreadorMao rastreador, QuadroCamera quadro)
    {
        bool transferido = false;
        try
        {
            AmostraRastreamento amostra;
            try
            {
                amostra = await rastreador.RastrearAsync(quadro, _cancelamento).ConfigureAwait(false);
            }
            catch (Exception erro)
            {
                if (_cancelamento.IsCancellationRequested)
                    return;

                Trace.TraceWarning("Olho, sessão {0}: falha de rastreamento (0x{1:X8}).", _sessaoId, erro.HResult);
                amostra = new AmostraRastreamento(quadro.Identidade, EstadoAmostra.Falha);
            }

            lock (_sincronizacao)
            {
                if (_encerrado || _cancelamento.IsCancellationRequested)
                    return;

                if (_previa is { } anterior)
                {
                    anterior.Quadro.Dispose();
                    _previaSubstituida++;
                }

                _previa = new PreviaQuadroOlho(quadro, ValidarAmostra(quadro, amostra));
                transferido = true;
            }
        }
        finally
        {
            if (!transferido)
                quadro.Dispose();
        }
    }

    public PreviaQuadroOlho? RetirarPrevia()
    {
        lock (_sincronizacao)
        {
            if (_quadroDisponivel is null && _entrada is { } quadro)
            {
                _entrada = null;
                return new PreviaQuadroOlho(quadro, null);
            }

            var previa = _previa;
            _previa = null;
            if (previa is { Amostra: { } amostra } pronta && Expirou(amostra.Identidade.RecebidoEm))
            {
                _amostrasRejeitadas++;
                return pronta with { Amostra = null };
            }

            return previa;
        }
    }

    internal bool Expirou(long recebidoEm) => !ConfiguracaoOlho.AmostraFresca(_relogio, recebidoEm);

    private AmostraRastreamento? ValidarAmostra(QuadroCamera quadro, AmostraRastreamento amostra)
    {
        if (amostra.Identidade == quadro.Identidade && !Expirou(amostra.Identidade.RecebidoEm) && (amostra.Estado switch
        {
            EstadoAmostra.Valida => amostra.Marcacao is not null,
            EstadoAmostra.SemMao or EstadoAmostra.Ambigua or EstadoAmostra.Falha => true,
            _ => false
        }))
            return amostra;

        _amostrasRejeitadas++;
        return null;
    }

    public void Invalidar()
    {
        lock (_sincronizacao)
        {
            _encerrado = true;
            _entrada?.Dispose();
            _entrada = null;
            _previa?.Quadro.Dispose();
            _previa = null;
        }
    }
}
