using System.Diagnostics;
using System.Threading.Channels;
using MaestriniDev.Nucleo.Olho;

try
{
    VerificarGeometria();
    VerificarPreviaSemRastreador();
    await VerificarConsumidorLentoAsync();
    await VerificarCadenciaAsync();
    await VerificarAmostrasAsync();
    await VerificarFalhaERecuperacaoAsync();
    await VerificarCancelamentoAsync();
    CalibracaoChecks.Executar(Check);
    ControleCursorChecks.Executar(Check);
    await ControleCursorChecks.VerificarSubstituicaoAsync(Check);
    MetricasChecks.Executar(Check);
    TesteFundoChecks.Executar(Check);
    EnsaioPonteiroChecks.Executar(Check);
    return 0;
}
catch (Exception erro)
{
    Console.Error.WriteLine(erro);
    return 1;
}

static void VerificarGeometria()
{
    CenarioRastreio[] cenarios = [CenarioRastreio.Centro, CenarioRastreio.SuperiorEsquerdo, CenarioRastreio.SuperiorDireito,
        CenarioRastreio.InferiorEsquerdo, CenarioRastreio.InferiorDireito];
    PontoOlho[] laterais = [new(500, 300), new(100, 0), new(900, 0), new(100, 600), new(900, 600)];
    PontoOlho[] horizontais = [new(400, 400), new(0, 100), new(800, 100), new(0, 700), new(800, 700)];
    PontoOlho[] redimensionado = [new(200, 150), new(0, 0), new(400, 0), new(0, 300), new(400, 300)];
    for (int i = 0; i < cenarios.Length; i++)
    {
        var amostra = RastreadorSimulado.Gerar(default, cenarios[i]);
        var ponto = amostra.Marcacao ?? throw new InvalidOperationException($"Sem ponto para {cenarios[i]}.");
        Check(GeometriaPreviaOlho.Projetar(ponto, 640, 480, 1000, 600, false) == laterais[i] &&
              GeometriaPreviaOlho.Projetar(ponto, 640, 480, 800, 800, false) == horizontais[i] &&
              GeometriaPreviaOlho.Projetar(ponto, 640, 480, 400, 300, false) == redimensionado[i],
            $"{cenarios[i]} coincide com a área de vídeo em ambos os tipos de faixa e após redimensionar");
    }

    Check(GeometriaPreviaOlho.Projetar(new(0.25, 0.75), 640, 480, 1000, 600, false) == new PontoOlho(300, 450) &&
          GeometriaPreviaOlho.Projetar(new(0.25, 0.75), 640, 480, 1000, 600, true) == new PontoOlho(700, 450),
        "Espelhar leva 25% a 75% da área de vídeo e preserva y");
    Check(GeometriaPreviaOlho.Projetar(new(double.NaN, 0), 640, 480, 800, 600, false) is null &&
          GeometriaPreviaOlho.Projetar(new(0, 0.5), 640, 480, 0, 600, false) is null,
        "Pontos não finitos e áreas vazias são rejeitados");
}

static void VerificarPreviaSemRastreador()
{
    var relogio = new RelogioManualOlho();
    var pipeline = new PipelineQuadrosOlho(7, relogio, null, CancellationToken.None);
    Enviar(pipeline, relogio, 11);
    Enviar(pipeline, relogio, 22);
    Enviar(pipeline, relogio, 33);
    Check(pipeline.Contadores is { Locacoes: 1, EntradaSubstituida: 2 }, "A prévia simples retém apenas o último quadro");
    var previa = pipeline.RetirarPrevia() ?? throw new InvalidOperationException("Prévia ausente.");
    Check(previa.Quadro.Identidade == new IdentidadeQuadro(7, 3, 0) && previa.Amostra is null && previa.Quadro.Pixels.Span[0] == 33,
        "A prévia simples devolve o quadro mais recente com identidade monotônica");
    previa.Quadro.Dispose();
    previa.Quadro.Dispose();
    Enviar(pipeline, relogio, 44);
    pipeline.Invalidar();
    Enviar(pipeline, relogio, 55);
    Check(pipeline.Contadores.Locacoes == 0 && pipeline.RetirarPrevia() is null,
        "Parar libera o slot, ignora entrada tardia e não duplica devoluções");
}

