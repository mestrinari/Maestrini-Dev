namespace MaestriniDev.Nucleo.Olho;

internal static class GeometriaPreviaOlho
{
    public static PontoOlho? Projetar(PontoOlho normalizado, int larguraQuadro, int alturaQuadro,
        double larguraPrevia, double alturaPrevia, bool espelhada)
    {
        if (!normalizado.Normalizado || larguraQuadro <= 0 || alturaQuadro <= 0 ||
            !double.IsFinite(larguraPrevia) || !double.IsFinite(alturaPrevia) || larguraPrevia <= 0 || alturaPrevia <= 0)
            return null;

        double escala = Math.Min(larguraPrevia / larguraQuadro, alturaPrevia / alturaQuadro);
        double larguraVideo = larguraQuadro * escala;
        double alturaVideo = alturaQuadro * escala;
        var orientado = normalizado.Orientar(espelhada);
        return new PontoOlho((larguraPrevia - larguraVideo) / 2 + orientado.X * larguraVideo,
            (alturaPrevia - alturaVideo) / 2 + orientado.Y * alturaVideo);
    }
}
