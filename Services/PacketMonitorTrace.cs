using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace MaestriniDev.Services;

internal static class PacketMonitorTrace
{
    // Null means no session. An empty path means the session has no identifiable log file.
    public static string? QueryLogPath()
    {
        const uint query = 0;
        const uint instanceNotFound = 4201;
        const int stringBytes = 32768 * sizeof(char);
        var propertiesSize = Marshal.SizeOf<TraceProperties>();
        var size = propertiesSize + 2 * stringBytes;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(new TraceProperties
            {
                Wnode = new TraceHeader { BufferSize = (uint)size },
                LoggerNameOffset = (uint)propertiesSize,
                LogFileNameOffset = (uint)(propertiesSize + stringBytes)
            }, buffer, false);
            Marshal.WriteInt16(buffer, propertiesSize, 0);
            Marshal.WriteInt16(buffer, propertiesSize + stringBytes, 0);

            var result = ControlTraceW(0, "PktMon", buffer, query);
            if (result == instanceNotFound) return null;
            if (result != 0) throw new Win32Exception((int)result);
            var offset = Marshal.PtrToStructure<TraceProperties>(buffer).LogFileNameOffset;
            if (offset < propertiesSize || offset > size - sizeof(char)) return string.Empty;
            var path = Marshal.PtrToStringUni(buffer + (int)offset, (size - (int)offset) / sizeof(char))!;
            path = path.Split('\0', 2)[0];
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
            if (path.StartsWith(@"\??\", StringComparison.Ordinal)) path = path[4..];
            return Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : string.Empty;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint ControlTraceW(ulong handle, string sessionName, IntPtr properties, uint controlCode);

    [StructLayout(LayoutKind.Sequential)]
    private struct TraceHeader
    {
        public uint BufferSize, ProviderId;
        public ulong HistoricalContext;
        public long Timestamp;
        public Guid Guid;
        public uint ClientContext, Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TraceProperties
    {
        public TraceHeader Wnode;
        public uint BufferSize, MinimumBuffers, MaximumBuffers, MaximumFileSize, LogFileMode, FlushTimer, EnableFlags;
        public int AgeLimit;
        public uint NumberOfBuffers, FreeBuffers, EventsLost, BuffersWritten, LogBuffersLost, RealTimeBuffersLost;
        public IntPtr LoggerThreadId;
        public uint LogFileNameOffset, LoggerNameOffset;
    }
}
