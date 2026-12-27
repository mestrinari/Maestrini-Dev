using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MaestriniDev.Infraestrutura.Camera;
using MaestriniDev.Infraestrutura.Visao;
using MaestriniDev.Nucleo.Olho;
using Microsoft.ML.OnnxRuntime;

internal static class OnnxChecks
{
    private const double ToleranciaDiagonal = 0.03;

    internal static QuadroPreviaOlho[] CriarQuadrosHomologacao()
    {
        var mao = Carregar("pointing_up.jpg");
        return [.. Enumerable.Range(0, 8).Select(i => CriarPrevia(Compor(mao, new Rect(120 + 32 * i, 128, 216, 227))))];
    }

    internal static async Task HomologarPublicacaoAsync(Action<bool, string> check)
    {
        var manifesto = ManifestoOnnxOlho.Ler();
        using var rastreador = (RastreadorMaoOnnx)await RastreadorMaoOnnx.PrepararAsync(CancellationToken.None);
        using var quadro = CriarQuadro(Carregar("pointing_up.jpg"), 1);
        var resultado = await rastreador.RastrearAsync(quadro, CancellationToken.None);
        check(resultado.Estado == EstadoAmostra.Valida && OrtEnv.Instance().GetVersionString() == manifesto.OnnxRuntime,
            $"O ONNX Runtime CPU {manifesto.OnnxRuntime} abriu os modelos publicados e detectou o indicador ({resultado.Estado})");

        using var processo = Process.GetCurrentProcess();
        var locais = processo.Modules.Cast<ProcessModule>().ToArray();
        foreach (string nome in new[] { "coreclr.dll", "onnxruntime.dll" })
        {
            string? local = locais.FirstOrDefault(modulo => nome.Equals(modulo.ModuleName, StringComparison.OrdinalIgnoreCase))?.FileName;
            string esperado = Path.Combine(AppContext.BaseDirectory, nome);
            check(Environment.Is64BitProcess && string.Equals(local, esperado, StringComparison.OrdinalIgnoreCase),
                $"{nome}: carregada do pacote x64. Esperada: {esperado}. Obtida: {local}");
        }
    }

