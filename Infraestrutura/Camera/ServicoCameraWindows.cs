using System.Runtime.InteropServices;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using WinRT;

namespace MaestriniDev.Infraestrutura.Camera;

internal sealed class ServicoCameraWindows(TimeProvider? relogio = null) : IServicoCameraOlho
{
    private readonly TimeProvider _relogio = relogio ?? TimeProvider.System;

    public async Task<IReadOnlyList<CameraOlho>> ListarAsync()
    {
        var cameras = new List<CameraOlho>();
        foreach (var grupo in await MediaFrameSourceGroup.FindAllAsync())
        {
            var fontesColoridas = grupo.SourceInfos.Where(fonte => fonte.SourceKind == MediaFrameSourceKind.Color);
            var fonte = fontesColoridas.FirstOrDefault(fonte => fonte.MediaStreamType == MediaStreamType.VideoPreview)
                ?? fontesColoridas.FirstOrDefault(fonte => fonte.MediaStreamType == MediaStreamType.VideoRecord);
            if (fonte is not null)
                cameras.Add(new CameraOlho(grupo.Id, fonte.Id, grupo.DisplayName));
        }

        return cameras.OrderBy(camera => camera.Nome, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(camera => camera.GrupoId, StringComparer.Ordinal).ToArray();
    }

    public async Task<ICapturaCameraOlho> AbrirAsync(CameraOlho camera, Action<QuadroPreviaOlho> quadroRecebido,
        Action<Exception> capturaFalhou, CancellationToken cancelamento)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("A inicialização da câmera requer a thread STA da janela.");

        var grupo = await MediaFrameSourceGroup.FromIdAsync(camera.GrupoId);
        cancelamento.ThrowIfCancellationRequested();
        if (grupo is null)
            throw new InvalidOperationException("A câmera selecionada saiu da lista. Atualize as câmeras.");

        var captura = new Captura(quadroRecebido, capturaFalhou, _relogio);
        try
        {
            await captura.IniciarAsync(grupo, camera.FonteId, cancelamento);
            return captura;
        }
        catch (Exception erro)
        {
            try
            {
                await captura.DisposeAsync();
            }
            catch (Exception erroDeLimpeza)
            {
                throw new AggregateException("Erro ao liberar a câmera após a abertura.", erro, erroDeLimpeza);
            }

            throw;
        }
    }

    internal static QuadroPreviaOlho CopiarBgra(ReadOnlySpan<byte> origem, int offset, int stride, int largura, int altura,
        long? recebidoEm = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(largura);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(altura);
        int tamanhoLinha = checked(largura * 4);
        long ultimaLinha = offset + (altura - 1L) * stride;
        if (Math.Abs((long)stride) < tamanhoLinha || Math.Min(offset, ultimaLinha) < 0 ||
            Math.Max(offset, ultimaLinha) + tamanhoLinha > origem.Length)
            throw new ArgumentException("O plano BGRA8 excede os limites do buffer da câmera.", nameof(origem));

        var pixels = GC.AllocateUninitializedArray<byte>(checked(tamanhoLinha * altura));
        if (stride == tamanhoLinha)
        {
            origem.Slice(offset, pixels.Length).CopyTo(pixels);
        }
        else
        {
            for (int linha = 0; linha < altura; linha++)
                origem.Slice(offset + linha * stride, tamanhoLinha).CopyTo(pixels.AsSpan(linha * tamanhoLinha));
        }

        return new QuadroPreviaOlho(largura, altura, tamanhoLinha, pixels, recebidoEm);
    }

