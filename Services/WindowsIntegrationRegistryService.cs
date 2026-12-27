using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace MaestriniDev.Services;

public sealed record WindowsRegistrationStatus(
    bool IsRegistered,
    bool ExecutableMatches,
    bool ContextMenuRegistered,
    bool AutostartEnabled,
    string? RegisteredCommand);

[SupportedOSPlatform("windows")]
public static class WindowsIntegrationRegistryService
{
    private const uint ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0x0000;

    public static void RegisterAllInCurrentUser(
        WindowsRegistrationOptions? options = null,
        string? executablePath = null)
    {
        var exe = ResolveExecutablePath(executablePath);
        var entries = WindowsIntegrationRegistrySpec.BuildCurrentUserEntries(exe, options);

        foreach (var entry in entries)
        {
            using var key = Registry.CurrentUser.CreateSubKey(entry.SubKey, writable: true);
            key?.SetValue(entry.ValueName, entry.Value, RegistryValueKind.String);
        }

        NotifyShellAssociationsChanged();
    }

    public static void EnsureKaraokePackageRegistered(string? executablePath = null)
    {
        var entries = WindowsIntegrationRegistrySpec.BuildKaraokePackageEntries(ResolveExecutablePath(executablePath));
        var changed = false;
        foreach (var entry in entries)
        {
            using var key = Registry.CurrentUser.CreateSubKey(entry.SubKey, writable: true);
            if (key is null || string.Equals(key.GetValue(entry.ValueName) as string, entry.Value, StringComparison.Ordinal)) continue;
            key.SetValue(entry.ValueName, entry.Value, RegistryValueKind.String);
            changed = true;
        }
        if (changed) NotifyShellAssociationsChanged();
    }

    public static void UnregisterAllFromCurrentUser()
    {
        string[] keysToDelete =
        [
            $@"Software\Classes\{WindowsIntegrationRegistrySpec.TextFileProgId}",
            $@"Software\Classes\{WindowsIntegrationRegistrySpec.TaskNoteProgId}",
            $@"Software\Classes\{WindowsIntegrationRegistrySpec.ImageFileProgId}",
            $@"Software\Classes\{WindowsIntegrationRegistrySpec.ImageProjectProgId}",
            $@"Software\Classes\{WindowsIntegrationRegistrySpec.KaraokePackageProgId}",
            $@"Software\Classes\Applications\{WindowsIntegrationRegistrySpec.ExecutableName}",
            @"Software\MaestriniDev",
            @"Software\Classes\SystemFileAssociations\text\shell\MaestriniDevEdit",
            @"Software\Classes\SystemFileAssociations\image\shell\MaestriniDevEdit"
        ];

        foreach (var subKey in keysToDelete)
            Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);

        DeleteOpenWithProgidValues(WindowsIntegrationRegistrySpec.TextExtensions, WindowsIntegrationRegistrySpec.TextFileProgId);
        DeleteOpenWithProgidValues(WindowsIntegrationRegistrySpec.TaskNoteExtensions, WindowsIntegrationRegistrySpec.TaskNoteProgId);
        DeleteOpenWithProgidValues(WindowsIntegrationRegistrySpec.ImageExtensions, WindowsIntegrationRegistrySpec.ImageFileProgId);
        DeleteOpenWithProgidValues(WindowsIntegrationRegistrySpec.ImageProjectExtensions, WindowsIntegrationRegistrySpec.ImageProjectProgId);
        DeleteOpenWithProgidValues(WindowsIntegrationRegistrySpec.KaraokePackageExtensions, WindowsIntegrationRegistrySpec.KaraokePackageProgId);

        ClearOwnDefaultProgId(".manote", WindowsIntegrationRegistrySpec.TaskNoteProgId);
        ClearOwnDefaultProgId(".maimage", WindowsIntegrationRegistrySpec.ImageProjectProgId);
        ClearOwnDefaultProgId(".panda", WindowsIntegrationRegistrySpec.KaraokePackageProgId);

        DeleteValueIfPresent(WindowsIntegrationRegistrySpec.RegisteredApplicationsPath, WindowsIntegrationRegistrySpec.AppDisplayName);
        DeleteValueIfPresent(WindowsIntegrationRegistrySpec.RunKeyPath, WindowsIntegrationRegistrySpec.AppDisplayName);

