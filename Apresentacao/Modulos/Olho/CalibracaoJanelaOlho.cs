using MaestriniDev.Infraestrutura.Video;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal sealed class CalibracaoJanelaOlho(TimeProvider relogio)
{
    private CalibradorOlho? _calibrador;
    private MapeadorPonteiroOlho? _mapeador;
    private MonitorOlho? _monitor;

    public ConfiguracaoOlho Configuracao { get; private set; } = ConfiguracaoOlho.Padrao;
    public PontoTelaOlho? Destino => _mapeador?.UltimoDestino;
    public bool TemCantoSuperior => _calibrador?.TemCantoSuperior == true;
    public string Mensagem { get; private set; } = "";
    public event Action? Alterada;

    public void IniciarSessao(long id)
    {
        _calibrador = new CalibradorOlho(id, relogio);
        _mapeador = new MapeadorPonteiroOlho(id, relogio);
        Mensagem = "";
        Alterada?.Invoke();
    }

    public void EncerrarSessao()
    {
        _calibrador = null;
        _mapeador = null;
        Mensagem = "";
        Alterada?.Invoke();
    }

    public void SelecionarMonitor(MonitorOlho? monitor)
    {
        if (_monitor == monitor)
            return;

        _monitor = monitor;
        _mapeador?.Pausar();
        Alterada?.Invoke();
    }

    public void AlterarEspelhamento(bool espelhada)
    {
        if (Configuracao.Espelhada == espelhada)
            return;

        Configuracao = Configuracao with { Espelhada = espelhada, Area = Configuracao.Area.RefletirHorizontalmente() };
        _calibrador?.Cancelar();
        _mapeador?.Pausar();
        Mensagem = "";
        Alterada?.Invoke();
    }

    public void RestaurarPadrao()
    {
        Configuracao = Configuracao with { Area = AreaAtivaOlho.Padrao };
        _calibrador?.Cancelar();
        _mapeador?.Pausar();
        Mensagem = "Calibração padrão restaurada.";
        Alterada?.Invoke();
    }

    public void CapturarCanto(CantoCalibracaoOlho canto)
    {
        if (_calibrador is not { } calibrador || !calibrador.Iniciar(canto))
            return;

        MostrarColeta(calibrador);
        Alterada?.Invoke();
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
                Configuracao = Configuracao with { Area = confirmada };
                mapeador.Pausar();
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
                Mensagem = "A área precisa abranger pelo menos 15% da largura e da altura. Capture novamente o canto inferior direito.";
                break;
            case ResultadoCalibracaoOlho.AreaConfirmada:
                Mensagem = "Área ativa calibrada.";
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
