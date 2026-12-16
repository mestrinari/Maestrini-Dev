namespace MaestriniDev.Nucleo.Olho;

internal sealed class EnsaioEngateOlho
{
    private readonly RelogioEnsaio _relogio = new();
    private readonly ControleCursorOlho _controle;
    private readonly ConfiguracaoOlho _configuracao;
    private readonly LimitesMonitorOlho _monitor;
    private long _sequencia;

    public EnsaioEngateOlho(ConfiguracaoOlho configuracao, LimitesMonitorOlho monitor)
    {
        _configuracao = configuracao;
        _monitor = monitor;
        _controle = new ControleCursorOlho(_relogio);
    }

    public int Passo { get; private set; }
    public bool Concluido => Passo == 9;
    public int Movimentos { get; private set; }
    public EstadoCursorOlho Estado => _controle.Estado;
    public MotivoParadaCursorOlho Motivo => _controle.Motivo;
    public int AmostrasEngate { get; private set; }

    public void Avancar()
    {
        switch (Passo)
        {
            case 0:
                _controle.Armar(1, _sequencia, _configuracao, _monitor);
                break;
            case 1:
                _relogio.Avancar(5000);
                _controle.VerificarPrazos();
                break;
            case 2:
                _controle.Armar(1, _sequencia, _configuracao, _monitor);
                AmostrasEngate = 0;
                break;
            case 3:
                Receber(EstadoAmostra.Valida);
                if (++AmostrasEngate < 3)
                    return;
                break;
            case 4:
                Receber(EstadoAmostra.SemMao);
                break;
            case 5:
                _relogio.Avancar(500);
                _controle.VerificarPrazos();
                break;
            case 6:
                Receber(EstadoAmostra.Valida);
                break;
            case 7:
                _controle.Armar(1, _sequencia, _configuracao, _monitor);
                AmostrasEngate = 0;
                break;
            case 8:
                Receber(EstadoAmostra.Valida);
                if (++AmostrasEngate < 3)
                    return;
                _controle.Desarmar(MotivoParadaCursorOlho.Manual);
                break;
            default:
                return;
        }

        Passo++;
    }

    private void Receber(EstadoAmostra estado)
    {
        _relogio.Avancar(50);
        var id = new IdentidadeQuadro(1, ++_sequencia, _relogio.GetTimestamp());
        var amostra = new AmostraRastreamento(id, estado, new PontoOlho(.5, .5), .99);
        if (_controle.Receber(amostra) is { } comando && _controle.Consumir(comando))
            Movimentos++;
    }

    private sealed class RelogioEnsaio : TimeProvider
    {
        private long _instante;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _instante;
        public void Avancar(int ms) => _instante += TimeSpan.FromMilliseconds(ms).Ticks;
    }
}