        NotifyShellAssociationsChanged();
    }

    public static void SetAutostart(bool enabled, string? executablePath = null)
    {
        if (enabled)
        {
            var exe = ResolveExecutablePath(executablePath);
            using var key = Registry.CurrentUser.CreateSubKey(WindowsIntegrationRegistrySpec.RunKeyPath, writable: true);
            key?.SetValue(WindowsIntegrationRegistrySpec.AppDisplayName, $"\"{exe}\" --background", RegistryValueKind.String);
        }
        else
        {
            DeleteValueIfPresent(WindowsIntegrationRegistrySpec.RunKeyPath, WindowsIntegrationRegistrySpec.AppDisplayName);
        }
    }

    public static WindowsRegistrationStatus GetRegistrationStatus(string? executablePath = null)
    {
        var exe = ResolveExecutablePath(executablePath);

        using var commandKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{WindowsIntegrationRegistrySpec.TextFileProgId}\shell\open\command");
        var registeredCommand = commandKey?.GetValue(null) as string;

        using var regAppsKey = Registry.CurrentUser.OpenSubKey(WindowsIntegrationRegistrySpec.RegisteredApplicationsPath);
        var hasRegisteredApp = regAppsKey?.GetValue(WindowsIntegrationRegistrySpec.AppDisplayName) is string cap &&
                               !string.IsNullOrWhiteSpace(cap);

        var isRegistered = !string.IsNullOrWhiteSpace(registeredCommand) && hasRegisteredApp;
        var executableMatches = !string.IsNullOrWhiteSpace(registeredCommand) &&
                                registeredCommand.Contains(exe, StringComparison.OrdinalIgnoreCase);

        using var textCtx = Registry.CurrentUser.OpenSubKey(@"Software\Classes\SystemFileAssociations\text\shell\MaestriniDevEdit\command");
        using var imgCtx = Registry.CurrentUser.OpenSubKey(@"Software\Classes\SystemFileAssociations\image\shell\MaestriniDevEdit\command");
        var contextMenuRegistered = textCtx?.GetValue(null) is string && imgCtx?.GetValue(null) is string;

        using var runKey = Registry.CurrentUser.OpenSubKey(WindowsIntegrationRegistrySpec.RunKeyPath);
        var autostartEnabled = runKey?.GetValue(WindowsIntegrationRegistrySpec.AppDisplayName) is string runVal &&
                               !string.IsNullOrWhiteSpace(runVal);

        return new WindowsRegistrationStatus(
            IsRegistered: isRegistered,
            ExecutableMatches: executableMatches,
            ContextMenuRegistered: contextMenuRegistered,
            AutostartEnabled: autostartEnabled,
            RegisteredCommand: registeredCommand);
    }

    public static void NotifyShellAssociationsChanged()
    {
        SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero);
    }

    public static void OpenWindowsDefaultAppsSettings()
    {
        Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
    }

    public static void OpenWindowsKeyboardSettings()
    {
        Process.Start(new ProcessStartInfo("ms-settings:easeofaccess-keyboard") { UseShellExecute = true });
    }

    private static string ResolveExecutablePath(string? executablePath)
    {
        var resolved = string.IsNullOrWhiteSpace(executablePath) ? Environment.ProcessPath : executablePath;
        if (string.IsNullOrWhiteSpace(resolved))
            throw new InvalidOperationException("Não foi possível determinar o caminho do executável atual.");
        return resolved;
    }

    private static void DeleteOpenWithProgidValues(System.Collections.Generic.IEnumerable<string> extensions, string progId)
    {
        foreach (var ext in extensions)
            DeleteValueIfPresent($@"Software\Classes\{ext}\OpenWithProgids", progId);
    }

    private static void ClearOwnDefaultProgId(string extension, string expectedProgId)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{extension}", writable: true);
        if (key?.GetValue(null) is string current &&
            string.Equals(current, expectedProgId, StringComparison.OrdinalIgnoreCase))
        {
            key.DeleteValue(string.Empty, throwOnMissingValue: false);
        }
    }

    private static void DeleteValueIfPresent(string subKey, string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKey, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}

