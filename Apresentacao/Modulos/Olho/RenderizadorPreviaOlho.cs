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
    private readonly FrameworkElement? _marcadorCanto;
    private readonly FrameworkElement? _cursorEnsaio;
    private readonly FrameworkElement? _alvoEnsaio;
    private bool _espelhada;
    private AreaAtivaOlho _area = AreaAtivaOlho.Padrao;
    private AreaAtivaOlho? _areaProposta;
    private WriteableBitmap? _bitmap;
    private PontoOlho? _marcacao;
    private PontoOlho? _canto;
    private PontoOlho? _ponteiroVirtual;
    private PontoOlho? _alvoVirtual;

    public RenderizadorPreviaOlho(Image imagem, Canvas? sobreposicao = null, FrameworkElement? marcador = null,
        bool espelhada = true, FrameworkElement? retanguloArea = null, FrameworkElement? marcadorCanto = null,
        FrameworkElement? cursorEnsaio = null, FrameworkElement? alvoEnsaio = null)
    {
        _imagem = imagem;
        _sobreposicao = sobreposicao;
        _marcador = marcador;
        _retanguloArea = retanguloArea;
        _marcadorCanto = marcadorCanto;
        _cursorEnsaio = cursorEnsaio;
        _alvoEnsaio = alvoEnsaio;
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
        PosicionarCanto();
        PosicionarEnsaio();
    }

    internal void MostrarEnsaio(PontoOlho? cursor, PontoOlho? alvo)
    {
        _ponteiroVirtual = cursor;
        _alvoVirtual = alvo;
        PosicionarEnsaio();
    }

    private void PosicionarEnsaio()
    {
        var area = _areaProposta ?? _area;
        Posicionar(_alvoEnsaio, _alvoVirtual);
        Posicionar(_cursorEnsaio, _ponteiroVirtual);

        void Posicionar(FrameworkElement? marcador, PontoOlho? relativo)
        {
            if (marcador is null)
                return;

            if (relativo is not { } p || ProjetarNaPrevia(
                new PontoOlho(area.Esquerda + p.X * area.Largura, area.Topo + p.Y * area.Altura), espelhada: false) is not { } ponto)
            {
                marcador.Visibility = Visibility.Collapsed;
                return;
            }

            Canvas.SetLeft(marcador, ponto.X - marcador.Width / 2);
            Canvas.SetTop(marcador, ponto.Y - marcador.Height / 2);
            marcador.Visibility = Visibility.Visible;
        }
    }

    internal void MostrarCanto(PontoOlho? canto)
    {
        if (_canto == canto)
            return;

        _canto = canto;
        PosicionarCanto();
    }

    private void PosicionarCanto()
    {
        if (_marcadorCanto is not { } marcador)
            return;

        if (_canto is not { } orientado || ProjetarNaPrevia(orientado, espelhada: false) is not { } ponto)
        {
            marcador.Visibility = Visibility.Collapsed;
            return;
        }

        Canvas.SetLeft(marcador, ponto.X - marcador.Width / 2);
        Canvas.SetTop(marcador, ponto.Y - marcador.Height / 2);
        marcador.Visibility = Visibility.Visible;
    }

    private void PosicionarArea()
    {
        if (_retanguloArea is null || _sobreposicao is null)
            return;

        var area = _areaProposta ?? _area;
        if (_bitmap is null || !area.Valida ||
            ProjetarNaPrevia(new PontoOlho(area.Esquerda, area.Topo), espelhada: false) is not { } superior ||
            ProjetarNaPrevia(new PontoOlho(area.Direita, area.Base), espelhada: false) is not { } inferior)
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

    internal void MostrarAreaProposta(AreaAtivaOlho? area)
    {
        if (_areaProposta == area)
            return;

        _areaProposta = area;
        PosicionarArea();
        PosicionarEnsaio();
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
        MostrarEnsaio(null, null);
        MostrarAreaProposta(null);
        MostrarCanto(null);
        PosicionarArea();
        LimparMarcacao();
    }
}
