using System.Diagnostics;
using System.Text.Json;
using System.Windows.Threading;
using MaestriniDev.Infraestrutura.Camera;
using MaestriniDev.Infraestrutura.Entrada;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal enum EstadoCapturaOlho { Parada, Iniciando, Capturando, Parando, Falha }

internal sealed class CoordenadorOlho
{
    private enum EstadoValidacaoFundo { NaoIniciado, Pendente, Aprovado }
    internal static readonly TimeSpan TempoPrimeiroQuadro = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan TempoSemQuadro = TimeSpan.FromSeconds(2);
    private static long _proximoId;

    private readonly IServicoCameraOlho _camera;
    private readonly TimeProvider _relogio;
    private readonly DispatcherTimer _temporizador;
    private readonly RenderizadorPreviaOlho _previa;
    private readonly IRastreadorMao? _rastreador;
    private readonly Func<CancellationToken, Task<IRastreadorMao>>? _prepararRastreador;
    private readonly ISaidaCursorOlho? _saidaCursor;
    private readonly ControleCursorOlho _cursor;
    private Sessao? _sessao;
    private TaskCompletionSource? _parada;
    private long? _recebimentoDaMarcacao;
    private CameraOlho? _ultimaCameraIniciada;
    private bool _atalhoDisponivel;
    private int? _erroMovimento;
    private bool _assistenteAberto;
    private bool _ensaioRealPermitido;
    internal event Action<PontoTelaOlho>? CursorEmitido;
    internal event Action<MotivoParadaCursorOlho>? CursorDesativado;
    private EstadoValidacaoFundo _validacaoFundo;
    private TesteFundoOlho? _testeFundo;
    private AmostraRastreamento? _amostraExibida;
    internal int VersaoContextoFundo { get; private set; }
    internal long InstanteAtual => _relogio.GetTimestamp();
    internal TimeProvider Relogio => _relogio;
    internal event Action<AmostraRastreamento?>? AmostraExibida;

    internal AmostraRastreamento? LerAmostraExibida(long depoisDe) =>
        _amostraExibida is { } amostra && amostra.Identidade.RecebidoEm > depoisDe &&
        ConfiguracaoOlho.AmostraFresca(_relogio, amostra.Identidade.RecebidoEm) ? amostra : null;

