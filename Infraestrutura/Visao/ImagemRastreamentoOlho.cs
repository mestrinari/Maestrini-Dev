using System.Numerics;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Infraestrutura.Visao;

internal readonly ref struct ImagemRastreamentoOlho
{
    private readonly ReadOnlySpan<byte> _pixels;
    private readonly int _larguraOriginal;
    private readonly int _alturaOriginal;
    private readonly int _stride;
    private readonly Vector2 _paraOriginal;

    public ImagemRastreamentoOlho(QuadroCamera quadro)
    {
        _pixels = quadro.Pixels.Span;
        _larguraOriginal = quadro.Largura;
        _alturaOriginal = quadro.Altura;
        _stride = quadro.Stride;
        if (_larguraOriginal < 2 || _alturaOriginal < 2 || _stride < 4L * _larguraOriginal ||
            _pixels.Length < (_alturaOriginal - 1L) * _stride + 4L * _larguraOriginal)
            throw new ArgumentException("Dimensões ou buffer BGRA8 inválidos.", nameof(quadro));

        double escala = Math.Min(1, Math.Min(640d / _larguraOriginal, 480d / _alturaOriginal));
        Largura = Math.Max(2, (int)Math.Round(_larguraOriginal * escala));
        Altura = Math.Max(2, (int)Math.Round(_alturaOriginal * escala));
        _paraOriginal = new Vector2((float)_larguraOriginal / Largura, (float)_alturaOriginal / Altura);
    }

    public int Largura { get; }
    public int Altura { get; }

    public Vector3 CorEm(Vector2 ponto)
    {
        Vector2 original = ParaOriginal(ponto);
        float x = Math.Clamp(original.X, 0, _larguraOriginal - 1);
        float y = Math.Clamp(original.Y, 0, _alturaOriginal - 1);
        int x0 = (int)x;
        int y0 = (int)y;
        int x1 = Math.Min(x0 + 1, _larguraOriginal - 1);
        int y1 = Math.Min(y0 + 1, _alturaOriginal - 1);
        var superior = Vector3.Lerp(LerRgb(x0, y0), LerRgb(x1, y0), x - x0);
        var inferior = Vector3.Lerp(LerRgb(x0, y1), LerRgb(x1, y1), x - x0);
        return Vector3.Lerp(superior, inferior, y - y0) * (1f / 255);
    }

    public PontoOlho? Normalizar(Vector2 ponto)
    {
        Vector2 original = ParaOriginal(ponto);
        var normalizado = new PontoOlho(original.X / (_larguraOriginal - 1), original.Y / (_alturaOriginal - 1));
        return normalizado.Normalizado ? normalizado : null;
    }

    private Vector2 ParaOriginal(Vector2 ponto) => (ponto + new Vector2(0.5f)) * _paraOriginal - new Vector2(0.5f);

    private Vector3 LerRgb(int x, int y)
    {
        int indice = y * _stride + x * 4;
        return new Vector3(_pixels[indice + 2], _pixels[indice + 1], _pixels[indice]);
    }
}

internal readonly record struct CaixaOlho(Vector2 Min, Vector2 Max)
{
    public Vector2 Tamanho => Max - Min;
    public Vector2 Centro => (Min + Max) / 2;
    public float Area => Math.Max(0, Tamanho.X) * Math.Max(0, Tamanho.Y);

    public CaixaOlho Recortar(float deslocamentoVertical, float ampliacao, int largura, int altura)
    {
        Vector2 centro = Centro + new Vector2(0, Tamanho.Y * deslocamentoVertical);
        Vector2 metade = Tamanho * (ampliacao / 2);
        return new CaixaOlho(Limitar(centro - metade, largura, altura), Limitar(centro + metade, largura, altura));
    }

    public bool ContemAmostra(Vector2 ponto) => ponto.X >= Min.X - 0.5f && ponto.X < Max.X - 0.5f &&
        ponto.Y >= Min.Y - 0.5f && ponto.Y < Max.Y - 0.5f;

    private static Vector2 Limitar(Vector2 ponto, int largura, int altura) => new(
        (int)Math.Clamp(ponto.X, 0, largura), (int)Math.Clamp(ponto.Y, 0, altura));
}

internal readonly record struct AjustePalmaOlho(Vector2 Preenchimento, Vector2 Escala)
{
    public Vector2 ParaImagem(Vector2 ponto) => (ponto - Preenchimento) * Escala;
}

