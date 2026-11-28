using System.Diagnostics;
using System.IO;
using System.Security.Principal;

namespace MaestriniDev.Services;

public sealed class PacketCaptureService
{
    public string? FilePath { get; private set; }
    public bool Running { get; private set; }

    public async Task StartAsync(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new InvalidOperationException("Para capturar pacotes, abra o Maestrini Dev como administrador. Conexões e proxy não exigem essa etapa.");
        if (Running) throw new InvalidOperationException("A captura de pacotes já está ativa.");
        await RunAsync("start", "--capture", "--pkt-size", "0", "--file-size", "128", "--log-mode", "circular", "--file-name", path);
        FilePath = path;
        Running = true;
    }

    public async Task<string> StopAsync()
    {
        if (!Running || FilePath == null) throw new InvalidOperationException("Não há captura de pacotes iniciada por esta janela.");
        await RunAsync("stop");
        Running = false;
        var destination = Path.ChangeExtension(FilePath, ".pcapng");
        if (File.Exists(destination)) destination = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetFileNameWithoutExtension(destination) + "-" + Guid.NewGuid().ToString("N")[..8] + ".pcapng");
        await RunAsync("etl2pcap", FilePath, "--out", destination);
        return destination;
    }

    private static async Task RunAsync(params string[] args)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pktmon.exe"))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException("Não foi possível iniciar o Pktmon.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var message = (await output) + (await error);
        if (process.ExitCode != 0) throw new IOException($"Pktmon ({process.ExitCode}): {message}");
    }
}