    public static async Task ExecutarAsync(Action<bool, string> check)
    {
        var manifesto = ManifestoOnnxOlho.Ler();
        var inicio = Stopwatch.GetTimestamp();
        using var rastreador = (RastreadorMaoOnnx)await RastreadorMaoOnnx.PrepararAsync(CancellationToken.None);
        check(OrtEnv.Instance().GetVersionString() == "1.32.0", $"Os dois modelos carregam e aquecem em ONNX Runtime CPU 1.32.0 ({Stopwatch.GetElapsedTime(inicio).TotalMilliseconds:0} ms)");
        check(manifesto.Palma.Saidas[0].Nome == "Identity" && manifesto.Mao.Saidas[0].Nome == "Identity" &&
            manifesto.Mao.Saidas[3].Nome == "Identity_3", "O manifesto distingue tensores de imagem e coordenadas 3D pelo nome");
        Console.WriteLine($"ONNX: OpenCV Zoo {manifesto.Revisao}; palma {manifesto.Palma.Sha256}; mão {manifesto.Mao.Sha256}.");
        Console.WriteLine($"Limiares: palma {RastreadorMaoOnnx.EscoreMinimoPalma:F2}, NMS {RastreadorMaoOnnx.LimiarNmsPalma:F2}, mão {RastreadorMaoOnnx.EscoreMinimoMao:F2}.");

        var apontando = Carregar("pointing_up.jpg");
        var horizontal = Carregar("pointing_up_rotated.jpg");
        var vitoria = Carregar("victory.jpg");
        var marcaApontando = new Point(171, 66);
        var marcaHorizontal = new Point(308, 172);
        var marcaVitoria = new Point(201, 55);
        var esquerda = new Rect(16, 101, 275, 289);
        var direita = new Rect(345, 65, 275, 289);
        var inclinado = new Rect(171, 70, 298, 313);
        var rotacao = new RotateTransform(-28, inclinado.X + inclinado.Width / 2, inclinado.Y + inclinado.Height / 2);
        (string Nome, BitmapSource Imagem, Point Ponta)[] casos =
        [
            ("centro", apontando, marcaApontando),
            ("indicador horizontal", horizontal, marcaHorizontal),
            ("gesto de vitória", vitoria, marcaVitoria),
            ("lateral esquerda", Compor(apontando, esquerda), MoverMarca(apontando, marcaApontando, esquerda)),
            ("lateral direita", Compor(apontando, direita), MoverMarca(apontando, marcaApontando, direita)),
            ("mão inclinada a 28 graus", Compor(apontando, inclinado, rotacao),
                rotacao.Transform(MoverMarca(apontando, marcaApontando, inclinado)))
        ];

        int sequencia = 0;
        foreach (var caso in casos)
        {
            using var quadro = CriarQuadro(caso.Imagem, ++sequencia);
            inicio = Stopwatch.GetTimestamp();
            var amostra = await rastreador.RastrearAsync(quadro, CancellationToken.None);
            var tempo = Stopwatch.GetElapsedTime(inicio);
            var ponto = amostra.Marcacao;
            double erro = ponto is { } p
                ? Distancia(p.X * (quadro.Largura - 1) - caso.Ponta.X, p.Y * (quadro.Altura - 1) - caso.Ponta.Y) / Distancia(quadro.Largura, quadro.Altura)
                : double.PositiveInfinity;
            check(amostra.Identidade == quadro.Identidade && erro <= ToleranciaDiagonal,
                $"{caso.Nome}: {amostra.Estado}, erro {erro:P2} da diagonal, {tempo.TotalMilliseconds:0.0} ms");
        }

        (string Nome, BitmapSource Imagem)[] negativos =
        [
            ("gato e cachorro", Carregar("cats_and_dogs.jpg")),
            ("fundo uniforme", Desenhar(320, 240, dc => dc.DrawRectangle(Brushes.DimGray, null, new Rect(0, 0, 320, 240)))),
            ("figuras geométricas", Desenhar(480, 640, dc =>
            {
                dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(0, 0, 480, 640));
                dc.DrawEllipse(Brushes.Gold, null, new Point(200, 320), 62, 88);
                dc.DrawRectangle(Brushes.Teal, null, new Rect(288, 125, 170, 112));
            }))
        ];
        foreach (var caso in negativos)
        {
            using var quadro = CriarQuadro(caso.Imagem, ++sequencia);
            inicio = Stopwatch.GetTimestamp();
            var amostra = await rastreador.RastrearAsync(quadro, CancellationToken.None);
            check(amostra.Estado == EstadoAmostra.SemMao && amostra.Marcacao is null,
                $"{caso.Nome}: {amostra.Estado}, {Stopwatch.GetElapsedTime(inicio).TotalMilliseconds:0.0} ms");
        }

        using (var quadro = CriarQuadro(Carregar("right_hands.jpg"), ++sequencia))
        {
            inicio = Stopwatch.GetTimestamp();
            var amostra = await rastreador.RastrearAsync(quadro, CancellationToken.None);
            check(amostra.Estado == EstadoAmostra.Ambigua && amostra.Marcacao is null,
                $"Duas mãos visíveis: {amostra.Estado}, {Stopwatch.GetElapsedTime(inicio).TotalMilliseconds:0.0} ms");
        }

