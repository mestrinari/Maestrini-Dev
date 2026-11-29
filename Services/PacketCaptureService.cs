using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;

namespace MaestriniDev.Services;

public sealed class PacketCaptureService
{
    private readonly Func<string[], Task> _run;
    private readonly Func<bool> _isAdministrator;
    private readonly SemaphoreSlim _operation = new(1, 1);
    public string? FilePath { get; private set; }
    public bool Running { get; private set; }
    public bool ConversionPending => !Running && FilePath != null;

    public PacketCaptureService() : this(RunAsync, IsAdministrator) { }

    internal PacketCaptureService(Func<string[], Task> run, Func<bool> isAdministrator)
    {
        _run = run;
        _isAdministrator = isAdministrator;
    }

    private static bool IsAdministrator()
    {
        if (!OperatingSystem.IsWindows()) return false;
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public async Task StartAsync(string path)
    {
        if (!await _operation.WaitAsync(0))
            throw new InvalidOperationException("Já existe uma operação de captura de pacotes em andamento.");
        try
        {
            if (!_isAdministrator())
                throw new InvalidOperationException("Para capturar pacotes, abra o Maestrini Dev como administrador. Conexões e proxy não exigem essa etapa.");
            if (FilePath != null)
                throw new InvalidOperationException("Encerre e salve a captura anterior antes de iniciar outra.");
            path = Path.GetFullPath(path);
            await _run(["start", "--capture", "--pkt-size", "0", "--file-size", "128", "--log-mode", "circular", "--file-name", path]);
            FilePath = path;
            Running = true;
        }
        finally { _operation.Release(); }
    }

    public async Task<string> StopAsync()
    {
        if (!await _operation.WaitAsync(0))
            throw new InvalidOperationException("Já existe uma operação de captura de pacotes em andamento.");
        try
        {
            var path = FilePath ?? throw new InvalidOperationException("Não há captura de pacotes iniciada por esta janela.");
            if (Running)
            {
                await _run(["stop"]);
                Running = false;
            }

            var directory = Path.GetDirectoryName(path)!;
            var destination = Path.ChangeExtension(path, ".pcapng");
            if (File.Exists(destination))
                destination = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(path)}-{Guid.NewGuid():N}.pcapng");

            var temporary = Path.Combine(directory, $".pktmon-{Guid.NewGuid():N}.pcapng");
            try
            {
                await _run(["etl2pcap", path, "--out", temporary]);
                if (!File.Exists(temporary) || new FileInfo(temporary).Length == 0)
                    throw new IOException("O Pktmon não gerou um arquivo PCAPNG.");
                File.Move(temporary, destination, overwrite: false);
                FilePath = null;
                return destination;
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        finally { _operation.Release(); }
    }

    private static async Task RunAsync(params string[] args)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pktmon.exe"))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException("Não foi possível iniciar o Pktmon.");
        var output = ReadDiagnosticAsync(process.StandardOutput);
        var error = ReadDiagnosticAsync(process.StandardError);
        await process.WaitForExitAsync();
        var message = (await output) + (await error);
        if (process.ExitCode != 0) throw new IOException($"Pktmon ({process.ExitCode}): {message}");
    }

    internal static async Task<string> ReadDiagnosticAsync(TextReader reader)
    {
        const int limit = 4096;
        var text = new StringBuilder(limit);
        var buffer = new char[1024];
        var clipped = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory())) > 0)
        {
            var keep = Math.Min(read, limit - text.Length);
            text.Append(buffer, 0, keep);
            clipped |= keep < read;
        }
        if (clipped) text.Append("\n[… saída limitada]");
        return text.ToString();
    }
}