static async Task VerificarConsumidorLentoAsync()
{
    var relogio = new RelogioManualOlho();
    var rastreador = new RastreadorSimulado();
    using var cancelamento = new CancellationTokenSource();
    var pipeline = new PipelineQuadrosOlho(21, relogio, rastreador, cancelamento.Token);
    try
    {
        pipeline.Receber(2, 1, 8, [7, 0, 0, 0, 9, 0, 0, 0], relogio.GetTimestamp());
        var primeira = await rastreador.AguardarAsync();
        for (byte cor = 2; cor <= 25; cor++)
            Enviar(pipeline, relogio, cor);

        Check(!rastreador.TemLeitura && pipeline.Contadores is { Locacoes: 2, EntradaSubstituida: 23 },
            "Rastreador lento mantém uma leitura em curso e um único quadro pendente");
        Check(primeira.Quadro.Pixels.Span[0] == 7 && primeira.Quadro.Pixels.Span[4] == 9,
            "O buffer que chega ao rastreador preserva a orientação original");
        relogio.Avancar(50);
        primeira.Concluir(CenarioRastreio.SuperiorEsquerdo);
        var ultima = await rastreador.AguardarAsync();
        Check(ultima.Quadro.Identidade.Sequencia == 25 && ultima.Quadro.Pixels.Span[0] == 25,
            "O consumidor retoma pelo quadro mais recente em vez de percorrer descartes");
        var anterior = pipeline.RetirarPrevia() ?? throw new InvalidOperationException("Primeira análise ausente.");
        using (anterior.Quadro)
            Check(anterior.Quadro.Pixels.Span[0] == 7 && anterior.Amostra?.Identidade == anterior.Quadro.Identidade &&
                  anterior.Amostra?.Marcacao == new PontoOlho(0, 0), "A prévia publica quadro e ponto da mesma sequência");

        relogio.Avancar(50);
        Enviar(pipeline, relogio, 26);
        ultima.Concluir();
        var terceira = await rastreador.AguardarAsync();
        terceira.Concluir(CenarioRastreio.InferiorDireito);
        await AguardarAsync(() => pipeline.Contadores.PreviaSubstituida == 1);
        var posterior = pipeline.RetirarPrevia() ?? throw new InvalidOperationException("Última análise ausente.");
        using (posterior.Quadro)
            Check(posterior.Quadro.Identidade.Sequencia == 26 && posterior.Amostra?.Identidade == posterior.Quadro.Identidade,
                "Um resultado novo substitui o resultado ainda pendente na prévia");
    }
    finally
    {
        await PararAsync(pipeline, cancelamento);
    }

    Check(pipeline.Contadores.Locacoes == 0, "O consumidor lento devolve todas as locações ao parar");
}

static async Task VerificarAmostrasAsync()
{
    await VerificarAmostraAsync("Uma amostra com exatamente 150 ms é aceita", 150, amostra => amostra, true);
    await VerificarAmostraAsync("Uma amostra com 151 ms é descartada", 151, amostra => amostra, false);
    await VerificarAmostraAsync("Uma amostra de sessão anterior é descartada", 0,
        amostra => amostra with { Identidade = amostra.Identidade with { SessaoId = 1 } }, false);
    await VerificarAmostraAsync("Uma amostra de sequência anterior é descartada", 0,
        amostra => amostra with { Identidade = amostra.Identidade with { Sequencia = 0 } }, false);
    await VerificarAmostraAsync("Uma amostra com timestamp diferente do quadro é descartada", 0,
        amostra => amostra with { Identidade = amostra.Identidade with { RecebidoEm = 1 } }, false);
    await VerificarAmostraAsync("Uma amostra com coordenada fora da imagem é descartada", 0,
        amostra => amostra with { Ponto = new PontoOlho(1.1, 0) }, false);
    await VerificarAmostraAsync("Uma amostra com escore não finito é descartada", 0,
        amostra => amostra with { Escore = double.PositiveInfinity }, false);
    await VerificarAmostraAsync("A prévia revalida o frescor de uma amostra que esperou pela interface", 100,
        amostra => amostra, false, 51);
}

