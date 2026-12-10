using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MaestriniDev.Services;

internal interface ISystemProxyLease : IDisposable
{
    void Enable(int port);
}

// Persist before changing Windows, so a terminated process can be recovered on next launch.
public sealed class SystemProxyLease : ISystemProxyLease
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private static readonly string BackupPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "network-proxy-backup.json");
    private ProxySettingsBackup? _activeBackup;

    public void Enable(int port)
    {
        using var lease = ProxySettingsBackup.AcquireLock(BackupPath);
        RecoverOrphanedLocked(BackupPath, backup => backup.IsOwnerRunning(), Restore);
        if (File.Exists(BackupPath)) throw new InvalidOperationException("Outro monitor está usando o proxy do Windows.");
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, true) ?? throw new IOException("Configurações de proxy indisponíveis.");
        var server = ProxySettingsBackup.ServerForPort(port);
        var installed = ProxySettingsRollback.InstalledValues(server);
        var saved = ReadSettings(key, installed.Keys);
        using var process = Process.GetCurrentProcess();
        var backup = new ProxySettingsBackup(process.Id, process.StartTime.ToUniversalTime().Ticks, server, saved)
        {
            SessionId = Guid.NewGuid()
        };
        backup.PublishLocked(BackupPath);
        _activeBackup = backup;
        try
        {
            WriteValue(key, "ProxyServer", server);
            foreach (var (name, value) in installed)
                if (name != "ProxyServer") WriteValue(key, name, value);
            Refresh();
        }
        catch (Exception activationError)
        {
            try { RestoreActive(backup); }
            catch (Exception restoreError)
            {
                throw new AggregateException("Falha ao ativar e restaurar o proxy do Windows.", activationError, restoreError);
            }
            throw;
        }
    }

    public static void RecoverOrphaned() => RecoverOrphaned(BackupPath, backup => backup.IsOwnerRunning(), Restore);

    internal static void RecoverOrphaned(string path, Func<ProxySettingsBackup, bool> isOwnerRunning,
        Action<ProxySettingsBackup> restore)
    {
        if (!File.Exists(path)) return;
        using var lease = ProxySettingsBackup.AcquireLock(path);
        RecoverOrphanedLocked(path, isOwnerRunning, restore);
    }

    private static void RecoverOrphanedLocked(string path, Func<ProxySettingsBackup, bool> isOwnerRunning,
        Action<ProxySettingsBackup> restore)
    {
        var backup = ProxySettingsBackup.Load(path);
        if (backup is null || isOwnerRunning(backup)) return;
        restore(backup);
        File.Delete(path);
    }

    private static void Restore(ProxySettingsBackup backup)
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, true) ?? throw new IOException("Não foi possível restaurar o proxy do Windows.");
        RestoreSettings(key, backup, Refresh);
    }

    internal static ProxySavedValue[] ReadSettings(RegistryKey key, IEnumerable<string> names) =>
        names.Select(name => ProxySavedValue.Capture(name, ReadValue(key, name))).ToArray();

    internal static void RestoreSettings(RegistryKey key, ProxySettingsBackup backup, Action refresh)
    {
        var saved = backup.Values.ToDictionary(value => value.Name,
            value => value.ToRegistryValue(), StringComparer.Ordinal);
        ProxySettingsRollback.Restore(backup.Server, saved, name => ReadValue(key, name),
            (name, value) => WriteValue(key, name, value), refresh);
    }

    private static object? ReadValue(RegistryKey key, string name)
    {
        var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return value is string text && key.GetValueKind(name) == RegistryValueKind.ExpandString
            ? new ProxyExpandableString(text)
            : value;
    }

    private static void WriteValue(RegistryKey key, string name, object? value)
    {
        if (value is null) key.DeleteValue(name, false);
        else if (value is ProxyExpandableString expandable)
            key.SetValue(name, expandable.Text, RegistryValueKind.ExpandString);
        else key.SetValue(name, value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String);
    }

    public void Dispose()
    {
        if (_activeBackup is null) return;
        using var lease = ProxySettingsBackup.AcquireLock(BackupPath);
        if (_activeBackup is { } backup) RestoreActive(backup);
    }

    private void RestoreActive(ProxySettingsBackup backup)
    {
        Restore(ProxySettingsBackup.LoadOwned(BackupPath, backup));
        File.Delete(BackupPath);
        _activeBackup = null;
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
