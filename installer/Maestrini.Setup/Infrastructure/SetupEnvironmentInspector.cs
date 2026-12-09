using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Maestrini.Setup.Infrastructure;

public sealed record SetupPreflightReport(
    bool Is64BitOs,
    bool HasEmbeddedPackage,
    bool IsAppRunning,
    string? ExistingVersion,
    string? ExistingLocation,
    long FreeSpaceMb,
    bool OllamaDetected,
    bool WslDetected)
{
    public bool HasBlockingCondition => !Is64BitOs || !HasEmbeddedPackage || IsAppRunning || FreeSpaceMb < 250;
}

public static class SetupEnvironmentInspector
{
    private const string UninstallSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{7D3E6B4F-9C8A-4E21-B5F0-1A4D8E2C6B91}_is1";

    public static async Task<SetupPreflightReport> InspectAsync(string destinationPath)
    {
        var is64Bit = Environment.Is64BitOperatingSystem;
        var hasEmbedded = EnginePackageExtractor.HasEmbeddedEngine();
        var isAppRunning = Process.GetProcessesByName("Maestrini Dev").Length > 0;
        var (existingVersion, existingLocation) = ReadExistingInstall();
        var freeMb = GetFreeSpaceMb(destinationPath);
        var ollamaOk = await CheckOllamaAsync().ConfigureAwait(false);
        var wslOk = CheckWslAvailable();

        return new SetupPreflightReport(
            is64Bit,
            hasEmbedded,
            isAppRunning,
            existingVersion,
            existingLocation,
            freeMb,
            ollamaOk,
            wslOk);
    }

    public static (string? Version, string? Location) ReadExistingInstall()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(UninstallSubKey);
            if (key == null)
                return (null, null);

            var version = key.GetValue("DisplayVersion") as string;
            var location = key.GetValue("InstallLocation") as string;
            return (version, location);
        }
        catch
        {
            return (null, null);
        }
    }

    public static long GetFreeSpaceMb(string destinationPath)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(destinationPath));
            if (string.IsNullOrWhiteSpace(root))
                return 0;
            var drive = new DriveInfo(root);
            return drive.AvailableFreeSpace / (1024 * 1024);
        }
        catch
        {
            return 0;
        }
    }

    public static bool CloseRunningApp()
    {
        var processes = Process.GetProcessesByName("Maestrini Dev");
        if (processes.Length == 0)
            return true;

        foreach (var proc in processes)
        {
            try
            {
                if (!proc.CloseMainWindow())
                    proc.Kill(entireProcessTree: true);
                proc.WaitForExit(3000);
            }
            catch
            {
            }
            finally
            {
                proc.Dispose();
            }
        }

        return Process.GetProcessesByName("Maestrini Dev").Length == 0;
    }

    private static async Task<bool> CheckOllamaAsync()
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(900) };
            using var resp = await client.GetAsync("http://127.0.0.1:11434/api/tags").ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private static bool CheckWslAvailable()
    {
        try
        {
            var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return File.Exists(Path.Combine(winDir, "System32", "wsl.exe"));
        }
        catch
        {
            return false;
        }
    }
}

