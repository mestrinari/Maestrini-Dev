namespace MaestriniDev.Nucleo.Olho;

internal enum EstadoAmostra { Falha, Valida, SemMao, Ambigua }

internal readonly record struct PontoOlho(double X, double Y)
{
    public bool Normalizado => X is >= 0 and <= 1 && Y is >= 0 and <= 1;
    public PontoOlho Orientar(bool espelhada) => espelhada ? new PontoOlho(1 - X, Y) : this;
}

internal readonly record struct AmostraRastreamento(
    IdentidadeQuadro Identidade, EstadoAmostra Estado, PontoOlho? Ponto = null, double? Escore = null)
{
    public PontoOlho? Marcacao => Estado == EstadoAmostra.Valida && Ponto is { Normalizado: true }
        && Escore is >= 0 and <= 1 ? Ponto : null;
}