        var quaseEscuro = Desenhar(640, 480, dc =>
        {
            dc.DrawImage(Compor(apontando, inclinado, rotacao), new Rect(0, 0, 640, 480));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(250, 0, 0, 0)), null, new Rect(0, 0, 640, 480));
        });
        using (var quadro = CriarQuadro(quaseEscuro, ++sequencia))
        {
            var amostra = await rastreador.RastrearAsync(quadro, CancellationToken.None);
            check(amostra.Estado == EstadoAmostra.SemMao && amostra.Marcacao is null,
                $"Uma mão inclinada em quadro escurecido para cerca de 2% do brilho deixa de produzir ponto ({amostra.Estado})");
        }

        VerificarContratoEIntegridade(manifesto, check);
        await CameraChecks.VerificarAtivacaoOnnxAsync(CriarPrevia(apontando),
            [CriarPrevia(Compor(apontando, new Rect(90, 22, 190, 200))),
             CriarPrevia(Compor(apontando, new Rect(365, 22, 190, 200))),
             CriarPrevia(Compor(apontando, new Rect(90, 275, 190, 200))),
             CriarPrevia(Compor(apontando, new Rect(365, 275, 190, 200)))],
            CriarPrevia(negativos[0].Imagem), check);
    }

    private static void VerificarContratoEIntegridade(ManifestoOnnxOlho manifesto, Action<bool, string> check)
    {
        using var modelo = new InferenceSession(Path.Combine(RastreadorMaoOnnx.PastaModelos, manifesto.Mao.Arquivo));
        var tensores = manifesto.Mao.Saidas.Select(saida => saida.Nome == "Identity"
            ? saida with { Dimensoes = [1, 1] } : saida).ToArray();
        VerificarErro(() => ModeloOnnxOlho.ValidarMetadados(modelo.OutputMetadata, tensores), "Identity", "Metadado incompatível é rejeitado", check);
        var pasta = Directory.CreateTempSubdirectory("Panda-Olho-E3-");
        var caminho = Path.Combine(pasta.FullName, manifesto.Palma.Arquivo);
        try
        {
            VerificarErro(() => RastreadorMaoOnnx.Abrir(pasta.FullName), manifesto.Palma.Arquivo, "Modelo ausente identifica o arquivo", check);
            File.WriteAllText(caminho, "version https://git-lfs.github.com/spec/v1\n");
            VerificarErro(() => RastreadorMaoOnnx.Abrir(pasta.FullName), "Git LFS", "Ponteiro Git LFS é rejeitado", check);
            using (var invalido = File.Create(caminho))
                invalido.SetLength(manifesto.Palma.Bytes);
            VerificarErro(() => RastreadorMaoOnnx.Abrir(pasta.FullName), "SHA-256", "Binário de tamanho correto e hash divergente é rejeitado", check);
        }
        finally
        {
            File.Delete(caminho);
            pasta.Delete();
        }
    }

    private static void VerificarErro(Action executar, string trecho, string caso, Action<bool, string> check)
    {
        try { executar(); }
        catch (InvalidDataException erro)
        {
            check(erro.Message.Contains(trecho, StringComparison.Ordinal), caso);
            return;
        }
        check(false, caso);
    }

    private static BitmapSource Carregar(string nome) => BitmapFrame.Create(
        new Uri(Path.Combine(AppContext.BaseDirectory, "ImagensE3", nome)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

    private static QuadroCamera CriarQuadro(BitmapSource imagem, int sequencia)
    {
        var previa = CriarPrevia(imagem);
        return new QuadroCamera(new IdentidadeQuadro(1, sequencia, Stopwatch.GetTimestamp()), previa.Largura,
            previa.Altura, previa.Stride, previa.Pixels);
    }

    private static QuadroPreviaOlho CriarPrevia(BitmapSource imagem)
    {
        var bgra = new FormatConvertedBitmap(imagem, PixelFormats.Bgra32, null, 0);
        int stride = bgra.PixelWidth * 4;
        byte[] pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);
        return new QuadroPreviaOlho(bgra.PixelWidth, bgra.PixelHeight, stride, pixels);
    }

    private static Point MoverMarca(BitmapSource imagem, Point marca, Rect destino) => new(
        destino.X + marca.X * destino.Width / imagem.PixelWidth, destino.Y + marca.Y * destino.Height / imagem.PixelHeight);

    private static BitmapSource Compor(BitmapSource foto, Rect destino, Transform? rotacao = null) => Desenhar(640, 480, dc =>
    {
        dc.DrawRectangle(Brushes.Gray, null, new Rect(0, 0, 640, 480));
        if (rotacao is not null)
            dc.PushTransform(rotacao);
        dc.DrawImage(foto, destino);
        if (rotacao is not null)
            dc.Pop();
    });

    private static BitmapSource Desenhar(int largura, int altura, Action<DrawingContext> desenhar)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            desenhar(dc);
        var bitmap = new RenderTargetBitmap(largura, altura, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static double Distancia(double x, double y) => Math.Sqrt(x * x + y * y);
}
