using System.Runtime.InteropServices;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Infraestrutura.Video;

internal sealed record MonitorOlho(string Id, string Nome, bool Primario, LimitesMonitorOlho Limites)
{
    public string Descricao => $"{Nome} · {Limites.Largura} × {Limites.Altura}{(Primario ? " · primário" : "")}";
}

internal static class CatalogoMonitoresOlhoWindows
{
    private const uint AnexadoAoDesktop = 0x01;
    private const uint Primario = 0x04;
    private const uint DriverDeEspelhamento = 0x08;
    private const int ModoAtual = -1;

    public static IReadOnlyList<MonitorOlho> Listar()
    {
        var monitores = new List<MonitorOlho>();
        for (uint indice = 0; ; indice++)
        {
            var dispositivo = NovoDispositivo();
            if (!EnumDisplayDevices(null, indice, ref dispositivo, 0))
                break;

            if ((dispositivo.Flags & AnexadoAoDesktop) == 0 || (dispositivo.Flags & DriverDeEspelhamento) != 0)
                continue;

            var modo = new ModoVideo { Tamanho = (ushort)Marshal.SizeOf<ModoVideo>() };
            if (!EnumDisplaySettings(dispositivo.Id, ModoAtual, ref modo))
                continue;

            var limites = new LimitesMonitorOlho(modo.X, modo.Y, modo.Largura, modo.Altura);
            if (!limites.Valido)
                continue;

            var tela = NovoDispositivo();
            string nome = dispositivo.Id.Split('\\')[^1];
            if (EnumDisplayDevices(dispositivo.Id, 0, ref tela, 0) && !string.IsNullOrWhiteSpace(tela.Nome))
                nome = $"{nome} ({tela.Nome})";

            monitores.Add(new MonitorOlho(dispositivo.Id, nome, (dispositivo.Flags & Primario) != 0, limites));
        }

        return monitores.OrderByDescending(monitor => monitor.Primario).ThenBy(monitor => monitor.Id, StringComparer.Ordinal).ToArray();
    }

    private static DispositivoVideo NovoDispositivo() => new() { Tamanho = (uint)Marshal.SizeOf<DispositivoVideo>() };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DispositivoVideo
    {
        public uint Tamanho;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Nome;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string IdHardware;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Chave;
    }

    // Layout Unicode de DEVMODEW, com os campos do modo de vídeo consultados pelo Olho.
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct ModoVideo
    {
        [FieldOffset(68)] public ushort Tamanho;
        [FieldOffset(76)] public int X;
        [FieldOffset(80)] public int Y;
        [FieldOffset(172)] public int Largura;
        [FieldOffset(176)] public int Altura;
    }

    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string? dispositivo, uint indice, ref DispositivoVideo resultado, uint flags);

    // EnumDisplaySettingsW devolve o modo em pixels físicos, independentemente da escala WPF.
    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string dispositivo, int indiceModo, ref ModoVideo modo);
}
