namespace MaestriniDev.Infraestrutura.Camera;

internal sealed record CameraOlho(string GrupoId, string FonteId, string Nome);

internal sealed record QuadroPreviaOlho(int Largura, int Altura, int Stride, byte[] Pixels, long? RecebidoEm = null);

internal interface IServicoCameraOlho
{
    Task<IReadOnlyList<CameraOlho>> ListarAsync();

    Task<ICapturaCameraOlho> AbrirAsync(CameraOlho camera, Action<QuadroPreviaOlho> quadroRecebido,
        Action<Exception> capturaFalhou, CancellationToken cancelamento);
}

internal interface ICapturaCameraOlho : IAsyncDisposable
{
    string Formato { get; }
}
