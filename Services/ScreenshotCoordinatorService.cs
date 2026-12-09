using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MaestriniDev.Windows;

namespace MaestriniDev.Services;

public sealed class ScreenshotCoordinatorService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly ScreenshotDeduplicator _deduplicator = new();
    private WindowsIntegrationSettings _settings;
    private GlobalScreenshotHotkeyService? _hotkeys;
    private ClipboardScreenshotWatcherService? _clipboardWatcher;
    private ScreenshotsFolderWatcherService? _folderWatcher;
    private ScreenshotPreviewWindow? _activePreview;
    private bool _capturing;
    private bool _disposed;

    public bool PrintScreenHotkeyReservedBySystem => _hotkeys?.PrintScreenHotkeyReservedBySystem == true;

    public ScreenshotCoordinatorService(Dispatcher dispatcher, WindowsIntegrationSettings settings)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _settings = settings ?? new WindowsIntegrationSettings();
        ApplySettings(_settings);
    }

    public void ApplySettings(WindowsIntegrationSettings settings)
    {
        if (_disposed)
            return;

        _settings = settings ?? new WindowsIntegrationSettings();

        _hotkeys?.Dispose();
        _hotkeys = null;
        if (_settings.EnableGlobalPrintScreenHotkey || _settings.EnableSecondaryRegionHotkey)
        {
            _hotkeys = new GlobalScreenshotHotkeyService(
                _settings.EnableGlobalPrintScreenHotkey,
                _settings.EnableSecondaryRegionHotkey);
            _hotkeys.RegionCaptureRequested += () => _dispatcher.BeginInvoke(CaptureRegion);
            _hotkeys.FullscreenCaptureRequested += () => _dispatcher.BeginInvoke(CaptureFullscreen);
        }

        _clipboardWatcher?.Dispose();
        _clipboardWatcher = null;
        if (_settings.WatchWindowsSnippingClipboard)
        {
            _clipboardWatcher = new ClipboardScreenshotWatcherService();
            _clipboardWatcher.ScreenshotCaptured += (bitmap, label) =>
                _dispatcher.BeginInvoke(() => HandleCapturedBitmap(bitmap, label, fromExternalSource: true));
        }

        _folderWatcher?.Dispose();
        _folderWatcher = null;
        if (_settings.WatchScreenshotsFolder)
        {
            _folderWatcher = new ScreenshotsFolderWatcherService();
            _folderWatcher.ScreenshotFileCaptured += OnScreenshotFileCaptured;
        }
    }

    public void CaptureRegion()
    {
        if (_disposed || _capturing)
            return;

        _capturing = true;
        try
        {
            var capture = DesktopImageCapture.Take();
            var picker = new CaptureRegionWindow(capture.Image, capture.Bounds);
            if (picker.ShowDialog() != true || picker.Result == null)
                return;

            var result = picker.Result;
            if (result.CanFreeze && !result.IsFrozen)
                result.Freeze();

            HandleCapturedBitmap(result, "Captura de Região", fromExternalSource: false);
        }
        catch
        {
        }
        finally
        {
            _capturing = false;
        }
    }

    public void CaptureFullscreen()
    {
        if (_disposed || _capturing)
            return;

        _capturing = true;
        try
        {
            var capture = DesktopImageCapture.Take();
            HandleCapturedBitmap(capture.Image, "Tela Inteira", fromExternalSource: false);
        }
        catch
        {
        }
        finally
        {
            _capturing = false;
        }
    }

    private void OnScreenshotFileCaptured(string filePath, byte[] bytes)
    {
        if (_disposed)
            return;

        var hash = ScreenshotDeduplicator.ComputeHash(bytes);
        if (!_deduplicator.ShouldProcess(hash))
            return;

        _dispatcher.BeginInvoke(() =>
        {
            try
            {
                var bitmap = DecodePngBytes(bytes);
                HandleCapturedBitmapCore(bitmap, "Captura de Tela (Windows)", hash, fromExternalSource: true);
            }
            catch
            {
            }
        });
    }

    private void HandleCapturedBitmap(BitmapSource bitmap, string sourceLabel, bool fromExternalSource)
    {
        if (_disposed)
            return;

        try
        {
            var bytes = EncodePng(bitmap);
            var hash = ScreenshotDeduplicator.ComputeHash(bytes);
            if (!_deduplicator.ShouldProcess(hash))
                return;

            HandleCapturedBitmapCore(bitmap, sourceLabel, hash, fromExternalSource);
        }
        catch
        {
        }
    }

    private void HandleCapturedBitmapCore(BitmapSource bitmap, string sourceLabel, string hash, bool fromExternalSource)
    {
        if (!fromExternalSource && _settings.CopyInternalCaptureToClipboard)
        {
            _deduplicator.MarkInternalHash(hash);
            Clipboard.SetImage(bitmap);
        }

        if (_settings.OnCaptureAction == ScreenshotPreviewAction.OpenDirectlyInEditor)
        {
            OpenInImageEditor(bitmap, sourceLabel);
            return;
        }

        try
        {
            _activePreview?.Close();
        }
        catch
        {
        }

        var preview = new ScreenshotPreviewWindow(
            bitmap,
            sourceLabel,
            _settings.PreviewDurationSeconds,
            bmp => OpenInImageEditor(bmp, sourceLabel),
            bmp => CopyBitmapToClipboard(bmp, hash),
            SaveBitmapToScreenshotsFolder);

        preview.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activePreview, preview))
                _activePreview = null;
        };

        _activePreview = preview;
        preview.Show();
    }

    private void CopyBitmapToClipboard(BitmapSource bitmap, string hash)
    {
        _deduplicator.MarkInternalHash(hash);
        Clipboard.SetImage(bitmap);
    }

    private void SaveBitmapToScreenshotsFolder(BitmapSource bitmap)
    {
        try
        {
            var folder = ScreenshotsFolderWatcherService.ResolveScreenshotsFolder();
            Directory.CreateDirectory(folder);
            var fileName = $"Captura-{DateTime.Now:yyyy-MM-dd-HHmmss}.png";
            var fullPath = Path.Combine(folder, fileName);
            var bytes = EncodePng(bitmap);
            var hash = ScreenshotDeduplicator.ComputeHash(bytes);
            _deduplicator.MarkInternalHash(hash);
            File.WriteAllBytes(fullPath, bytes);
        }
        catch
        {
        }
    }

    private static void OpenInImageEditor(BitmapSource bitmap, string sourceLabel)
    {
        var window = Application.Current?.Windows.OfType<Page1Window>().FirstOrDefault(w => w.IsEmptySession)
                     ?? new Page1Window();
        if (!window.IsVisible)
            window.Show();

        window.OpenCapturedBitmap(bitmap, $"{sourceLabel} ({DateTime.Now:HH:mm:ss})");

        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
        if (!window.Topmost)
        {
            window.Topmost = true;
            window.Topmost = false;
        }
    }

    private static byte[] EncodePng(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static BitmapSource DecodePngBytes(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        var decoder = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        if (frame.CanFreeze && !frame.IsFrozen)
            frame.Freeze();
        return frame;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _hotkeys?.Dispose();
        _clipboardWatcher?.Dispose();
        _folderWatcher?.Dispose();
    }
}

