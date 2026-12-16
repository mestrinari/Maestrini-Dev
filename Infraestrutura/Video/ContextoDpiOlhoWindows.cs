using System.Runtime.InteropServices;

namespace MaestriniDev.Infraestrutura.Video;

internal static class ContextoDpiOlhoWindows
{
    private static readonly nint PorMonitorV2 = new(-4);

    public static nint Entrar() => SetThreadDpiAwarenessContext(PorMonitorV2);

    public static void Restaurar(nint anterior) => SetThreadDpiAwarenessContext(anterior);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint SetThreadDpiAwarenessContext(nint contexto);
}
