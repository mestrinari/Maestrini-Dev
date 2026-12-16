using System.Threading.Channels;
using MaestriniDev.Nucleo.Olho;

internal enum CenarioRastreio { Centro, SuperiorEsquerdo, SuperiorDireito, InferiorEsquerdo, InferiorDireito, SemMao, Ambigua }

internal class RelogioManualOlho : TimeProvider
{
    private long _instante;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Interlocked.Read(ref _instante);
    public void Avancar(int milissegundos) => Interlocked.Add(ref _instante, TimeSpan.FromMilliseconds(milissegundos).Ticks);
}

internal sealed class RastreadorSimulado(bool respeitarCancelamento = true) : IRastreadorMao
{
    private readonly Channel<Leitura> _leituras = Channel.CreateUnbounded<Leitura>();
    private readonly CancellationTokenSource _fimDoTeste = new();

    public ValueTask<AmostraRastreamento> RastrearAsync(QuadroCamera quadro, CancellationToken cancelamento)
    {
        var leitura = new Leitura(quadro, cancelamento);
        _leituras.Writer.TryWrite(leitura);
        var resultado = leitura.Resultado.WaitAsync(_fimDoTeste.Token);
        return new ValueTask<AmostraRastreamento>(respeitarCancelamento
            ? resultado.WaitAsync(cancelamento)
            : resultado);
    }

    public Task<Leitura> AguardarAsync() => _leituras.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    public bool TemLeitura => _leituras.Reader.TryPeek(out _);
    public void LiberarLeiturasNoFimDoTeste() => _fimDoTeste.Cancel();

    public static AmostraRastreamento Gerar(IdentidadeQuadro identidade, CenarioRastreio cenario) => cenario switch
    {
        CenarioRastreio.Centro => Valida(identidade, 0.5, 0.5),
        CenarioRastreio.SuperiorEsquerdo => Valida(identidade, 0, 0),
        CenarioRastreio.SuperiorDireito => Valida(identidade, 1, 0),
        CenarioRastreio.InferiorEsquerdo => Valida(identidade, 0, 1),
        CenarioRastreio.InferiorDireito => Valida(identidade, 1, 1),
        CenarioRastreio.SemMao => new AmostraRastreamento(identidade, EstadoAmostra.SemMao),
        CenarioRastreio.Ambigua => new AmostraRastreamento(identidade, EstadoAmostra.Ambigua),
        _ => throw new ArgumentOutOfRangeException(nameof(cenario))
    };

    private static AmostraRastreamento Valida(IdentidadeQuadro identidade, double x, double y) =>
        new(identidade, EstadoAmostra.Valida, new PontoOlho(x, y), 0.99);

    internal sealed class Leitura(QuadroCamera quadro, CancellationToken cancelamento)
    {
        private readonly TaskCompletionSource<AmostraRastreamento> _resultado = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public QuadroCamera Quadro { get; } = quadro;
        public CancellationToken Cancelamento { get; } = cancelamento;
        public Task<AmostraRastreamento> Resultado => _resultado.Task;

        public void Concluir(CenarioRastreio cenario = CenarioRastreio.Centro) => Concluir(Gerar(Quadro.Identidade, cenario));
        public void Concluir(AmostraRastreamento amostra) => _resultado.TrySetResult(amostra);
        public void Falhar() => _resultado.TrySetException(new InvalidOperationException("Falha simulada da leitura."));
    }
}