static async Task VerificarCadenciaAsync()
{
    var relogio = new RelogioComTemporizador();
    var rastreador = new RastreadorSimulado();
    using var cancelamento = new CancellationTokenSource();
    var pipeline = new PipelineQuadrosOlho(31, relogio, rastreador, cancelamento.Token);
    try
    {
        Enviar(pipeline, relogio, 1);
        var primeira = await rastreador.AguardarAsync();
        Enviar(pipeline, relogio, 2);
        primeira.Concluir();
        var espera = await relogio.AguardarAsync();
        Check(espera.Prazo == TimeSpan.FromMilliseconds(50) && !rastreador.TemLeitura,
            "Com quadros disponíveis, a análise respeita o intervalo inicial de 50 ms");
        relogio.Avancar(49);
        espera.Disparar();
        var restante = await relogio.AguardarAsync();
        Check(restante.Prazo == TimeSpan.FromMilliseconds(1) && !rastreador.TemLeitura,
            "Um despertar antecipado não inicia outra análise aos 49 ms");
        relogio.Avancar(1);
        restante.Disparar();
        var segunda = await rastreador.AguardarAsync();
        Check(segunda.Quadro.Identidade.Sequencia == 2, "O próximo quadro se torna elegível aos 50 ms");
    }
    finally
    {
        await PararAsync(pipeline, cancelamento);
    }
}

static async Task VerificarAmostraAsync(string caso, int idade, Func<AmostraRastreamento, AmostraRastreamento> transformar,
    bool aceita, int esperaNaPrevia = 0)
{
    var relogio = new RelogioManualOlho();
    var rastreador = new RastreadorSimulado();
    using var cancelamento = new CancellationTokenSource();
    var pipeline = new PipelineQuadrosOlho(2, relogio, rastreador, cancelamento.Token);
    try
    {
        Enviar(pipeline, relogio, 10);
        var leitura = await rastreador.AguardarAsync();
        relogio.Avancar(idade);
        if (esperaNaPrevia > 0)
            Enviar(pipeline, relogio, 11);

        leitura.Concluir(transformar(RastreadorSimulado.Gerar(leitura.Quadro.Identidade, CenarioRastreio.Centro)));
        if (esperaNaPrevia > 0)
        {
            await rastreador.AguardarAsync();
            relogio.Avancar(esperaNaPrevia);
        }

        var previa = await AguardarPreviaAsync(pipeline);
        using (previa.Quadro)
            Check(previa.Quadro.Pixels.Span[0] == 10 && (previa.Amostra?.Marcacao is not null) == aceita &&
                  pipeline.Contadores.AmostrasRejeitadas == (aceita ? 0 : 1), caso);
    }
    finally
    {
        await PararAsync(pipeline, cancelamento);
    }
}

static async Task VerificarFalhaERecuperacaoAsync()
{
    var relogio = new RelogioManualOlho();
    var rastreador = new RastreadorSimulado();
    using var cancelamento = new CancellationTokenSource();
    var pipeline = new PipelineQuadrosOlho(32, relogio, rastreador, cancelamento.Token);
    try
    {
        Enviar(pipeline, relogio, 1);
        (await rastreador.AguardarAsync()).Falhar();
        var previa = await AguardarPreviaAsync(pipeline);
        using (previa.Quadro)
            Check(previa.Amostra is { Estado: EstadoAmostra.Falha, Marcacao: null },
                "Uma exceção do rastreador publica a falha sem perder a prévia");

        CenarioRastreio[] cenarios = [CenarioRastreio.SemMao, CenarioRastreio.Ambigua, CenarioRastreio.Centro];
        EstadoAmostra[] estados = [EstadoAmostra.SemMao, EstadoAmostra.Ambigua, EstadoAmostra.Valida];
        for (int i = 0; i < cenarios.Length; i++)
        {
            relogio.Avancar(50);
            Enviar(pipeline, relogio, (byte)(i + 2));
            (await rastreador.AguardarAsync()).Concluir(cenarios[i]);
            previa = await AguardarPreviaAsync(pipeline);
            using (previa.Quadro)
                Check(previa.Amostra?.Estado == estados[i] && (previa.Amostra?.Marcacao is not null) == (estados[i] == EstadoAmostra.Valida),
                    $"A prévia continua após falha, com o estado {estados[i]} associado ao quadro correto");
        }
    }
    finally
    {
        await PararAsync(pipeline, cancelamento);
    }

    Check(pipeline.Contadores.Locacoes == 0, "Falha e recuperação deixam zero locações após a parada");
}

