using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private const string PdfPreviewOrigin = "https://panda-score.invalid/";
    private DispatcherTimer? _pdfPreviewTimer;
    private WebView2? _pdfPreviewWebView;
    private string? _pdfPreviewFolder;
    private long _pdfPreviewGeneration;
    private bool _pdfPreviewBusy;
    private bool _pdfPreviewReady;
    private ulong _pdfNavigationId;

    private void PdfPreviewInputChanged(object sender, RoutedEventArgs e) => SchedulePdfPreview();
    private void PdfPreviewVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => SchedulePdfPreview();

    private void SchedulePdfPreview()
    {
        if (_isClosed || PdfPreviewCard?.IsVisible != true || PdfPreviewStatus is null) return;

        ++_pdfPreviewGeneration;
        _pdfPreviewReady = false;
        if (_pdfPreviewTimer is null)
        {
            _pdfPreviewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _pdfPreviewTimer.Tick += RefreshPdfPreview;
        }

        _pdfPreviewTimer.Stop();
        _pdfPreviewTimer.Start();
    }

    private async void RefreshPdfPreview(object? sender, EventArgs args)
    {
        _pdfPreviewTimer?.Stop();
        if (_pdfPreviewBusy || _isClosed || !PdfPreviewCard.IsVisible || !IsIdle) return;

        var generation = _pdfPreviewGeneration;
        _pdfPreviewBusy = true;
        try
        {
            var status = "Analise um áudio ou adicione uma nota para ver a partitura.";
            var render = CreatePdfRender(commit: false, error => status = error);
            if (render is null)
            {
                _pdfPreviewReady = true;
                ShowPdfPreviewStatus(status, clearPreview: true);
                return;
            }

            ShowPdfPreviewStatus("Atualizando prévia…", clearPreview: false);
            var bytes = await Task.Run(render);
            if (_isClosed || generation != _pdfPreviewGeneration) return;

            PdfPreviewHost.Visibility = Visibility.Visible;
            var view = await GetPdfPreviewWebViewAsync();
            if (_isClosed || generation != _pdfPreviewGeneration) return;
            var fileName = $"partitura-{generation}.pdf";
            await File.WriteAllBytesAsync(Path.Combine(_pdfPreviewFolder!, fileName), bytes);
            if (_isClosed || generation != _pdfPreviewGeneration) return;
            _pdfPreviewReady = true;
            view.CoreWebView2.Navigate(PdfPreviewOrigin + fileName + "#view=FitH");
        }
        catch (Exception error)
        {
            if (!_isClosed && generation == _pdfPreviewGeneration)
            {
                _pdfPreviewReady = true;
                ShowPdfPreviewStatus($"Prévia indisponível: {error.Message}", clearPreview: true);
            }
        }
        finally
        {
            _pdfPreviewBusy = false;
            if (!_isClosed && generation != _pdfPreviewGeneration && PdfPreviewCard.IsVisible)
            {
                _pdfPreviewTimer?.Stop();
                _pdfPreviewTimer?.Start();
            }
        }
    }

    private async Task<WebView2> GetPdfPreviewWebViewAsync()
    {
        if (_pdfPreviewWebView is { CoreWebView2: not null } available) return available;

        if (_pdfPreviewFolder is null)
        {
            SweepStalePdfPreviewFolders();
            _pdfPreviewFolder = Directory.CreateTempSubdirectory("panda-partitura-").FullName;
        }
        var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaestriniDev", "MusicTutor", "PdfWebView");
        var view = _pdfPreviewWebView ??= new WebView2
        {
            CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = profile }
        };
        PdfPreviewHost.Content = view;
        await view.EnsureCoreWebView2Async();
        if (_isClosed) return view;

        var browser = view.CoreWebView2;
        browser.SetVirtualHostNameToFolderMapping("panda-score.invalid", _pdfPreviewFolder,
            CoreWebView2HostResourceAccessKind.DenyCors);
        browser.NavigationStarting += (_, navigation) =>
        {
            if (!navigation.Uri.StartsWith(PdfPreviewOrigin, StringComparison.OrdinalIgnoreCase))
                navigation.Cancel = true;
            else
                _pdfNavigationId = navigation.NavigationId;
        };
        browser.NewWindowRequested += (_, window) => window.Handled = true;
        browser.NavigationCompleted += (_, navigation) =>
        {
            if (_isClosed || !_pdfPreviewReady || navigation.NavigationId != _pdfNavigationId) return;
            ShowPdfPreviewStatus(navigation.IsSuccess ? "" : "O visualizador não conseguiu abrir o PDF.",
                clearPreview: !navigation.IsSuccess);
            if (navigation.IsSuccess && view.Source is { } source)
                DeleteObsoletePdfPreviews(Path.GetFileName(source.LocalPath));
        };

        return view;
    }

    private void ShowPdfPreviewStatus(string status, bool clearPreview)
    {
        PdfPreviewStatus.Text = status;
        if (clearPreview) PdfPreviewHost.Visibility = Visibility.Collapsed;
    }

    private void DeleteObsoletePdfPreviews(string current)
    {
        if (_pdfPreviewFolder is null) return;

        foreach (var path in Directory.EnumerateFiles(_pdfPreviewFolder, "*.pdf"))
        {
            if (Path.GetFileName(path) == current) continue;
            try { File.Delete(path); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private void CleanupPdfPreviews()
    {
        if (_pdfPreviewTimer is not null)
        {
            _pdfPreviewTimer.Stop();
            _pdfPreviewTimer.Tick -= RefreshPdfPreview;
            _pdfPreviewTimer = null;
        }
        PdfPreviewHost.Content = null;
        _pdfPreviewWebView?.Dispose();
        _pdfPreviewWebView = null;
        if (_pdfPreviewFolder is null) return;
        try { Directory.Delete(_pdfPreviewFolder, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static void SweepStalePdfPreviewFolders()
    {
        var cutoffUtc = DateTime.UtcNow - TimeSpan.FromHours(1);
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(Path.GetTempPath(), "panda-partitura-*"))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(folder) < cutoffUtc)
                        Directory.Delete(folder, recursive: true);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
