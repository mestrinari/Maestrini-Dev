namespace MaestriniDev.Nucleo.Olho;

internal readonly record struct AreaAtivaOlho(double Esquerda, double Topo, double Direita, double Base)
{
    public static AreaAtivaOlho Padrao => new(0.20, 0.20, 0.80, 0.80);
    public double Largura => Direita - Esquerda;
    public double Altura => Base - Topo;

    private const double AmplitudeMinima = 0.15;
    private const double ToleranciaNumerica = 1e-12;

    public bool Valida => new PontoOlho(Esquerda, Topo).Normalizado && new PontoOlho(Direita, Base).Normalizado &&
        Largura >= AmplitudeMinima - ToleranciaNumerica && Altura >= AmplitudeMinima - ToleranciaNumerica;

    public AreaAtivaOlho RefletirHorizontalmente() => new(1 - Direita, Topo, 1 - Esquerda, Base);
}

internal readonly record struct ConfiguracaoOlho(AreaAtivaOlho Area, bool Espelhada, double SuavizacaoMs, double ZonaMortaPx)
{
    public static ConfiguracaoOlho Padrao => new(AreaAtivaOlho.Padrao, true, 55, 2);
    public static readonly TimeSpan IdadeMaximaAmostra = TimeSpan.FromMilliseconds(150);

    public bool Valida => Area.Valida && double.IsFinite(SuavizacaoMs) && SuavizacaoMs >= 0 &&
        double.IsFinite(ZonaMortaPx) && ZonaMortaPx >= 0;

    public static bool AmostraFresca(TimeProvider relogio, long recebidoEm)
    {
        var idade = relogio.GetElapsedTime(recebidoEm);
        return idade >= TimeSpan.Zero && idade <= IdadeMaximaAmostra;
    }
}

internal readonly record struct PontoTelaOlho(int X, int Y);

internal readonly record struct LimitesMonitorOlho(int OrigemX, int OrigemY, int Largura, int Altura)
{
    public bool Valido => Largura > 0 && Altura > 0 &&
        (long)OrigemX + Largura - 1 <= int.MaxValue && (long)OrigemY + Altura - 1 <= int.MaxValue;
}
