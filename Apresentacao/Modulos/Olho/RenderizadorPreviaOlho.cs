using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal sealed class RenderizadorPreviaOlho
{
    private readonly Image _imagem;
    private readonly Canvas? _sobreposicao;
    private readonly FrameworkElement? _marcador;
    private readonly FrameworkElement? _retanguloArea;
    private bool _espelhada;
    private AreaAtivaOlho _area = AreaAtivaOlho.Padrao;
    private WriteableBitmap? _bitmap;
    private PontoOlho? _marcacao;

    public RenderizadorPreviaOlho(Image imagem, Canvas? sobreposicao = null, FrameworkElement? marcador = null,
        bool espelhada = true, FrameworkElement? retanguloArea = null)
    {
        _imagem = imagem;
        _sobreposicao = sobreposicao;
        _marcador = marcador;
        _retanguloArea = retanguloArea;
        _espelhada = espelhada;
        _imagem.RenderTransformOrigin = new Point(0.5, 0.5);
        _imagem.RenderTransform = new ScaleTransform(espelhada ? -1 : 1, 1);
        if (_sobreposicao is not null)
            _sobreposicao.SizeChanged += (_, _) => PosicionarSobreposicoes();
    }

    public void Configurar(ConfiguracaoOlho configuracao)
    {
        if (_area == configuracao.Area && _espelhada == configuracao.Espelhada)
            return;

        _area = configuracao.Area;
        _espelhada = configuracao.Espelhada;
        _imagem.RenderTransform = new ScaleTransform(_espelhada ? -1 : 1, 1);
        PosicionarSobreposicoes();
    }

    public void Exibir(QuadroCamera quadro, AmostraRastreamento? amostra = null)
    {
        _imagem.Dispatcher.VerifyAccess();
        if (_bitmap is null || _bitmap.PixelWidth != quadro.Largura || _bitmap.PixelHeight != quadro.Altura)
        {
            _bitmap = new WriteableBitmap(quadro.Largura, quadro.Altura, 96, 96, PixelFormats.Bgr32, null);
            _imagem.Source = _bitmap;
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, quadro.Largura, quadro.Altura), quadro.Buffer, quadro.Stride, 0);
        _marcacao = amostra?.Identidade == quadro.Identidade ? amostra.Value.Marcacao : null;
        PosicionarSobreposicoes();
    }

    private void PosicionarSobreposicoes()
    {
        PosicionarArea();
        PosicionarMarcacao();
    }

    private void PosicionarArea()
    {
        if (_retanguloArea is null || _sobreposicao is null)
            return;

        if (_bitmap is null || !_area.Valida ||
            ProjetarNaPrevia(new PontoOlho(_area.Esquerda, _area.Topo), espelhada: false) is not { } superior ||
            ProjetarNaPrevia(new PontoOlho(_area.Direita, _area.Base), espelhada: false) is not { } inferior)
        {
            _retanguloArea.Visibility = Visibility.Collapsed;
            return;
        }

        Canvas.SetLeft(_retanguloArea, superior.X);
        Canvas.SetTop(_retanguloArea, superior.Y);
        _retanguloArea.Width = inferior.X - superior.X;
        _retanguloArea.Height = inferior.Y - superior.Y;
        _retanguloArea.Visibility = Visibility.Visible;
    }

    private void PosicionarMarcacao()
    {
        if (_marcador is null || _sobreposicao is null)
            return;

        if (_bitmap is null || _marcacao is not { } normalizado ||
            ProjetarNaPrevia(normalizado, _espelhada) is not { } ponto)
        {
            _marcador.Visibility = Visibility.Collapsed;
            return;
        }

        Canvas.SetLeft(_marcador, ponto.X - _marcador.Width / 2);
        Canvas.SetTop(_marcador, ponto.Y - _marcador.Height / 2);
        _marcador.Visibility = Visibility.Visible;
    }

    private PontoOlho? ProjetarNaPrevia(PontoOlho normalizado, bool espelhada) => _bitmap is null || _sobreposicao is null
        ? null : GeometriaPreviaOlho.Projetar(normalizado, _bitmap.PixelWidth, _bitmap.PixelHeight,
            _sobreposicao.ActualWidth, _sobreposicao.ActualHeight, espelhada);

    public void LimparMarcacao()
    {
        _marcacao = null;
        PosicionarMarcacao();
    }

    public void Limpar()
    {
        _imagem.Source = null;
        _bitmap = null;
        PosicionarArea();
        LimparMarcacao();
    }
}
