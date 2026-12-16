using MaestriniDev.Infraestrutura.Video;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal enum MudancaCalibracaoOlho { Monitor, Espelhamento, ColetaIniciada, AreaConfirmada }

internal sealed class CalibracaoJanelaOlho(TimeProvider relogio)
{
    private CalibradorOlho? _calibrador;
    private MapeadorPonteiroOlho? _mapeador;
    private MonitorOlho? _monitor;

    public ConfiguracaoOlho Configuracao { get; private set; } = ConfiguracaoOlho.Padrao;
    public MonitorOlho? Monitor => _monitor;
    public PontoTelaOlho? Destino => _mapeador?.UltimoDestino;
    public bool TemCantoSuperior => _calibrador?.TemCantoSuperior == true;
    internal PontoOlho? CantoSuperior => _calibrador?.CantoSuperior;
    internal int AmostrasCanto => _calibrador?.Quantidade ?? 0;
    internal AreaAtivaOlho? AreaProposta { get; private set; }
    internal bool PropostaInvalida { get; private set; }
    public string Mensagem { get; private set; } = "";
    public event Action? Alterada;
    public event Action<MudancaCalibracaoOlho>? ParametrosAlterados;

    public void IniciarSessao(long id)
    {
        _calibrador = new CalibradorOlho(id, relogio);
        _mapeador = new MapeadorPonteiroOlho(id, relogio);
        Mensagem = "";
        Alterada?.Invoke();
    }

    public void EncerrarSessao()
    {
        LimparProposta();
        _calibrador = null;
        _mapeador = null;
        Mensagem = "";
        Alterada?.Invoke();
    }

    public void SelecionarMonitor(MonitorOlho? monitor)
    {
        if (_monitor == monitor)
            return;

        bool mudouDestino = _monitor is not null;
        _monitor = monitor;
        _mapeador?.Pausar();
        if (mudouDestino)
        {
            CancelarColeta();
            ParametrosAlterados?.Invoke(MudancaCalibracaoOlho.Monitor);
        }
        Alterada?.Invoke();
    }

    public void AlterarEspelhamento(bool espelhada)
    {
        if (Configuracao.Espelhada == espelhada)
            return;

        LimparProposta();
        Configuracao = Configuracao with { Espelhada = espelhada, Area = Configuracao.Area.RefletirHorizontalmente() };
        _calibrador?.Cancelar();
        _mapeador?.Pausar();
        Mensagem = "";
        ParametrosAlterados?.Invoke(MudancaCalibracaoOlho.Espelhamento);
        Alterada?.Invoke();
    }

    public void RestaurarPadrao()
    {
        LimparProposta();
        Configuracao = Configuracao with { Area = AreaAtivaOlho.Padrao };
        _calibrador?.Cancelar();
        _mapeador?.Pausar();
        Mensagem = "Calibração padrão restaurada.";
        ParametrosAlterados?.Invoke(MudancaCalibracaoOlho.AreaConfirmada);
        Alterada?.Invoke();
    }

    public void CapturarCanto(CantoCalibracaoOlho canto, long? depoisDe = null, bool revisarArea = false)
    {
        if (_calibrador is not { } calibrador || !calibrador.Iniciar(canto, depoisDe, revisarArea))
            return;

        LimparProposta();
        MostrarColeta(calibrador);
        ParametrosAlterados?.Invoke(MudancaCalibracaoOlho.ColetaIniciada);
        Alterada?.Invoke();
    }

    internal void CancelarColeta()
    {
        if (_calibrador is not { } calibrador || (calibrador.Coletando is null && !calibrador.TemCantoSuperior))
            return;

        calibrador.Cancelar();
        LimparProposta();
        Mensagem = "";
        Alterada?.Invoke();
    }

    public void ConfirmarAreaAtual()
    {
        LimparProposta();
        _calibrador?.Cancelar();
        _mapeador?.Pausar();
        Mensagem = "Área ativa confirmada.";
        ParametrosAlterados?.Invoke(MudancaCalibracaoOlho.AreaConfirmada);
        Alterada?.Invoke();
    }

    internal void CancelarRevisaoArea()
    {
        _calibrador?.CancelarColetaAtual();
        LimparProposta();
        Mensagem = "";
        Alterada?.Invoke();
    }

    internal void AplicarAreaProposta()
    {
        if (AreaProposta is not { Valida: true } area)
            return;

        Configuracao = Configuracao with { Area = area };
        ConfirmarAreaAtual();
    }

    private void LimparProposta()
    {
        AreaProposta = null;
        PropostaInvalida = false;
    }

    public void Receber(AmostraRastreamento? amostra)
    {
        if (_mapeador is not { } mapeador || _calibrador is not { } calibrador)
            return;

        var destinoAnterior = Destino;
        ResultadoCalibracaoOlho resultado = ResultadoCalibracaoOlho.SemMudanca;
        if (amostra is { } rastreamento)
        {
            var (resposta, area) = calibrador.Receber(rastreamento, Configuracao.Espelhada);
            resultado = resposta;
            if (area is { } confirmada)
            {
                if (resultado == ResultadoCalibracaoOlho.AreaProposta)
                    AreaProposta = confirmada;
                else
                {
                    Configuracao = Configuracao with { Area = confirmada };
                    mapeador.Pausar();
                }
            }

            mapeador.Mapear(rastreamento, Configuracao, _monitor?.Limites ?? default);
        }
        else
        {
            mapeador.Pausar();
        }

        switch (resultado)
        {
            case ResultadoCalibracaoOlho.Coletando:
                MostrarColeta(calibrador);
                break;
            case ResultadoCalibracaoOlho.SuperiorRegistrado:
                Mensagem = "Canto superior esquerdo capturado. Capture o canto inferior direito.";
                break;
            case ResultadoCalibracaoOlho.AreaInvalida:
                PropostaInvalida = true;
                Mensagem = "A área precisa abranger pelo menos 15% da largura e da altura. Capture novamente o canto inferior direito.";
                break;
            case ResultadoCalibracaoOlho.AreaProposta:
                Mensagem = "Confira o retângulo e confirme a área.";
                break;
            case ResultadoCalibracaoOlho.AreaConfirmada:
                Mensagem = "Área ativa calibrada.";
                ParametrosAlterados?.Invoke(MudancaCalibracaoOlho.AreaConfirmada);
                break;
        }

        if (resultado != ResultadoCalibracaoOlho.SemMudanca || Destino != destinoAnterior)
            Alterada?.Invoke();
    }

    public void Expirar()
    {
        var destinoAnterior = Destino;
        _mapeador?.Expirar();
        bool coletaExpirou = _calibrador is { } calibrador && calibrador.Expirar();
        if (coletaExpirou)
            MostrarColeta(_calibrador!);

        if (coletaExpirou || Destino != destinoAnterior)
            Alterada?.Invoke();
    }

    private void MostrarColeta(CalibradorOlho calibrador)
    {
        string canto = calibrador.Coletando == CantoCalibracaoOlho.SuperiorEsquerdo ? "superior esquerdo" : "inferior direito";
        Mensagem = $"Mantenha o indicador no canto {canto} · {calibrador.Quantidade}/{CalibradorOlho.PontosPorCanto}";
    }
}
