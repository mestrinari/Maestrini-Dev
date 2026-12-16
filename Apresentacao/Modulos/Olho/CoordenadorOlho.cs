using System.Diagnostics;
using System.Windows.Threading;
using MaestriniDev.Infraestrutura.Camera;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal enum EstadoCapturaOlho { Parada, Iniciando, Capturando, Parando, Falha }

internal sealed class CoordenadorOlho
{
    internal static readonly TimeSpan TempoPrimeiroQuadro = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan TempoSemQuadro = TimeSpan.FromSeconds(2);

    private readonly IServicoCameraOlho _camera;
    private readonly TimeProvider _relogio;
    private readonly DispatcherTimer _temporizador;
    private readonly RenderizadorPreviaOlho _previa;
    private Sessao? _sessao;
    private TaskCompletionSource? _parada;
    private long _proximoId;

    public CoordenadorOlho(IServicoCameraOlho camera, RenderizadorPreviaOlho previa, Dispatcher dispatcher,
        TimeProvider relogio)
    {
        _camera = camera;
        _previa = previa;
        _relogio = relogio;
        _temporizador = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(34)
        };
        _temporizador.Tick += async (_, _) => await AtualizarAsync();
    }

    public EstadoCapturaOlho Estado { get; private set; }
    public string Detalhe { get; private set; } = "";
    public bool Ocupado => _sessao is not null || _parada is not null;
    public event Action? EstadoMudou;

    public void Iniciar(CameraOlho camera)
    {
        _temporizador.Dispatcher.VerifyAccess();
        if (Ocupado)
            return;

        var sessao = new Sessao(++_proximoId, _relogio);
        _sessao = sessao;
        sessao.Abertura = AbrirAsync(camera, sessao);
        PublicarEstado(EstadoCapturaOlho.Iniciando);
        _temporizador.Start();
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

        var (quadro, falha) = sessao.LerPrevia(sessao.Abertura.IsCompletedSuccessfully);
        if (falha is not null)
        {
            await EncerrarAsync(falha);
            return;
        }

        if (quadro is null)
            return;

        try
        {
            _previa.Exibir(quadro);
            string detalhe = $"{sessao.Abertura.Result.Formato} · Prévia {quadro.Largura} × {quadro.Altura}";
            if (Estado != EstadoCapturaOlho.Capturando || Detalhe != detalhe)
                PublicarEstado(EstadoCapturaOlho.Capturando, detalhe);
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
            return _parada?.Task ?? Task.CompletedTask;

        _sessao = null;
        sessao.Invalidar();
        _temporizador.Stop();
        _previa.Limpar();
        var parada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _parada = parada;
        PublicarEstado(EstadoCapturaOlho.Parando);
        _ = FinalizarAsync(sessao, falha, parada);
        return parada.Task;
    }

    private async Task FinalizarAsync(Sessao sessao, Exception? falha, TaskCompletionSource parada)
    {
        try
        {
            sessao.Cancelamento.Cancel();
        }
        catch (Exception erro)
        {
            Trace.TraceWarning("Olho, sessão {0}: {1}", sessao.Id, erro);
            falha ??= erro;
        }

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

    private sealed class Sessao(long id, TimeProvider relogio)
    {
        private readonly object _sincronizacao = new();
        private long? _inicioLeitor;
        private long? _ultimoQuadro;
        private QuadroPreviaOlho? _quadroRecente;
        private Exception? _falha;
        private bool _invalida;

        public long Id { get; } = id;
        public CancellationTokenSource Cancelamento { get; } = new();
        public Task<ICapturaCameraOlho> Abertura { get; set; } = null!;

        public void MarcarLeitorIniciado()
        {
            lock (_sincronizacao)
                _inicioLeitor = relogio.GetTimestamp();
        }

        public void Receber(QuadroPreviaOlho quadro)
        {
            lock (_sincronizacao)
            {
                if (_invalida || _falha is not null)
                    return;

                long agora = relogio.GetTimestamp();
                VerificarPrazo(agora);
                if (_falha is null)
                {
                    _ultimoQuadro = agora;
                    _quadroRecente = quadro;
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

        public (QuadroPreviaOlho? Quadro, Exception? Falha) LerPrevia(bool leituraLiberada)
        {
            lock (_sincronizacao)
            {
                VerificarPrazo(relogio.GetTimestamp());
                if (_falha is not null || !leituraLiberada)
                    return (null, _falha);

                var quadro = _quadroRecente;
                _quadroRecente = null;
                return (quadro, null);
            }
        }

        private void VerificarPrazo(long agora)
        {
            if (_falha is not null || _inicioLeitor is not long inicio)
                return;

            if (_ultimoQuadro is long ultimo)
            {
                if (relogio.GetElapsedTime(Math.Max(inicio, ultimo), agora) >= TempoSemQuadro)
                    _falha = new TimeoutException("A câmera parou de enviar quadros. Confira a conexão e tente novamente.");
            }
            else if (relogio.GetElapsedTime(inicio, agora) >= TempoPrimeiroQuadro)
            {
                _falha = new TimeoutException("A câmera demorou a enviar o primeiro quadro. Confira o dispositivo e tente novamente.");
            }
        }

        public void Invalidar()
        {
            lock (_sincronizacao)
            {
                _invalida = true;
                _quadroRecente = null;
            }
        }
    }
}