static async Task VerificarCancelamentoAsync()
{
    var relogio = new RelogioManualOlho();
    var rastreador = new RastreadorSimulado(respeitarCancelamento: false);
    using var cancelamento = new CancellationTokenSource();
    var pipeline = new PipelineQuadrosOlho(45, relogio, rastreador, cancelamento.Token);
    Enviar(pipeline, relogio, 1);
    var leitura = await rastreador.AguardarAsync();
    try
    {
        Enviar(pipeline, relogio, 2);
        var parada = PararAsync(pipeline, cancelamento);
        Check(leitura.Cancelamento.IsCancellationRequested && !parada.IsCompleted && pipeline.Contadores.Locacoes == 1 &&
              leitura.Quadro.Pixels.Span[0] == 1, "Cancelar limpa o slot pendente e protege o buffer até o consumidor terminar");
        leitura.Concluir();
        await parada;
        Check(pipeline.Contadores.Locacoes == 0 && pipeline.RetirarPrevia() is null,
            "O resultado que chegou após invalidar a sessão foi rejeitado e liberado");
    }
    finally
    {
        leitura.Concluir();
        await PararAsync(pipeline, cancelamento);
    }
}

static void Enviar(PipelineQuadrosOlho pipeline, TimeProvider relogio, byte cor) =>
    pipeline.Receber(1, 1, 4, [cor, 0, 0, 0], relogio.GetTimestamp());

static async Task PararAsync(PipelineQuadrosOlho pipeline, CancellationTokenSource cancelamento)
{
    pipeline.Invalidar();
    await cancelamento.CancelAsync();
    await pipeline.AnaliseEncerrada.WaitAsync(TimeSpan.FromSeconds(5));
}

static async Task<PreviaQuadroOlho> AguardarPreviaAsync(PipelineQuadrosOlho pipeline)
{
    PreviaQuadroOlho? previa = null;
    await AguardarAsync(() => (previa = pipeline.RetirarPrevia()) is not null);
    return previa!.Value;
}

static async Task AguardarAsync(Func<bool> condicao)
{
    var prazo = Stopwatch.StartNew();
    while (!condicao())
    {
        if (prazo.Elapsed > TimeSpan.FromSeconds(5))
            throw new TimeoutException("O pipeline não concluiu a operação esperada.");

        await Task.Delay(1);
    }
}

static void Check(bool condicao, string caso)
{
    if (!condicao)
        throw new InvalidOperationException($"FAIL: {caso}");

    Console.WriteLine($"PASS: {caso}");
}

internal sealed class RelogioComTemporizador : RelogioManualOlho
{
    private readonly Channel<EsperaManual> _esperas = Channel.CreateUnbounded<EsperaManual>();

    public Task<EsperaManual> AguardarAsync() => _esperas.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (period != Timeout.InfiniteTimeSpan)
            throw new ArgumentException("O teste espera um temporizador de disparo único.", nameof(period));

        var espera = new EsperaManual(callback, state, dueTime);
        _esperas.Writer.TryWrite(espera);
        return espera;
    }

    internal sealed class EsperaManual(TimerCallback callback, object? estado, TimeSpan prazo) : ITimer
    {
        private int _descartado;
        public TimeSpan Prazo { get; } = prazo;
        public void Disparar()
        {
            if (Volatile.Read(ref _descartado) == 0)
                callback(estado);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
        public void Dispose() => Interlocked.Exchange(ref _descartado, 1);
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
