using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace MaestriniDev.Services;

// Persist before changing Windows, so a terminated process can be recovered on next launch.
public sealed class SystemProxyLease : IDisposable
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private static readonly string BackupPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "network-proxy-backup.json");
    private static readonly string[] Names = ["ProxyEnable", "ProxyServer", "ProxyOverride", "AutoConfigURL"];
    public sealed record SavedValue(string Name, bool Exists, string? Text, int? Number);
    public sealed record Backup(int Pid, long Started, string Server, SavedValue[] Values);
    private bool _active;

    public void Enable(int port)
    {
        RecoverOrphaned();
        if (File.Exists(BackupPath)) throw new InvalidOperationException("Outro monitor está usando o proxy do Windows.");
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, true) ?? throw new IOException("Configurações de proxy indisponíveis.");
        var saved = Names.Select(name =>
        {
            var value = key.GetValue(name);
            if (value is not null and not int and not string) throw new InvalidDataException("Tipo de configuração de proxy não suportado: " + name);
            return new SavedValue(name, value != null, value as string, value is int number ? number : null);
        }).ToArray();
        using var process = Process.GetCurrentProcess();
        var server = $"http=127.0.0.1:{port};https=127.0.0.1:{port}";
        var backup = new Backup(process.Id, process.StartTime.ToUniversalTime().Ticks, server, saved);
        Directory.CreateDirectory(Path.GetDirectoryName(BackupPath)!);
        using (var file = new FileStream(BackupPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            JsonSerializer.Serialize(file, backup);
        _active = true;
        try
        {
            key.SetValue("ProxyServer", server);
            key.SetValue("ProxyEnable", 1);
            key.SetValue("ProxyOverride", "<-loopback>");
            key.DeleteValue("AutoConfigURL", false);
            Refresh();
        }
        catch { Dispose(); throw; }
    }

    public static void RecoverOrphaned()
    {
        if (!File.Exists(BackupPath)) return;
        var backup = JsonSerializer.Deserialize<Backup>(File.ReadAllText(BackupPath)) ?? throw new IOException("Backup de proxy inválido.");
        try
        {
            using var owner = Process.GetProcessById(backup.Pid);
            if (!owner.HasExited && owner.StartTime.ToUniversalTime().Ticks == backup.Started) return;
        }
        catch (ArgumentException) { }
        Restore(backup);
    }

    private static void Restore(Backup backup)
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, true) ?? throw new IOException("Não foi possível restaurar o proxy do Windows.");
        // Do not overwrite a proxy subsequently selected by the user or another application.
        if (string.Equals(key.GetValue("ProxyServer") as string, backup.Server, StringComparison.Ordinal))
        {
            foreach (var value in backup.Values)
            {
                if (!value.Exists) key.DeleteValue(value.Name, false);
                else if (value.Number is int number) key.SetValue(value.Name, number, RegistryValueKind.DWord);
                else key.SetValue(value.Name, value.Text ?? "", RegistryValueKind.String);
            }
            Refresh();
        }
        File.Delete(BackupPath);
    }

    public void Dispose()
    {
        if (!_active) return;
        Restore(JsonSerializer.Deserialize<Backup>(File.ReadAllText(BackupPath))!);
        _active = false;
    }

    private static void Refresh()
    {
        if (!InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0) || !InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
    [DllImport("wininet.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InternetSetOption(IntPtr internet, int option, IntPtr buffer, int length);
}
