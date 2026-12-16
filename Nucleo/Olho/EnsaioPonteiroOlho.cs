namespace MaestriniDev.Nucleo.Olho;

internal sealed class EnsaioPonteiroOlho(TimeProvider relogio, ConfiguracaoOlho configuracao, LimitesMonitorOlho monitor)
{
    internal static readonly TimeSpan TempoEstabilidade = TimeSpan.FromSeconds(1);
    private static readonly PontoOlho[] Alvos =
    [
        new(.5, .5), new(0, 0), new(1, 0), new(0, 1), new(1, 1),
        new(0, .5), new(1, .5), new(.5, 0), new(.5, 1), new(.5, .5)
    ];

    private readonly long _inicio = relogio.GetTimestamp();
    private MapeadorPonteiroOlho? _mapeador;
    private IdentidadeQuadro? _ultimaAmostra;
    private (PontoTelaOlho Ponto, long Instante)? _referencia;

    public static int Total => Alvos.Length;
    public int Concluidas { get; private set; }
    public bool Concluido => Concluidas == Total;
    public bool EmEstabilidade => Concluidas == Total - 1;
    public TimeSpan EstavelPor { get; private set; }
    public PontoOlho? Alvo => Concluido ? null : Alvos[Concluidas];
    public PontoOlho? Cursor => _mapeador?.UltimoDestino is { } ponto ? Normalizar(ponto) : null;

    public void Receber(AmostraRastreamento? exibida)
    {
        Expirar();
        if (Concluido)
            return;

        if (exibida is not { } amostra || amostra.Marcacao is not { } marcador)
        {
            Pausar();
            return;
        }

        var id = amostra.Identidade;
        if (id.RecebidoEm <= _inicio || !ConfiguracaoOlho.AmostraFresca(relogio, id.RecebidoEm) ||
            (_ultimaAmostra is { } anterior && (id.SessaoId != anterior.SessaoId ||
                id.Sequencia <= anterior.Sequencia || id.RecebidoEm < anterior.RecebidoEm)))
            return;

        _mapeador ??= new MapeadorPonteiroOlho(id.SessaoId, relogio);
        _ultimaAmostra = id;
        _mapeador.Mapear(amostra, configuracao, monitor);
        if (_mapeador.UltimoDestino is not { } destino)
            return;

        var ponto = Normalizar(destino);
        var alvo = Alvos[Concluidas];
        if (!Atingiu(ponto, alvo, marcador.Orientar(configuracao.Espelhada)))
        {
            ReiniciarEstabilidade();
            return;
        }

        if (EmEstabilidade)
        {
            double limite = Math.Max(1, Math.Min(monitor.Largura, monitor.Altura) * .01);
            if (_referencia is not { } referencia ||
                Math.Abs((double)destino.X - referencia.Ponto.X) > limite ||
                Math.Abs((double)destino.Y - referencia.Ponto.Y) > limite)
            {
                _referencia = (destino, id.RecebidoEm);
                EstavelPor = TimeSpan.Zero;
                return;
            }

            EstavelPor = relogio.GetElapsedTime(referencia.Instante, id.RecebidoEm);
            if (EstavelPor < TempoEstabilidade)
                return;
        }

        Concluidas++;
    }

    public void Expirar()
    {
        if (_ultimaAmostra is { } ultima && !ConfiguracaoOlho.AmostraFresca(relogio, ultima.RecebidoEm))
            Pausar();
    }

    private bool Atingiu(PontoOlho ponto, PontoOlho alvo, PontoOlho orientado)
    {
        var area = configuracao.Area;
        bool alemDaBorda = Concluidas is < 5 or > 8 || Concluidas switch
        {
            5 => orientado.X < area.Esquerda || (area.Esquerda == 0 && orientado.X == 0),
            6 => orientado.X > area.Direita || (area.Direita == 1 && orientado.X == 1),
            7 => orientado.Y < area.Topo || (area.Topo == 0 && orientado.Y == 0),
            _ => orientado.Y > area.Base || (area.Base == 1 && orientado.Y == 1)
        };
        return alemDaBorda && EixoAtingiu(ponto.X, alvo.X) && EixoAtingiu(ponto.Y, alvo.Y);
    }

    private static bool EixoAtingiu(double atual, double alvo) => alvo == .5 ? Math.Abs(atual - alvo) <= .04 : atual == alvo;

    private PontoOlho Normalizar(PontoTelaOlho ponto) => new(
        ((double)ponto.X - monitor.OrigemX) / Math.Max(1, monitor.Largura - 1),
        ((double)ponto.Y - monitor.OrigemY) / Math.Max(1, monitor.Altura - 1));

    private void Pausar()
    {
        _mapeador?.Pausar();
        if (!Concluido)
            ReiniciarEstabilidade();
    }

    private void ReiniciarEstabilidade()
    {
        _referencia = null;
        EstavelPor = TimeSpan.Zero;
    }
}
