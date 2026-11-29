using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace MaestriniDev.Services;

public sealed record NetworkConnection(DateTimeOffset FirstSeen, DateTimeOffset LastSeen,
    string Protocol, int Pid, string Process, string Local, string Remote, string State, bool Active)
{
    public string Key => $"{Protocol}|{Pid}|{Local}|{Remote}";
    public string Seen => LastSeen.ToLocalTime().ToString("HH:mm:ss");
}

// IP Helper tables include all processes and IPv4/IPv6. UDP exposes local binds, not peers.
public sealed class SystemNetworkMonitor
{
    private readonly Dictionary<string, NetworkConnection> _history = [];
    private static readonly Dictionary<int, (string Name, long Tick)> ProcessNameCache = [];
    private static readonly object ProcessCacheGate = new();
    private const long ProcessCacheTtlMs = 10_000;
    private readonly object _gate = new();
    private readonly object _sampleGate = new();
    private readonly Func<NetworkConnection[]> _read;
    private readonly TimeProvider _time;
    private long _generation;
    public const int Limit = 5000;

    public SystemNetworkMonitor() : this(ReadConnections, TimeProvider.System) { }

    internal SystemNetworkMonitor(Func<NetworkConnection[]> read, TimeProvider time)
    {
        _read = read;
        _time = time;
    }

    public NetworkConnection[] Refresh()
    {
        lock (_sampleGate)
        {
            long generation;
            lock (_gate) generation = _generation;
            var now = _time.GetUtcNow();
            var current = _read(); // A failed sample does not change the history.
            lock (_gate)
                return generation == _generation ? Merge(current, now) : [];
        }
    }

    private NetworkConnection[] Merge(NetworkConnection[] current, DateTimeOffset now)
    {
        foreach (var key in _history.Keys.ToArray())
            if (_history[key].Active) _history[key] = _history[key] with { Active = false, State = "Não observada" };
        foreach (var row in current)
        {
            var first = _history.TryGetValue(row.Key, out var previous) && previous.LastSeen >= now.AddSeconds(-3)
                ? previous.FirstSeen : now;
            _history[row.Key] = row with { FirstSeen = first, LastSeen = now };
        }
        if (_history.Count > Limit)
            foreach (var row in _history.Values.OrderBy(x => x.Active).ThenBy(x => x.LastSeen).Take(_history.Count - Limit).ToArray())
                _history.Remove(row.Key);
        return _history.Values.OrderByDescending(x => x.Active).ThenByDescending(x => x.LastSeen).ToArray();
    }

    public void Clear()
    {
        lock (_gate)
        {
            _generation++;
            _history.Clear();
        }
    }

    public static NetworkConnection[] ReadConnections()
    {
        var rows = new List<NetworkConnection>();
        var names = new Dictionary<int, string>();
        foreach (var tcp in new[] { true, false })
        foreach (var ipv6 in new[] { false, true })
        {
            var bytes = ReadTable(tcp, ipv6);
            var size = tcp ? (ipv6 ? 56 : 24) : (ipv6 ? 28 : 12);
            int count = BitConverter.ToInt32(bytes, 0);
            if (count < 0 || count > (bytes.Length - 4) / size) throw new InvalidDataException("Tabela de rede inválida.");
            for (int i = 0, offset = 4; i < count; i++, offset += size)
            {
                uint Number(int field) => BitConverter.ToUInt32(bytes, offset + field);
                int Port(int field) => bytes[offset + field] * 256 + bytes[offset + field + 1];
                string Address(int field, int scope) => ipv6
                    ? new IPAddress(bytes.AsSpan(offset + field, 16), Number(scope)).ToString()
                    : new IPAddress(bytes.AsSpan(offset + field, 4)).ToString();
                string Endpoint(string ip, int port) => ipv6 ? $"[{ip}]:{port}" : $"{ip}:{port}";
                var local = Endpoint(Address(tcp && !ipv6 ? 4 : 0, 16), Port(ipv6 ? 20 : tcp ? 8 : 4));
                var remote = tcp ? Endpoint(Address(ipv6 ? 24 : 12, 40), Port(ipv6 ? 44 : 16)) : "— (UDP sem destino na tabela)";
                int pid = checked((int)Number(tcp ? (ipv6 ? 52 : 20) : (ipv6 ? 24 : 8)));
                if (!names.TryGetValue(pid, out var name))
                {
                    name = ResolveProcessName(pid);
                    names[pid] = name;
                }
                var state = tcp ? ((TcpState)Number(ipv6 ? 48 : 0)).ToString() : "Endpoint UDP";
                rows.Add(new(DateTimeOffset.Now, DateTimeOffset.Now, (tcp ? "TCP" : "UDP") + (ipv6 ? "v6" : "v4"), pid, name, local, remote, state, true));
            }
        }
        return rows.ToArray();
    }

    private static string ResolveProcessName(int pid)
    {
        if (pid == 0) return "Sistema";
        var now = Environment.TickCount64;
        lock (ProcessCacheGate)
        {
            if (ProcessNameCache.TryGetValue(pid, out var cached) && now - cached.Tick < ProcessCacheTtlMs)
                return cached.Name;
        }
        string name;
        try
        {
            using var process = Process.GetProcessById(pid);
            name = process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException)
        {
            name = "Indisponível";
        }
        lock (ProcessCacheGate)
        {
            if (ProcessNameCache.Count > 2048) ProcessNameCache.Clear();
            ProcessNameCache[pid] = (name, now);
        }
        return name;
    }

    private static byte[] ReadTable(bool tcp, bool ipv6)
    {
        int size = 0;
        uint Read(IntPtr ptr, ref int length) => tcp
            ? GetExtendedTcpTable(ptr, ref length, false, ipv6 ? 23 : 2, 5, 0)
            : GetExtendedUdpTable(ptr, ref length, false, ipv6 ? 23 : 2, 1, 0);
        var result = Read(IntPtr.Zero, ref size);
        if (result != 0 && result != 122) throw new Win32Exception((int)result);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            var allocated = Math.Max(size, 4);
            var pointer = Marshal.AllocHGlobal(allocated);
            try
            {
                result = Read(pointer, ref size);
                if (result == 122) continue;
                if (result != 0) throw new Win32Exception((int)result);
                var bytes = new byte[allocated];
                Marshal.Copy(pointer, bytes, 0, allocated);
                return bytes;
            }
            finally { Marshal.FreeHGlobal(pointer); }
        }
        throw new IOException("A tabela de rede mudou durante a leitura. Tentando novamente na próxima amostra.");
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int family, int tableClass, uint reserved);
    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedUdpTable(IntPtr table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int family, int tableClass, uint reserved);
}