internal readonly record struct RecorteMaoOlho(CaixaOlho Origem, CaixaOlho Rotacionado, Vector2 Vies,
    Vector2 CentroRotacao, Vector2 Preenchimento, float Cosseno, float Seno, float Escala)
{
    public Vector2 ParaRotacionado(Vector2 pontoTensor) => pontoTensor * Escala + Rotacionado.Min - Preenchimento;

    public Vector2 DesfazerRotacao(Vector2 ponto)
    {
        Vector2 deslocamento = ponto - CentroRotacao;
        return CentroRotacao + Vies + new Vector2(Cosseno * deslocamento.X - Seno * deslocamento.Y,
            Seno * deslocamento.X + Cosseno * deslocamento.Y);
    }
}

internal static class PreparoImagemOlho
{
    public const int LadoPalma = 192;
    public const int LadoMao = 224;

    public static AjustePalmaOlho PrepararPalma(ImagemRastreamentoOlho imagem, Span<float> tensor)
    {
        float escala = Math.Min((float)LadoPalma / imagem.Largura, (float)LadoPalma / imagem.Altura);
        int largura = Math.Clamp((int)(imagem.Largura * escala), 1, LadoPalma);
        int altura = Math.Clamp((int)(imagem.Altura * escala), 1, LadoPalma);
        int margemX = (LadoPalma - largura) / 2;
        int margemY = (LadoPalma - altura) / 2;
        var inversa = new Vector2((float)imagem.Largura / largura, (float)imagem.Altura / altura);
        tensor.Clear();
        for (int y = 0; y < altura; y++)
        for (int x = 0; x < largura; x++)
        {
            var origem = new Vector2(x + 0.5f, y + 0.5f) * inversa - new Vector2(0.5f);
            Escrever(tensor, (y + margemY) * LadoPalma + x + margemX, imagem.CorEm(origem));
        }

        return new AjustePalmaOlho(new Vector2(margemX, margemY), inversa);
    }

    public static RecorteMaoOlho? PrepararMao(ImagemRastreamentoOlho imagem, CaixaOlho caixaPalma,
        ReadOnlySpan<Vector2> pontosPalma, Span<float> tensor)
    {
        CaixaOlho origem = caixaPalma.Recortar(0, 4, imagem.Largura, imagem.Altura);
        Vector2 pulsoAoDedoMedio = pontosPalma[2] - pontosPalma[0];
        if (origem.Area <= 0 || pulsoAoDedoMedio.LengthSquared() < 1e-6f)
            return null;

        // O primeiro quadrado usa a diagonal do recorte para acomodar os cantos após a rotação.
        int ladoRotacionado = (int)origem.Tamanho.Length();
        var vies = origem.Min - new Vector2((int)(ladoRotacionado - origem.Tamanho.X) / 2,
            (int)(ladoRotacionado - origem.Tamanho.Y) / 2);
        Vector2 centro = origem.Centro - vies;
        float angulo = MathF.PI / 2 - MathF.Atan2(-pulsoAoDedoMedio.Y, pulsoAoDedoMedio.X);
        var (seno, cosseno) = MathF.SinCos(angulo);

        var min = new Vector2(float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity);
        foreach (var ponto in pontosPalma)
        {
            Vector2 delta = ponto - vies - centro;
            Vector2 rodado = centro + new Vector2(cosseno * delta.X + seno * delta.Y, -seno * delta.X + cosseno * delta.Y);
            min = Vector2.Min(min, rodado);
            max = Vector2.Max(max, rodado);
        }

        CaixaOlho recorte = new CaixaOlho(min, max).Recortar(-0.4f, 3, ladoRotacionado, ladoRotacionado);
        if (recorte.Area <= 0)
            return null;

        float ladoFinal = Math.Max(recorte.Tamanho.X, recorte.Tamanho.Y);
        var preenchimento = new Vector2((int)(ladoFinal - recorte.Tamanho.X) / 2, (int)(ladoFinal - recorte.Tamanho.Y) / 2);
        var transformacao = new RecorteMaoOlho(origem, recorte, vies, centro, preenchimento, cosseno, seno, ladoFinal / LadoMao);
        for (int y = 0; y < LadoMao; y++)
        for (int x = 0; x < LadoMao; x++)
        {
            // A amostragem inversa compõe o padding, o recorte e a rotação sem materializar bitmaps intermediários.
            Vector2 rodado = transformacao.ParaRotacionado(new Vector2(x + 0.5f, y + 0.5f)) - new Vector2(0.5f);
            Vector2 ponto = transformacao.DesfazerRotacao(rodado);
            Vector3 cor = recorte.ContemAmostra(rodado) && origem.ContemAmostra(ponto) ? imagem.CorEm(ponto) : Vector3.Zero;
            Escrever(tensor, y * LadoMao + x, cor);
        }

        return transformacao;
    }

    private static void Escrever(Span<float> tensor, int pixel, Vector3 cor)
    {
        int i = pixel * 3;
        tensor[i] = cor.X;
        tensor[i + 1] = cor.Y;
        tensor[i + 2] = cor.Z;
    }
}
