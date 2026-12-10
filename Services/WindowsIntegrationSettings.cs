using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services;

public enum ScreenshotPreviewAction
{
    ShowPreviewPopup,
    OpenDirectlyInEditor
}

public sealed class WindowsIntegrationSettings
{
    [JsonRequired]
    public bool EnableGlobalPrintScreenHotkey { get; set; } = true;
    [JsonRequired]
    public bool EnableSecondaryRegionHotkey { get; set; } = true;
    [JsonRequired]
    public bool CaptureMouseGestureInternally { get; set; } = true;
    [JsonRequired]
    public bool WatchWindowsSnippingClipboard { get; set; } = true;
    [JsonRequired]
    public bool WatchScreenshotsFolder { get; set; } = true;
    public ScreenshotPreviewAction OnCaptureAction { get; set; } = ScreenshotPreviewAction.ShowPreviewPopup;
    public int PreviewDurationSeconds { get; set; } = 6;
    [JsonRequired]
    public bool CopyInternalCaptureToClipboard { get; set; } = true;
    public bool KeepRunningInTray { get; set; } = false;

    internal string? CapturePreferenceWarning { get; set; }
    internal bool ShouldWatchClipboardImages(bool clipboardPaused) => WatchWindowsSnippingClipboard && !clipboardPaused;
}

public static class WindowsIntegrationSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        AllowDuplicateProperties = false
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev",
        "windows-integration.json");

    public static WindowsIntegrationSettings Load(string? path = null)
    {
        var target = ResolvePath(path);
        var pause = new CapturePauseMarker(target);
        WindowsIntegrationSettings settings;
        try
        {
            var json = File.ReadAllText(target);
            settings = JsonSerializer.Deserialize<WindowsIntegrationSettings>(json, JsonOptions)
                ?? throw new InvalidDataException("Preferência de captura ausente no arquivo.");
            if (!Enum.IsDefined(settings.OnCaptureAction))
                throw new InvalidDataException("Ação de captura inválida.");
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            settings = new WindowsIntegrationSettings();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            pause.Record();
            return PauseCapture(new WindowsIntegrationSettings());
        }

        return Normalize(pause.Exists() ? PauseCapture(settings) : settings);
    }

    public static void Save(WindowsIntegrationSettings settings, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var target = ResolvePath(path);
        var dir = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(dir);
        var expectedVersion = NoteFileStore.GetVersion(target);
        var store = new NoteFileStore(dir, "windows-integration-write");
        store.Save(target, expectedVersion, stream => JsonSerializer.Serialize(stream, Normalize(settings), JsonOptions));
        new CapturePauseMarker(target).Clear();
        settings.CapturePreferenceWarning = null;
    }

    private static string ResolvePath(string? path) => Path.GetFullPath(string.IsNullOrWhiteSpace(path) ? DefaultPath : path);

    private static WindowsIntegrationSettings PauseCapture(WindowsIntegrationSettings settings)
    {
        settings.EnableGlobalPrintScreenHotkey = false;
        settings.EnableSecondaryRegionHotkey = false;
        settings.CaptureMouseGestureInternally = false;
        settings.WatchWindowsSnippingClipboard = false;
        settings.WatchScreenshotsFolder = false;
        settings.CopyInternalCaptureToClipboard = false;
        settings.CapturePreferenceWarning = "A observação de imagens está pausada porque a preferência não pôde ser lida. " +
            "Marque as opções desejadas e salve para reativá-las.";
        return settings;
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

