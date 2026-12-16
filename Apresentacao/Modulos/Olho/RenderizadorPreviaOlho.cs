using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MaestriniDev.Infraestrutura.Camera;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal sealed class RenderizadorPreviaOlho(Image imagem)
{
    private WriteableBitmap? _bitmap;

    public void Exibir(QuadroPreviaOlho quadro)
    {
        imagem.Dispatcher.VerifyAccess();
        if (_bitmap is null || _bitmap.PixelWidth != quadro.Largura || _bitmap.PixelHeight != quadro.Altura)
        {
            _bitmap = new WriteableBitmap(quadro.Largura, quadro.Altura, 96, 96, PixelFormats.Bgr32, null);
            imagem.Source = _bitmap;
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, quadro.Largura, quadro.Altura), quadro.Pixels, quadro.Stride, 0);
    }

    public void Limpar()
    {
        imagem.Source = null;
        _bitmap = null;
    }
}
