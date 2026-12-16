using System.Runtime.InteropServices;
using MaestriniDev.Infraestrutura.Video;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Infraestrutura.Entrada;

internal sealed class ControladorCursorOlhoWindows : ISaidaCursorOlho
{
    internal const int MonitorInvalido = 1461;

    public ResultadoSaidaCursorOlho Mover(PontoTelaOlho destino, AlvoCursorOlho alvo, Func<bool> autorizar)
    {
        nint contexto = ContextoDpiOlhoWindows.Entrar();
        if (contexto == 0)
            return new ResultadoSaidaCursorOlho(Marshal.GetLastPInvokeError());

        try
        {
            if (!CatalogoMonitoresOlhoWindows.ConfereDestino(destino, alvo))
                return new ResultadoSaidaCursorOlho(MonitorInvalido);

            if (!autorizar())
                return default;

            return SetCursorPos(destino.X, destino.Y) ? default : new ResultadoSaidaCursorOlho(Marshal.GetLastPInvokeError());
        }
        finally
        {
            ContextoDpiOlhoWindows.Restaurar(contexto);
        }
    }

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);
}
