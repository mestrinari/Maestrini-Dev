using System.Diagnostics;

namespace MaestriniDev.Nucleo.Olho;

internal readonly record struct PreviaQuadroOlho(QuadroCamera Quadro, AmostraRastreamento? Amostra,
    MedicaoAmostraOlho? Medicao = null);
internal readonly record struct MedicaoAmostraOlho(long InicioAnalise, bool ControleAtivo);
internal readonly record struct InterrupcoesRastreamentoOlho(IdentidadeQuadro? Pausa, AmostraRastreamento? Desarme,
    MotivoParadaCursorOlho MotivoPausa = MotivoParadaCursorOlho.SemMao);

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
    private TesteFundoOlho? _testeFundo;
    private InterrupcoesRastreamentoOlho _interrupcoes;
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
        Metricas = new MetricasSessaoOlho(relogio);
        if (rastreador is not null)
            AtivarRastreamento(rastreador);
    }

    public Task AnaliseEncerrada { get; private set; } = Task.CompletedTask;
    public MetricasSessaoOlho Metricas { get; }

    internal TesteFundoOlho IniciarTesteFundo()
    {
        lock (_sincronizacao)
        {
            _testeFundo?.Interromper();
            return _testeFundo = new TesteFundoOlho(_relogio);
        }
    }

    internal void InvalidarTesteFundo()
    {
        lock (_sincronizacao)
        {
            _testeFundo?.Interromper();
            _testeFundo = null;
        }
    }
    public long UltimaSequencia
    {
        get { lock (_sincronizacao) return _sequencia; }
    }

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
            Metricas.Receber(anterior is not null, Volatile.Read(ref _locacoes));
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

                await AnalisarQuadroAsync(rastreador, quadro, inicioAnterior.Value).ConfigureAwait(false);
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

    private async Task AnalisarQuadroAsync(IRastreadorMao rastreador, QuadroCamera quadro, long inicio)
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
                Metricas.RegistrarErro("Rastreamento", erro.HResult);
                amostra = new AmostraRastreamento(quadro.Identidade, EstadoAmostra.Falha);
            }
            long fim = _relogio.GetTimestamp();

            lock (_sincronizacao)
            {
                if (_encerrado || _cancelamento.IsCancellationRequested)
                    return;

                _testeFundo?.Registrar(quadro.Identidade, amostra);
                if (_previa is { } anterior)
                {
                    if (anterior.Medicao is { } medicaoAnterior && Expirou(anterior.Quadro.Identidade.RecebidoEm))
                        Metricas.DescartarPorAtraso(medicaoAnterior.InicioAnalise, medicaoAnterior.ControleAtivo);
                    anterior.Quadro.Dispose();
                    _previaSubstituida++;
                    Metricas.SubstituirPrevia();
                }

                bool marcacaoValida = amostra.Identidade == quadro.Identidade && amostra.Marcacao is not null;
                bool controleAtivo = Metricas.Analisar(amostra.Estado, inicio, fim, marcacaoValida);
                MedicaoAmostraOlho? medicao = marcacaoValida ? new(inicio, controleAtivo) : null;
                var validada = ValidarAmostra(quadro, amostra);
                if (medicao is { } vencida && validada is null)
                {
                    Metricas.DescartarPorAtraso(vencida.InicioAnalise, vencida.ControleAtivo);
                    medicao = null;
                }
                // A prévia é substituível. Interrupções de segurança sobrevivem à troca do quadro exibido.
                if (amostra.Identidade == quadro.Identidade && amostra.Estado is EstadoAmostra.Ambigua or EstadoAmostra.Falha)
                    _interrupcoes = _interrupcoes with { Desarme = amostra };
                else if (validada?.Marcacao is null)
                    _interrupcoes = _interrupcoes with { Pausa = quadro.Identidade, MotivoPausa = marcacaoValida
                        ? MotivoParadaCursorOlho.AmostraVencida : MotivoParadaCursorOlho.SemMao };

                _previa = new PreviaQuadroOlho(quadro, validada, medicao);
                transferido = true;
            }
        }
        finally
        {
            if (!transferido)
                quadro.Dispose();
        }
    }

    public PreviaQuadroOlho? RetirarPrevia() => RetirarPrevia(out _);

    public PreviaQuadroOlho? RetirarPrevia(out InterrupcoesRastreamentoOlho interrupcoes)
    {
        lock (_sincronizacao)
        {
            interrupcoes = _interrupcoes;
            _interrupcoes = default;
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
                if (pronta.Medicao is { } vencida)
                    Metricas.DescartarPorAtraso(vencida.InicioAnalise, vencida.ControleAtivo);
                return pronta with { Amostra = null, Medicao = null };
            }

            return previa;
        }
    }

    public bool TentarExecutarSemInterrupcao(IdentidadeQuadro identidade, Func<bool> executar)
    {
        lock (_sincronizacao)
        {
            if (_encerrado || identidade.SessaoId != _sessaoId ||
                _interrupcoes.Pausa?.Sequencia > identidade.Sequencia ||
                _interrupcoes.Desarme?.Identidade.Sequencia > identidade.Sequencia)
                return false;

            return executar();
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
            _interrupcoes = default;
            _testeFundo?.Interromper();
            _testeFundo = null;
        }
    }
}
