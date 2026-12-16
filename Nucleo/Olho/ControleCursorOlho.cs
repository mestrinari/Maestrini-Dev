namespace MaestriniDev.Nucleo.Olho;

internal interface ISaidaCursorOlho
{
    ResultadoSaidaCursorOlho Mover(PontoTelaOlho destino, AlvoCursorOlho alvo, Func<bool> autorizar);
}

internal readonly record struct AlvoCursorOlho(string Id, LimitesMonitorOlho Limites);
internal readonly record struct ResultadoSaidaCursorOlho(int? Erro);

internal enum EstadoCursorOlho { Desativado, AguardandoMao, Ativo, Pausado }

internal enum MotivoParadaCursorOlho
{
    Nenhum, Manual, Atalho, PrimeiroEngateExpirado, MaoPerdida, MaoAmbigua, FalhaRastreamento,
    CameraParada, FalhaCamera, ParametrosAlterados, TopologiaAlterada, FalhaMovimento,
    SemMao, AmostraVencida
}

internal readonly record struct ComandoCursorOlho(IdentidadeQuadro Identidade, PontoTelaOlho Destino);

internal sealed class ControleCursorOlho(TimeProvider relogio)
{
    private static readonly TimeSpan TempoPrimeiroEngate = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TempoPerda = TimeSpan.FromMilliseconds(500);
    private const int AmostrasParaEngatar = 3;

    private MapeadorPonteiroOlho? _mapeador;
    private ConfiguracaoOlho _configuracao;
    private LimitesMonitorOlho _monitor;
    private long _sessaoId;
    private long _ultimaSequencia;
    private long _armadoEm;
    private long? _ultimaValidaEm;
    private int _consecutivas;
    private ComandoCursorOlho? _pendente;

    public EstadoCursorOlho Estado { get; private set; }
    public MotivoParadaCursorOlho Motivo { get; private set; }
    public bool Armado => Estado != EstadoCursorOlho.Desativado;

    public bool Armar(long sessaoId, long ultimaSequencia, ConfiguracaoOlho configuracao, LimitesMonitorOlho monitor)
    {
        if (Armado || !configuracao.Valida || !monitor.Valido)
            return false;

        _sessaoId = sessaoId;
        _ultimaSequencia = ultimaSequencia;
        _armadoEm = relogio.GetTimestamp();
        _ultimaValidaEm = null;
        _consecutivas = 0;
        _pendente = null;
        _configuracao = configuracao;
        _monitor = monitor;
        _mapeador = new MapeadorPonteiroOlho(sessaoId, relogio);
        Motivo = MotivoParadaCursorOlho.Nenhum;
        Estado = EstadoCursorOlho.AguardandoMao;
        return true;
    }

    public void Desarmar(MotivoParadaCursorOlho motivo)
    {
        Estado = EstadoCursorOlho.Desativado;
        Motivo = motivo;
        _pendente = null;
        _mapeador = null;
    }

    public void VerificarPrazos()
    {
        if (!Armado)
            return;

        if (Estado == EstadoCursorOlho.AguardandoMao)
        {
            if (relogio.GetElapsedTime(_armadoEm) >= TempoPrimeiroEngate)
                Desarmar(MotivoParadaCursorOlho.PrimeiroEngateExpirado);
            else if (_ultimaValidaEm is long ultima && !ConfiguracaoOlho.AmostraFresca(relogio, ultima))
                Pausar(MotivoParadaCursorOlho.AmostraVencida);
            return;
        }

        if (_ultimaValidaEm is not long recebidoEm || relogio.GetElapsedTime(recebidoEm) >= TempoPerda)
            Desarmar(MotivoParadaCursorOlho.MaoPerdida);
        else if (Estado == EstadoCursorOlho.Ativo && !ConfiguracaoOlho.AmostraFresca(relogio, recebidoEm))
            Pausar(MotivoParadaCursorOlho.AmostraVencida);
        else if (Estado == EstadoCursorOlho.Pausado && _consecutivas > 0 && !ConfiguracaoOlho.AmostraFresca(relogio, recebidoEm))
            Pausar(MotivoParadaCursorOlho.AmostraVencida);
    }

    public ComandoCursorOlho? Receber(AmostraRastreamento? amostra)
    {
        VerificarPrazos();
        if (!Armado)
            return null;

        if (amostra is not { } recebida)
        {
            Pausar(MotivoParadaCursorOlho.SemMao);
            return null;
        }

        var id = recebida.Identidade;
        if (!PosteriorAAtivacao(id))
            return null;

        _ultimaSequencia = id.Sequencia;
        _pendente = null;
        if (!ConfiguracaoOlho.AmostraFresca(relogio, id.RecebidoEm))
        {
            Pausar(MotivoParadaCursorOlho.AmostraVencida);
            return null;
        }

        if (recebida.Estado is EstadoAmostra.Ambigua or EstadoAmostra.Falha)
        {
            Desarmar(recebida.Estado == EstadoAmostra.Ambigua ? MotivoParadaCursorOlho.MaoAmbigua : MotivoParadaCursorOlho.FalhaRastreamento);
            return null;
        }

        if (recebida.Marcacao is null)
        {
            Pausar(MotivoParadaCursorOlho.SemMao);
            return null;
        }

        _ultimaValidaEm = id.RecebidoEm;
        if (Estado != EstadoCursorOlho.Ativo)
        {
            if (++_consecutivas < AmostrasParaEngatar)
                return null;
            Estado = EstadoCursorOlho.Ativo;
            Motivo = MotivoParadaCursorOlho.Nenhum;
        }

        if (_mapeador!.Mapear(recebida, _configuracao, _monitor) is { } destino)
            _pendente = new ComandoCursorOlho(id, destino);
        return _pendente;
    }

    public void ReceberInterrupcoes(InterrupcoesRastreamentoOlho interrupcoes)
    {
        VerificarPrazos();
        if (!Armado)
            return;

        if (interrupcoes.Desarme is { } critica && PosteriorAAtivacao(critica.Identidade))
        {
            Desarmar(critica.Estado == EstadoAmostra.Ambigua ? MotivoParadaCursorOlho.MaoAmbigua : MotivoParadaCursorOlho.FalhaRastreamento);
        }
        else if (interrupcoes.Pausa is { } pausa && PosteriorAAtivacao(pausa))
        {
            _ultimaSequencia = pausa.Sequencia;
            Pausar(interrupcoes.MotivoPausa);
        }
    }

    private bool PosteriorAAtivacao(IdentidadeQuadro id) => id.SessaoId == _sessaoId && id.Sequencia > _ultimaSequencia &&
        id.RecebidoEm >= _armadoEm && !(id.RecebidoEm < _ultimaValidaEm);

    public bool Consumir(ComandoCursorOlho comando)
    {
        VerificarPrazos();
        if (Estado != EstadoCursorOlho.Ativo || _pendente != comando ||
            !ConfiguracaoOlho.AmostraFresca(relogio, comando.Identidade.RecebidoEm))
            return false;

        _pendente = null;
        return true;
    }

    private void Pausar(MotivoParadaCursorOlho motivo)
    {
        if (Estado == EstadoCursorOlho.Ativo)
        {
            Estado = EstadoCursorOlho.Pausado;
            Motivo = motivo;
        }

        _consecutivas = 0;
        _pendente = null;
        _mapeador?.Pausar();
    }
}
