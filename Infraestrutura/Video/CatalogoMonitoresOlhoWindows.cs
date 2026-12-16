using System.Runtime.InteropServices;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Infraestrutura.Video;

internal sealed record MonitorOlho(string Id, string Nome, bool Primario, LimitesMonitorOlho Limites)
{
    public string Descricao => $"{Nome} · {Limites.Largura} × {Limites.Altura}{(Primario ? " · primário" : "")}";
}

internal static class CatalogoMonitoresOlhoWindows
{
    private const uint MonitorPrimario = 0x01;

    public static IReadOnlyList<MonitorOlho> Listar()
    {
        nint contexto = ContextoDpiOlhoWindows.Entrar();
        if (contexto == 0)
            return [];

        try
        {
            var monitores = new List<MonitorOlho>();
            bool listou = EnumDisplayMonitors(0, 0, (monitor, _, _, _) => Adicionar(monitor, monitores), 0);
            return listou ? monitores.OrderByDescending(monitor => monitor.Primario)
                .ThenBy(monitor => monitor.Id, StringComparer.Ordinal).ToArray() : [];
        }
        finally
        {
            ContextoDpiOlhoWindows.Restaurar(contexto);
        }
    }

    private static bool Adicionar(nint monitor, List<MonitorOlho> monitores)
    {
        if (!TentarLer(monitor, out var info, out var limites))
            return true;

        var tela = new DispositivoVideo { Tamanho = (uint)Marshal.SizeOf<DispositivoVideo>() };
        string nome = info.Id.Split('\\')[^1];
        if (EnumDisplayDevices(info.Id, 0, ref tela, 0) && !string.IsNullOrWhiteSpace(tela.Nome))
            nome = $"{nome} ({tela.Nome})";

        monitores.Add(new MonitorOlho(info.Id, nome, (info.Flags & MonitorPrimario) != 0, limites));
        return true;
    }

    internal static bool ConfereDestino(PontoTelaOlho ponto, AlvoCursorOlho alvo)
    {
        // O chamador já está no contexto DPI físico estabelecido para SetCursorPos.
        nint monitor = MonitorFromPoint(new PontoNativo(ponto.X, ponto.Y), 0);
        return monitor != 0 && TentarLer(monitor, out var info, out var limites) && info.Id == alvo.Id && limites == alvo.Limites;
    }

    private static bool TentarLer(nint monitor, out InfoMonitor info, out LimitesMonitorOlho limites)
    {
        info = new InfoMonitor { Tamanho = (uint)Marshal.SizeOf<InfoMonitor>() };
        limites = default;
        if (!GetMonitorInfo(monitor, ref info) || string.IsNullOrEmpty(info.Id))
            return false;

        var area = info.Monitor;
        long largura = (long)area.Direita - area.Esquerda;
        long altura = (long)area.Base - area.Topo;
        if (largura is <= 0 or > int.MaxValue || altura is <= 0 or > int.MaxValue)
            return false;

        limites = new LimitesMonitorOlho(area.Esquerda, area.Topo, (int)largura, (int)altura);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PontoNativo(int x, int y)
    {
        public readonly int X = x;
        public readonly int Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Retangulo
    {
        public int Esquerda;
        public int Topo;
        public int Direita;
        public int Base;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct InfoMonitor
    {
        public uint Tamanho;
        public Retangulo Monitor;
        public Retangulo Trabalho;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Id;
    }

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

    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool EnumeradorMonitores(nint monitor, nint contexto, nint retangulo, nint dados);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(nint contexto, nint recorte, EnumeradorMonitores enumerar, nint dados);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromPoint(PontoNativo ponto, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref InfoMonitor info);

    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string? dispositivo, uint indice, ref DispositivoVideo resultado, uint flags);

}
