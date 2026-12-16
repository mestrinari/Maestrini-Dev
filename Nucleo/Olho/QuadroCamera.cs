namespace MaestriniDev.Nucleo.Olho;

internal readonly record struct IdentidadeQuadro(long SessaoId, long Sequencia, long RecebidoEm);

internal sealed class QuadroCamera(
    IdentidadeQuadro identidade, int largura, int altura, int stride, byte[] pixels, Action? aoLiberar = null) : IDisposable
{
    private byte[]? _pixels = pixels;

    public IdentidadeQuadro Identidade { get; } = identidade;
    public int Largura { get; } = largura;
    public int Altura { get; } = altura;
    public int Stride { get; } = stride;
    public ReadOnlyMemory<byte> Pixels => Buffer;

    // WritePixels recebe um Array. Os consumidores tratam a cópia gerenciada como somente leitura.
    internal byte[] Buffer => Volatile.Read(ref _pixels) ?? throw new ObjectDisposedException(nameof(QuadroCamera));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _pixels, null) is not null)
            aoLiberar?.Invoke();
    }
}