    private static unsafe QuadroPreviaOlho CopiarBitmap(SoftwareBitmap bitmap, long recebidoEm)
    {
        using var buffer = bitmap.LockBuffer(BitmapBufferAccessMode.Read);
        using var referencia = buffer.CreateReference();
        var plano = buffer.GetPlaneDescription(0);

        // IMemoryBufferByteAccess expõe o endereço e a capacidade enquanto a referência do plano estiver aberta.
        var iid = new Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D");
        var objeto = ((IWinRTObject)referencia).NativeObject;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(objeto.ThisPtr, in iid, out nint acesso));
        try
        {
            var tabela = *(nint**)acesso;
            var obterBuffer = (delegate* unmanaged[Stdcall]<nint, byte**, uint*, int>)tabela[3];
            byte* endereco;
            uint capacidade;
            Marshal.ThrowExceptionForHR(obterBuffer(acesso, &endereco, &capacidade));
            if (endereco is null)
                throw new InvalidOperationException("A câmera retornou um buffer de vídeo vazio.");

            return CopiarBgra(new ReadOnlySpan<byte>(endereco, checked((int)capacidade)), plano.StartIndex,
                plano.Stride, bitmap.PixelWidth, bitmap.PixelHeight, recebidoEm);
        }
        finally
        {
            Marshal.Release(acesso);
        }
    }

    private sealed class Captura(Action<QuadroPreviaOlho> quadroRecebido, Action<Exception> capturaFalhou,
        TimeProvider relogio) : ICapturaCameraOlho
    {
        private readonly object _sincronizacao = new();
        private readonly MediaCapture _captura = new();
        private MediaFrameReader? _leitor;
        private bool _leitorIniciado;
        private bool _encerrada;

        public string Formato { get; private set; } = "";

        public async Task IniciarAsync(MediaFrameSourceGroup grupo, string fonteId, CancellationToken cancelamento)
        {
            _captura.Failed += CapturaFalhou;
            await _captura.InitializeAsync(new MediaCaptureInitializationSettings
            {
                SourceGroup = grupo,
                StreamingCaptureMode = StreamingCaptureMode.Video,
                SharingMode = MediaCaptureSharingMode.SharedReadOnly,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu
            });
            cancelamento.ThrowIfCancellationRequested();

            if (!_captura.FrameSources.TryGetValue(fonteId, out var fonte) || fonte.Info.SourceKind != MediaFrameSourceKind.Color)
                throw new InvalidOperationException("A fonte colorida da câmera está indisponível. Atualize as câmeras.");

            _leitor = await _captura.CreateFrameReaderAsync(fonte);
            cancelamento.ThrowIfCancellationRequested();
            _leitor.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            _leitor.FrameArrived += QuadroDisponivel;
            var status = await _leitor.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success)
                throw new InvalidOperationException($"O leitor da câmera não iniciou ({status}).");

            _leitorIniciado = true;
            cancelamento.ThrowIfCancellationRequested();
            var formato = fonte.CurrentFormat;
            var dimensoes = formato.VideoFormat;
            var taxa = formato.FrameRate;
            Formato = $"{formato.Subtype} · {dimensoes.Width} × {dimensoes.Height}";
            if (taxa.Denominator != 0)
                Formato += $" · {(double)taxa.Numerator / taxa.Denominator:0.##} fps";
        }

        private void QuadroDisponivel(MediaFrameReader leitor, MediaFrameArrivedEventArgs args)
        {
            lock (_sincronizacao)
            {
                if (_encerrada)
                    return;

                try
                {
                    using var quadro = leitor.TryAcquireLatestFrame();
                    long recebidoEm = relogio.GetTimestamp();
                    using var bitmap = quadro?.VideoMediaFrame?.SoftwareBitmap;
                    if (bitmap is null)
                        return;

                    if (bitmap.BitmapPixelFormat == BitmapPixelFormat.Bgra8 && bitmap.BitmapAlphaMode == BitmapAlphaMode.Ignore)
                    {
                        quadroRecebido(CopiarBitmap(bitmap, recebidoEm));
                    }
                    else
                    {
                        using var convertido = SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
                        quadroRecebido(CopiarBitmap(convertido, recebidoEm));
                    }
                }
                catch (Exception erro)
                {
                    capturaFalhou(erro);
                }
            }
        }

        private void CapturaFalhou(MediaCapture sender, MediaCaptureFailedEventArgs args) =>
            capturaFalhou(new COMException(args.Message, unchecked((int)args.Code)));

        public async ValueTask DisposeAsync()
        {
            lock (_sincronizacao)
            {
                if (_encerrada)
                    return;

                _encerrada = true;
            }

            try
            {
                _captura.Failed -= CapturaFalhou;
            }
            finally
            {
                try
                {
                    if (_leitor is not null)
                    {
                        _leitor.FrameArrived -= QuadroDisponivel;
                        if (_leitorIniciado)
                            await _leitor.StopAsync();
                    }
                }
                finally
                {
                    try
                    {
                        _leitor?.Dispose();
                    }
                    finally
                    {
                        _captura.Dispose();
                    }
                }
            }
        }
    }
}