    public CoordenadorOlho(IServicoCameraOlho camera, RenderizadorPreviaOlho previa, Dispatcher dispatcher,
        TimeProvider relogio, IRastreadorMao? rastreador = null,
        Func<CancellationToken, Task<IRastreadorMao>>? prepararRastreador = null, ISaidaCursorOlho? saidaCursor = null)
    {
        _camera = camera;
        _previa = previa;
        _relogio = relogio;
        _rastreador = rastreador;
        _prepararRastreador = prepararRastreador;
        _saidaCursor = saidaCursor;
        _cursor = new ControleCursorOlho(relogio);
        Calibracao = new CalibracaoJanelaOlho(relogio);
        Calibracao.ParametrosAlterados += ParametrosAlterados;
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
    public bool CursorArmado => _cursor.Armado;
    internal ResumoSessaoOlho? UltimoDiagnostico { get; private set; }
    internal ResumoSessaoOlho? LerDiagnostico() => _sessao?.Pipeline.Metricas.Ler();
    internal void ReiniciarDiagnostico() => _sessao?.Pipeline.Metricas.Reiniciar();
    public bool ConfirmacaoAreaPendente { get; private set; }
    public bool PodeConfirmarArea => ConfirmacaoAreaPendente && RastreamentoAtivo && Calibracao.Monitor is not null &&
        Calibracao.Configuracao.Valida;
    public bool PodeAtivarCursor => _saidaCursor is not null && _atalhoDisponivel && !CursorArmado &&
        !BloqueioAssistente && !ConfirmacaoAreaPendente && RastreamentoAtivo && Calibracao.Configuracao.Valida &&
        Calibracao.Monitor?.Limites.Valido == true;
    private bool BloqueioAssistente => (_assistenteAberto && !_ensaioRealPermitido) || _validacaoFundo == EstadoValidacaoFundo.Pendente;
    internal void PermitirEnsaioReal(bool permitir)
    {
        DesativarCursor();
        _ensaioRealPermitido = permitir && _assistenteAberto;
    }
    public string DetalheCursor => _validacaoFundo == EstadoValidacaoFundo.Pendente && !_assistenteAberto
        ? "Cursor desativado · conclua o teste do fundo no assistente"
        : _cursor.Estado switch
    {
        EstadoCursorOlho.AguardandoMao => "Aguardando mão para ativar o cursor",
        EstadoCursorOlho.Ativo => "Cursor ativo",
        EstadoCursorOlho.Pausado => "Cursor pausado · aguardando mão",
        _ => _cursor.Motivo switch
        {
            MotivoParadaCursorOlho.Atalho => "Cursor desativado pelo atalho global",
            MotivoParadaCursorOlho.PrimeiroEngateExpirado => "Cursor desativado · mão não engatou em 5 s",
            MotivoParadaCursorOlho.MaoPerdida => "Cursor desativado · rastreamento perdido",
            MotivoParadaCursorOlho.MaoAmbigua => "Cursor desativado · mais de uma mão detectada",
            MotivoParadaCursorOlho.FalhaRastreamento => "Cursor desativado · falha no rastreamento",
            MotivoParadaCursorOlho.CameraParada => "Cursor desativado · captura interrompida",
            MotivoParadaCursorOlho.FalhaCamera => "Cursor desativado · falha na câmera",
            MotivoParadaCursorOlho.ParametrosAlterados => "Cursor desativado · confirme a área ativa",
            MotivoParadaCursorOlho.TopologiaAlterada => "Cursor desativado · a configuração dos monitores mudou",
            MotivoParadaCursorOlho.FalhaMovimento => $"Cursor desativado · falha ao mover (Win32 {_erroMovimento})",
            _ => "Cursor desativado"
        }
    };
    public bool Ocupado => _sessao is not null || _parada is not null;
    public bool RastreamentoAtivo => Estado == EstadoCapturaOlho.Capturando &&
        (_rastreador is not null || _sessao?.RastreadorPreparado is not null);
    public bool PodeRastrear => Estado == EstadoCapturaOlho.Capturando && _prepararRastreador is not null &&
        _sessao is { PreparandoRastreador: false, RastreadorPreparado: null };
    public event Action? EstadoMudou;
    public event Action? MonitoresDesatualizados;

    internal void AbrirAssistente()
    {
        _assistenteAberto = true;
        if (CursorArmado)
            Desarmar(MotivoParadaCursorOlho.Manual, _sessao);
        EstadoMudou?.Invoke();
    }

    internal TesteFundoOlho? IniciarTesteFundo()
    {
        if (!_assistenteAberto || !RastreamentoAtivo || Calibracao.Monitor?.Limites.Valido != true || _sessao is not { } sessao)
            return null;

        if (!sessao.TentarComCapturaValida(() =>
        {
            _testeFundo = sessao.Pipeline.IniciarTesteFundo();
            return true;
        }))
            return null;

        _validacaoFundo = EstadoValidacaoFundo.Pendente;
        return _testeFundo;
    }

    internal bool ConfirmarTesteFundo(TesteFundoOlho teste)
    {
        if (!_assistenteAberto || !RastreamentoAtivo || !ReferenceEquals(_testeFundo, teste) ||
            teste.Ler().Estado != EstadoTesteFundoOlho.Aprovado || _sessao is not { } sessao)
            return false;

        return sessao.TentarComCapturaValida(() =>
        {
            _validacaoFundo = EstadoValidacaoFundo.Aprovado;
            CancelarTesteFundo();
            return true;
        });
    }

    internal void CancelarTesteFundo()
    {
        if (_testeFundo is not { } teste)
            return;

        _sessao?.Pipeline.InvalidarTesteFundo();
        Trace.TraceInformation("Olho, sessão {0}: teste do fundo {1}", _sessao?.Id, JsonSerializer.Serialize(teste.Ler()));
        _testeFundo = null;
    }

    internal void FecharAssistente()
    {
        PermitirEnsaioReal(false);
        CancelarTesteFundo();
        _assistenteAberto = false;
        _amostraExibida = null;
        EstadoMudou?.Invoke();
    }

    private void InvalidarValidacaoFundo()
    {
        VersaoContextoFundo++;
        if (_validacaoFundo != EstadoValidacaoFundo.NaoIniciado)
            _validacaoFundo = EstadoValidacaoFundo.Pendente;
        CancelarTesteFundo();
    }

    public void DefinirDisponibilidadeAtalho(bool disponivel)
    {
        _atalhoDisponivel = disponivel;
        if (!disponivel && _cursor.Armado)
            Desarmar(MotivoParadaCursorOlho.Manual, _sessao);
        EstadoMudou?.Invoke();
    }

    public void AtivarCursor()
    {
        _temporizador.Dispatcher.VerifyAccess();
        if (PodeAtivarCursor && _sessao is { } sessao && Calibracao.Monitor is { } monitor &&
            sessao.TentarComCapturaValida(() => _cursor.Armar(sessao.Id, sessao.Pipeline.UltimaSequencia,
                Calibracao.Configuracao, monitor.Limites)))
        {
            sessao.Pipeline.Metricas.AlterarCursor(_cursor.Estado, _cursor.Motivo);
            EstadoMudou?.Invoke();
        }
    }

    public void DesativarCursor(MotivoParadaCursorOlho motivo = MotivoParadaCursorOlho.Manual)
    {
        _temporizador.Dispatcher.VerifyAccess();
        Desarmar(motivo, _sessao);
        CursorDesativado?.Invoke(motivo);
        EstadoMudou?.Invoke();
    }

    private void Desarmar(MotivoParadaCursorOlho motivo, Sessao? sessao)
    {
        var anterior = (_cursor.Estado, _cursor.Motivo);
        _cursor.Desarmar(motivo);
        if ((_cursor.Estado, _cursor.Motivo) != anterior)
            sessao?.Pipeline.Metricas.AlterarCursor(_cursor.Estado, _cursor.Motivo);
    }

    public void ConfirmarArea()
    {
        if (PodeConfirmarArea)
            Calibracao.ConfirmarAreaAtual();
    }

    public void InvalidarTopologia()
    {
        InvalidarValidacaoFundo();
        Calibracao.CancelarColeta();
        ConfirmacaoAreaPendente = true;
        DesativarCursor(MotivoParadaCursorOlho.TopologiaAlterada);
    }

    private void ParametrosAlterados(MudancaCalibracaoOlho mudanca)
    {
        if (mudanca is MudancaCalibracaoOlho.Monitor or MudancaCalibracaoOlho.Espelhamento)
            InvalidarValidacaoFundo();
        ConfirmacaoAreaPendente = mudanca != MudancaCalibracaoOlho.AreaConfirmada;
        DesativarCursor(ConfirmacaoAreaPendente ? MotivoParadaCursorOlho.ParametrosAlterados : MotivoParadaCursorOlho.Manual);
    }

    public void Iniciar(CameraOlho camera)
    {
        _temporizador.Dispatcher.VerifyAccess();
        if (Ocupado)
            return;

        if (_ultimaCameraIniciada is { } anterior && (anterior.GrupoId != camera.GrupoId || anterior.FonteId != camera.FonteId))
        {
            ConfirmacaoAreaPendente = true;
            _cursor.Desarmar(MotivoParadaCursorOlho.ParametrosAlterados);
        }
        else if (!ConfirmacaoAreaPendente)
        {
            _cursor.Desarmar(MotivoParadaCursorOlho.Nenhum);
        }

        _ultimaCameraIniciada = camera;
        UltimoDiagnostico = null;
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
            sessao.Pipeline.Metricas.RegistrarErro("Preparacao", erro.HResult);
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

        var (previa, falha, recebeuQuadro, interrupcoes) = sessao.LerPrevia(sessao.Abertura.IsCompletedSuccessfully);
        if (falha is not null)
        {
            await EncerrarAsync(falha);
            return;
        }

        var estadoCursorAnterior = (_cursor.Estado, _cursor.Motivo);
        _cursor.ReceberInterrupcoes(interrupcoes);
        if ((_cursor.Estado, _cursor.Motivo) != estadoCursorAnterior)
        {
            sessao.Pipeline.Metricas.AlterarCursor(_cursor.Estado, _cursor.Motivo);
            EstadoMudou?.Invoke();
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
            if (_assistenteAberto)
            {
                _amostraExibida = amostra;
                AmostraExibida?.Invoke(amostra);
            }
            Calibracao.Receber(amostra);
            bool emitiu = AtualizarCursor(sessao, amostra ?? new AmostraRastreamento(quadro.Identidade, EstadoAmostra.SemMao));
            if (!emitiu && disponivel.Medicao is { } medicao && sessao.Pipeline.Expirou(quadro.Identidade.RecebidoEm))
                sessao.Pipeline.Metricas.DescartarPorAtraso(medicao.InicioAnalise, medicao.ControleAtivo);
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

    private bool AtualizarCursor(Sessao sessao, AmostraRastreamento amostra)
    {
        if (!PodeEmitir(sessao) || _saidaCursor is not { } saida || Calibracao.Monitor is not { } monitor)
            return false;

        var metricas = sessao.Pipeline.Metricas;
        long? emitidoEm = null;
        PontoTelaOlho destinoEmitido = default;
        var anterior = (_cursor.Estado, _cursor.Motivo);
        if (_cursor.Receber(amostra) is { } comando)
        {
            destinoEmitido = comando.Destino;
            var alvo = new AlvoCursorOlho(monitor.Id, monitor.Limites);
            ResultadoSaidaCursorOlho resultado = default;
            sessao.TentarComCapturaValida(() => sessao.Pipeline.TentarExecutarSemInterrupcao(comando.Identidade, () =>
            {
                resultado = saida.Mover(comando.Destino, alvo, () =>
                {
                    if (!PodeEmitir(sessao) || !_cursor.Consumir(comando))
                        return false;

                    emitidoEm = _relogio.GetTimestamp();
                    return true;
                });
                return true;
            }));

            if (resultado.Erro is int erro)
            {
                emitidoEm = null;
                metricas.RegistrarErro("CursorWin32", erro);
                Trace.TraceWarning("Olho, sessão {0}: falha ao mover o cursor (Win32 {1}).", sessao.Id, erro);
                _erroMovimento = erro;
                if (erro == ControladorCursorOlhoWindows.MonitorInvalido)
                {
                    InvalidarTopologia();
                    MonitoresDesatualizados?.Invoke();
                    anterior = (_cursor.Estado, _cursor.Motivo);
                }
                else
                {
                    _cursor.Desarmar(MotivoParadaCursorOlho.FalhaMovimento);
                }
            }
        }

        if (emitidoEm is long instante)
        {
            metricas.Mover(amostra.Identidade.RecebidoEm, instante);
            CursorEmitido?.Invoke(destinoEmitido);
        }
        if ((_cursor.Estado, _cursor.Motivo) != anterior)
        {
            metricas.AlterarCursor(_cursor.Estado, _cursor.Motivo);
            EstadoMudou?.Invoke();
        }
        return emitidoEm.HasValue;
    }

    private bool PodeEmitir(Sessao sessao) => ReferenceEquals(_sessao, sessao) && _cursor.Armado &&
        _atalhoDisponivel && !BloqueioAssistente && !ConfirmacaoAreaPendente && RastreamentoAtivo;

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

        InvalidarValidacaoFundo();
        _sessao = null;
        _amostraExibida = null;
        sessao.Invalidar();
        if (falha is not null || _cursor.Armado)
            Desarmar(falha is not null ? MotivoParadaCursorOlho.FalhaCamera : MotivoParadaCursorOlho.CameraParada, sessao);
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
        if (falha is not null)
            sessao.Pipeline.Metricas.RegistrarErro("Captura", falha.HResult);
        UltimoDiagnostico = sessao.Pipeline.Metricas.Ler();
        string? formato = sessao.Abertura.IsCompletedSuccessfully ? sessao.Abertura.Result.Formato : null;
        Trace.TraceInformation("Olho, sessão {0}: formato {1}, locações pendentes {2}, métricas {3}",
            sessao.Id, formato, contadores.Locacoes, JsonSerializer.Serialize(UltimoDiagnostico));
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

        public (PreviaQuadroOlho? Previa, Exception? Falha, bool RecebeuQuadro, InterrupcoesRastreamentoOlho Interrupcoes)
            LerPrevia(bool leituraLiberada)
        {
            lock (_sincronizacao)
            {
                VerificarPrazo(_relogio.GetTimestamp());
                if (_falha is not null || !leituraLiberada)
                    return (null, _falha, false, default);

                var previa = Pipeline.RetirarPrevia(out var interrupcoes);
                return (previa, null, _ultimoQuadro is not null, interrupcoes);
            }
        }

        public bool TentarComCapturaValida(Func<bool> executar)
        {
            lock (_sincronizacao)
            {
                VerificarPrazo(_relogio.GetTimestamp());
                return !_invalida && _falha is null && executar();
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
