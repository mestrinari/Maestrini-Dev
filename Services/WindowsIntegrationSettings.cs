using System;
using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services;

public enum ScreenshotPreviewAction
{
    ShowPreviewPopup,
    OpenDirectlyInEditor
}

public sealed class WindowsIntegrationSettings
{
    public bool EnableGlobalPrintScreenHotkey { get; set; } = true;
    public bool EnableSecondaryRegionHotkey { get; set; } = true;
    public bool CaptureMouseGestureInternally { get; set; } = true;
    public bool WatchWindowsSnippingClipboard { get; set; } = true;
    public bool WatchScreenshotsFolder { get; set; } = true;
    public ScreenshotPreviewAction OnCaptureAction { get; set; } = ScreenshotPreviewAction.ShowPreviewPopup;
    public int PreviewDurationSeconds { get; set; } = 6;
    public bool CopyInternalCaptureToClipboard { get; set; } = true;
    public bool KeepRunningInTray { get; set; } = false;
}

public static class WindowsIntegrationSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev",
        "windows-integration.json");

    public static WindowsIntegrationSettings Load(string? path = null)
    {
        var target = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        try
        {
            if (!File.Exists(target))
                return new WindowsIntegrationSettings();

            var json = File.ReadAllText(target);
            var loaded = JsonSerializer.Deserialize<WindowsIntegrationSettings>(json, JsonOptions);
            return Normalize(loaded ?? new WindowsIntegrationSettings());
        }
        catch
        {
            return new WindowsIntegrationSettings();
        }
    }

    public static void Save(WindowsIntegrationSettings settings, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var target = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        var dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var normalized = Normalize(settings);
        var json = JsonSerializer.Serialize(normalized, JsonOptions);
        File.WriteAllText(target, json);
    }

    private static WindowsIntegrationSettings Normalize(WindowsIntegrationSettings s)
    {
        if (s.PreviewDurationSeconds < 2)
            s.PreviewDurationSeconds = 2;
        else if (s.PreviewDurationSeconds > 30)
            s.PreviewDurationSeconds = 30;
        return s;
    }
}

