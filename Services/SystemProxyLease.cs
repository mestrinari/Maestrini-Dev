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
    public sealed record SavedValue(string Name, bool Exists, string? Text, int? Number);
    public sealed record Backup(int Pid, long Started, string Server, SavedValue[] Values);
    private bool _active;

    public void Enable(int port)
    {
        RecoverOrphaned();
        if (File.Exists(BackupPath)) throw new InvalidOperationException("Outro monitor está usando o proxy do Windows.");
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, true) ?? throw new IOException("Configurações de proxy indisponíveis.");
        var server = $"http=127.0.0.1:{port};https=127.0.0.1:{port}";
        var installed = ProxySettingsRollback.InstalledValues(server);
        var saved = installed.Keys.Select(name =>
        {
            var value = key.GetValue(name);
            if (value is not null and not int and not string) throw new InvalidDataException("Tipo de configuração de proxy não suportado: " + name);
            return new SavedValue(name, value != null, value as string, value is int number ? number : null);
        }).ToArray();
        using var process = Process.GetCurrentProcess();
        var backup = new Backup(process.Id, process.StartTime.ToUniversalTime().Ticks, server, saved);
        Directory.CreateDirectory(Path.GetDirectoryName(BackupPath)!);
        using (var file = new FileStream(BackupPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            JsonSerializer.Serialize(file, backup);
        _active = true;
        try
        {
            WriteValue(key, "ProxyServer", server);
            foreach (var (name, value) in installed)
                if (name != "ProxyServer") WriteValue(key, name, value);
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
        var saved = backup.Values.ToDictionary(value => value.Name,
            value => value.Exists ? (object?)value.Number ?? value.Text ?? "" : null, StringComparer.Ordinal);
        ProxySettingsRollback.Restore(backup.Server, saved, name => key.GetValue(name),
            (name, value) => WriteValue(key, name, value), Refresh);
        File.Delete(BackupPath);
    }

    private static void WriteValue(RegistryKey key, string name, object? value)
    {
        if (value is null) key.DeleteValue(name, false);
        else key.SetValue(name, value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String);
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
