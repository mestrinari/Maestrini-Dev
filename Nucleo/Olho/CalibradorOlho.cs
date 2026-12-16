namespace MaestriniDev.Nucleo.Olho;

internal enum CantoCalibracaoOlho { SuperiorEsquerdo, InferiorDireito }
internal enum ResultadoCalibracaoOlho { SemMudanca, Coletando, SuperiorRegistrado, AreaInvalida, AreaConfirmada }

internal sealed class CalibradorOlho(long sessaoId, TimeProvider relogio)
{
    public const int PontosPorCanto = 5;

    private readonly PontoOlho[] _pontos = new PontoOlho[PontosPorCanto];
    private long _ultimaSequencia;
    private long? _ultimoDaColeta;
    private PontoOlho? _superior;

    public int Quantidade { get; private set; }
    public CantoCalibracaoOlho? Coletando { get; private set; }
    public bool TemCantoSuperior => _superior is not null;

    public bool Iniciar(CantoCalibracaoOlho canto)
    {
        if (canto == CantoCalibracaoOlho.InferiorDireito && _superior is null)
            return false;

        if (canto == CantoCalibracaoOlho.SuperiorEsquerdo)
            _superior = null;

        LimparColeta();
        Coletando = canto;
        return true;
    }

    public (ResultadoCalibracaoOlho Resultado, AreaAtivaOlho? Area) Receber(AmostraRastreamento amostra, bool espelhada)
    {
        var id = amostra.Identidade;
        if (id.SessaoId != sessaoId || id.Sequencia <= _ultimaSequencia)
            return (ResultadoCalibracaoOlho.SemMudanca, null);

        _ultimaSequencia = id.Sequencia;
        if (Coletando is not { } canto || amostra.Marcacao is not { } ponto || id.RecebidoEm < _ultimoDaColeta ||
            !ConfiguracaoOlho.AmostraFresca(relogio, id.RecebidoEm))
            return (ResultadoCalibracaoOlho.SemMudanca, null);

        Expirar();
        _pontos[Quantidade++] = ponto.Orientar(espelhada);
        _ultimoDaColeta = id.RecebidoEm;
        if (Quantidade < PontosPorCanto)
            return (ResultadoCalibracaoOlho.Coletando, null);

        var mediana = CalcularMediana();
        LimparColeta();
        Coletando = null;
        if (canto == CantoCalibracaoOlho.SuperiorEsquerdo)
        {
            _superior = mediana;
            return (ResultadoCalibracaoOlho.SuperiorRegistrado, null);
        }

        var superior = _superior!.Value;
        var area = new AreaAtivaOlho(superior.X, superior.Y, mediana.X, mediana.Y);
        if (!area.Valida)
            return (ResultadoCalibracaoOlho.AreaInvalida, null);

        _superior = null;
        return (ResultadoCalibracaoOlho.AreaConfirmada, area);
    }

    public bool Expirar()
    {
        if (_ultimoDaColeta is not long recebidoEm || ConfiguracaoOlho.AmostraFresca(relogio, recebidoEm))
            return false;

        LimparColeta();
        return true;
    }

    public void Cancelar()
    {
        LimparColeta();
        Coletando = null;
        _superior = null;
    }

    private void LimparColeta()
    {
        Quantidade = 0;
        _ultimoDaColeta = null;
    }

    private PontoOlho CalcularMediana()
    {
        Span<double> x = stackalloc double[PontosPorCanto];
        Span<double> y = stackalloc double[PontosPorCanto];
        for (int i = 0; i < PontosPorCanto; i++)
        {
            x[i] = _pontos[i].X;
            y[i] = _pontos[i].Y;
        }

        x.Sort();
        y.Sort();
        return new PontoOlho(x[PontosPorCanto / 2], y[PontosPorCanto / 2]);
    }
}
