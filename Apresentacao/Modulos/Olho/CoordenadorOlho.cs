using System.Diagnostics;
using System.Windows.Threading;
using MaestriniDev.Infraestrutura.Camera;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal enum EstadoCapturaOlho { Parada, Iniciando, Capturando, Parando, Falha }

internal sealed class CoordenadorOlho
{
    internal static readonly TimeSpan TempoPrimeiroQuadro = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan TempoSemQuadro = TimeSpan.FromSeconds(2);
    private static long _proximoId;

    private readonly IServicoCameraOlho _camera;
    private readonly TimeProvider _relogio;
    private readonly DispatcherTimer _temporizador;
    private readonly RenderizadorPreviaOlho _previa;
    private readonly IRastreadorMao? _rastreador;
    private readonly Func<CancellationToken, Task<IRastreadorMao>>? _prepararRastreador;
    private Sessao? _sessao;
    private TaskCompletionSource? _parada;
    private long? _recebimentoDaMarcacao;

    public CoordenadorOlho(IServicoCameraOlho camera, RenderizadorPreviaOlho previa, Dispatcher dispatcher,
        TimeProvider relogio, IRastreadorMao? rastreador = null,
        Func<CancellationToken, Task<IRastreadorMao>>? prepararRastreador = null)
    {
        _camera = camera;
        _previa = previa;
        _relogio = relogio;
        _rastreador = rastreador;
        _prepararRastreador = prepararRastreador;
        Calibracao = new CalibracaoJanelaOlho(relogio);
        _temporizador = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(34)
        };
        _temporizador.Tick += async (_, _) => await AtualizarAsync();
    }

    public EstadoCapturaOlho Estado { get; private set; }
    public string Detalhe { get; private set; } = "";
    public string DetalheRastreamento { get; private set; } = "";
    public CalibracaoJanelaOlho Calibracao { get; }
    public bool Ocupado => _sessao is not null || _parada is not null;
    public bool RastreamentoAtivo => Estado == EstadoCapturaOlho.Capturando &&
        (_rastreador is not null || _sessao?.RastreadorPreparado is not null);
    public bool PodeRastrear => Estado == EstadoCapturaOlho.Capturando && _prepararRastreador is not null &&
        _sessao is { PreparandoRastreador: false, RastreadorPreparado: null };
    public event Action? EstadoMudou;

    public void Iniciar(CameraOlho camera)
    {
        _temporizador.Dispatcher.VerifyAccess();
        if (Ocupado)
            return;

        var sessao = new Sessao(Interlocked.Increment(ref _proximoId), _relogio, _rastreador);
        _sessao = sessao;
        sessao.Abertura = AbrirAsync(camera, sessao);
        Calibracao.IniciarSessao(sessao.Id);
        PublicarEstado(EstadoCapturaOlho.Iniciando);
        _temporizador.Start();
    }

    public Task RastrearMaoAsync()
    {
        _temporizador.Dispatcher.VerifyAccess();
        if (!PodeRastrear || _sessao is not { } sessao || _prepararRastreador is not { } preparar)
            return Task.CompletedTask;

        sessao.PreparandoRastreador = true;
        sessao.Preparacao = PrepararRastreadorAsync(sessao, preparar);
        PublicarRastreamento("Preparando rastreamento…");
        return sessao.Preparacao;
    }

    private async Task PrepararRastreadorAsync(Sessao sessao, Func<CancellationToken, Task<IRastreadorMao>> preparar)
    {
        await Dispatcher.Yield();
        var cancelamento = sessao.Cancelamento.Token;
        try
        {
            cancelamento.ThrowIfCancellationRequested();
            var rastreador = await preparar(cancelamento);
            if (ReferenceEquals(_sessao, sessao) && sessao.Pipeline.AtivarRastreamento(rastreador))
            {
                sessao.RastreadorPreparado = rastreador;
                sessao.PreparandoRastreador = false;
                PublicarRastreamento("Procurando mão…");
            }
            else
            {
                (rastreador as IDisposable)?.Dispose();
            }
        }
        catch (Exception erro)
        {
            if (!ReferenceEquals(_sessao, sessao))
                return;

            sessao.PreparandoRastreador = false;
            Trace.TraceWarning("Olho, sessão {0}: falha ao preparar o rastreamento. {1}", sessao.Id, erro);
            PublicarRastreamento($"Rastreamento indisponível. {erro.Message}");
        }
    }

    private async Task<ICapturaCameraOlho> AbrirAsync(CameraOlho camera, Sessao sessao)
    {
        var captura = await _camera.AbrirAsync(camera, sessao.Receber, sessao.SinalizarFalha, sessao.Cancelamento.Token);
        sessao.MarcarLeitorIniciado();
        Trace.TraceInformation("Olho, sessão {0}: câmera {1}, formato negociado {2}.", sessao.Id, camera.Nome, captura.Formato);
        return captura;
    }

    internal async Task AtualizarAsync()
    {
        _temporizador.Dispatcher.VerifyAccess();
        if (_sessao is not { } sessao)
            return;

        if (sessao.Abertura.IsFaulted || sessao.Abertura.IsCanceled)
        {
            await EncerrarAsync(sessao.Abertura.Exception?.GetBaseException() ?? new OperationCanceledException());
            return;
        }

        var (previa, falha, recebeuQuadro) = sessao.LerPrevia(sessao.Abertura.IsCompletedSuccessfully);
        if (falha is not null)
        {
            await EncerrarAsync(falha);
            return;
        }

        if (_recebimentoDaMarcacao is long recebidoEm && sessao.Pipeline.Expirou(recebidoEm))
        {
            _previa.LimparMarcacao();
            _recebimentoDaMarcacao = null;
            if (sessao.RastreadorPreparado is not null)
                PublicarRastreamento("Procurando mão…");
        }

        Calibracao.Expirar();

        if (previa is not { } disponivel)
        {
            if (recebeuQuadro && Estado == EstadoCapturaOlho.Iniciando)
                PublicarEstado(EstadoCapturaOlho.Capturando, sessao.Abertura.Result.Formato);
            return;
        }

        try
        {
            using var quadro = disponivel.Quadro;
            var amostra = disponivel.Amostra;
            _previa.Exibir(quadro, amostra);
            Calibracao.Receber(amostra);
            _recebimentoDaMarcacao = amostra?.Marcacao is not null ? quadro.Identidade.RecebidoEm : null;
            string detalhe = $"{sessao.Abertura.Result.Formato} · Prévia {quadro.Largura} × {quadro.Altura}";
            if (Estado != EstadoCapturaOlho.Capturando || Detalhe != detalhe)
                PublicarEstado(EstadoCapturaOlho.Capturando, detalhe);
            if (sessao.RastreadorPreparado is not null)
            {
                PublicarRastreamento(amostra?.Estado switch
                {
                    EstadoAmostra.Valida => "Indicador localizado",
                    EstadoAmostra.SemMao => "Nenhuma mão detectada",
                    EstadoAmostra.Ambigua => "Mais de uma mão detectada",
                    EstadoAmostra.Falha => "Falha na análise. A prévia continua disponível.",
                    _ => "Procurando mão…"
                });
            }
        }
        catch (Exception erro)
        {
            await EncerrarAsync(erro);
        }
    }

    public Task PararAsync() => EncerrarAsync(null);

    private Task EncerrarAsync(Exception? falha)
    {
        _temporizador.Dispatcher.VerifyAccess();
        if (_sessao is not { } sessao)
        {
            if (_parada is not null)
                return _parada.Task;
            if (Estado == EstadoCapturaOlho.Falha)
                PublicarEstado(EstadoCapturaOlho.Parada);
            return Task.CompletedTask;
        }

        _sessao = null;
        sessao.Invalidar();
        _temporizador.Stop();
        _previa.Limpar();
        _recebimentoDaMarcacao = null;
        DetalheRastreamento = "";
        var parada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _parada = parada;
        Calibracao.EncerrarSessao();
        PublicarEstado(EstadoCapturaOlho.Parando);
        _ = FinalizarAsync(sessao, falha, parada);
        return parada.Task;
    }

    private async Task FinalizarAsync(Sessao sessao, Exception? falha, TaskCompletionSource parada)
    {
        var cancelamento = sessao.Cancelamento.CancelAsync();

        try
        {
            var captura = await sessao.Abertura;
            await captura.DisposeAsync();
        }
        catch (OperationCanceledException) when (sessao.Cancelamento.IsCancellationRequested)
        {
        }
        catch (Exception erro)
        {
            if (!ReferenceEquals(falha, erro))
                Trace.TraceWarning("Olho, sessão {0}: {1}", sessao.Id, erro);
            falha ??= erro;
        }

        try
        {
            await Task.WhenAll(cancelamento, sessao.Pipeline.AnaliseEncerrada, sessao.Preparacao);
        }
        catch (Exception erro)
        {
            Trace.TraceWarning("Olho, sessão {0}: {1}", sessao.Id, erro);
            falha ??= erro;
        }

        try
        {
            (sessao.RastreadorPreparado as IDisposable)?.Dispose();
        }
        catch (Exception erro)
        {
            Trace.TraceWarning("Olho, sessão {0}: {1}", sessao.Id, erro);
            falha ??= erro;
        }

        var contadores = sessao.Pipeline.Contadores;
        Trace.TraceInformation("Olho, sessão {0}: descartes na entrada {1}, descartes na prévia {2}, amostras rejeitadas {3}, locações pendentes {4}.",
            sessao.Id, contadores.EntradaSubstituida, contadores.PreviaSubstituida, contadores.AmostrasRejeitadas, contadores.Locacoes);
        sessao.Cancelamento.Dispose();
        _parada = null;
        if (falha is null)
        {
            PublicarEstado(EstadoCapturaOlho.Parada);
        }
        else
        {
            Trace.TraceWarning("Olho, sessão {0}: {1}", sessao.Id, falha);
            PublicarEstado(EstadoCapturaOlho.Falha, DescreverFalha(falha));
        }
        parada.SetResult();
    }

    internal static string DescreverFalha(Exception erro) => erro switch
    {
        { HResult: unchecked((int)0x80070005) } =>
            "Acesso à câmera negado (0x80070005). Confira a permissão para aplicativos da área de trabalho nas Configurações do Windows.",
        { HResult: unchecked((int)0x80070020) } =>
            "A câmera está em uso por outro aplicativo (0x80070020). Libere o dispositivo e tente novamente.",
        TimeoutException => erro.Message,
        _ => $"{erro.Message} (0x{erro.HResult:X8})"
    };

    private void PublicarEstado(EstadoCapturaOlho estado, string detalhe = "")
    {
        Estado = estado;
        Detalhe = detalhe;
        EstadoMudou?.Invoke();
    }

    private void PublicarRastreamento(string detalhe)
    {
        if (DetalheRastreamento == detalhe)
            return;

        DetalheRastreamento = detalhe;
        EstadoMudou?.Invoke();
    }

    private sealed class Sessao
    {
        private readonly object _sincronizacao = new();
        private readonly TimeProvider _relogio;
        private long? _inicioLeitor;
        private long? _ultimoQuadro;
        private Exception? _falha;
        private bool _invalida;

        public Sessao(long id, TimeProvider relogio, IRastreadorMao? rastreador)
        {
            Id = id;
            _relogio = relogio;
            Pipeline = new PipelineQuadrosOlho(id, relogio, rastreador, Cancelamento.Token);
        }

        public long Id { get; }
        public PipelineQuadrosOlho Pipeline { get; }
        public CancellationTokenSource Cancelamento { get; } = new();
        public Task<ICapturaCameraOlho> Abertura { get; set; } = null!;
        public Task Preparacao { get; set; } = Task.CompletedTask;
        public IRastreadorMao? RastreadorPreparado { get; set; }
        public bool PreparandoRastreador { get; set; }

        public void MarcarLeitorIniciado()
        {
            lock (_sincronizacao)
                _inicioLeitor = _relogio.GetTimestamp();
        }

        public void Receber(QuadroPreviaOlho quadro)
        {
            lock (_sincronizacao)
            {
                if (_invalida || _falha is not null)
                    return;

                long agora = quadro.RecebidoEm ?? _relogio.GetTimestamp();
                VerificarPrazo(agora);
                if (_falha is null)
                {
                    _ultimoQuadro = agora;
                    Pipeline.Receber(quadro.Largura, quadro.Altura, quadro.Stride, quadro.Pixels, agora);
                }
            }
        }

        public void SinalizarFalha(Exception falha)
        {
            lock (_sincronizacao)
            {
                if (!_invalida)
                    _falha ??= falha;
            }
        }

        public (PreviaQuadroOlho? Previa, Exception? Falha, bool RecebeuQuadro) LerPrevia(bool leituraLiberada)
        {
            lock (_sincronizacao)
            {
                VerificarPrazo(_relogio.GetTimestamp());
                if (_falha is not null || !leituraLiberada)
                    return (null, _falha, false);

                return (Pipeline.RetirarPrevia(), null, _ultimoQuadro is not null);
            }
        }

        private void VerificarPrazo(long agora)
        {
            if (_falha is not null || _inicioLeitor is not long inicio)
                return;

            if (_ultimoQuadro is long ultimo)
            {
                if (_relogio.GetElapsedTime(Math.Max(inicio, ultimo), agora) >= TempoSemQuadro)
                    _falha = new TimeoutException("A câmera parou de enviar quadros. Confira a conexão e tente novamente.");
            }
            else if (_relogio.GetElapsedTime(inicio, agora) >= TempoPrimeiroQuadro)
            {
                _falha = new TimeoutException("A câmera demorou a enviar o primeiro quadro. Confira o dispositivo e tente novamente.");
            }
        }

        public void Invalidar()
        {
            lock (_sincronizacao)
            {
                _invalida = true;
                Pipeline.Invalidar();
            }
        }
    }
}
