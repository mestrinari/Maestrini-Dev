using System.Text.Json;
using Maestrini_Dev.Contracts;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Maestrini_Dev;

public sealed class ReactWindow : Window
{
    private readonly WebView2 _webView = new();
    private readonly NativeHttpBridge _bridge;
    public Guid WindowId { get; } = Guid.NewGuid();
    private readonly string _route;
    private Uri? _origin;
    private bool _closed;
    public ReactWindow(string route)
    {
        _route = route;
        _bridge = new NativeHttpBridge(WindowId);
        Title = "Maestrini Devs · React + .NET"; Width = 1440; Height = 960; MinWidth = 960; MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = _webView;
        Loaded += InitializeAsync;
        Closed += (_, _) => { _closed = true; _bridge.Dispose(); _webView.Dispose(); };
    }
    private async void InitializeAsync(object sender, RoutedEventArgs e)
    {
        Loaded -= InitializeAsync;
        try
        {
            var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
            if (_closed) return;
            await _webView.EnsureCoreWebView2Async(environment);
            if (_closed) return;
            var devUrl = Environment.GetEnvironmentVariable("MAESTRINI_REACT_DEV_URL");
            if (!string.IsNullOrWhiteSpace(devUrl))
            {
                _origin = new Uri(devUrl);
                if (!_origin.IsLoopback || (_origin.Scheme != "http" && _origin.Scheme != "https")) throw new InvalidOperationException("A URL de desenvolvimento deve apontar para localhost.");
            }
            else
            {
                var folder = Path.Combine(AppContext.BaseDirectory, "wwwroot");
                if (!File.Exists(Path.Combine(folder, "index.html"))) throw new FileNotFoundException("React não encontrado. Compile o projeto para gerar wwwroot ou configure MAESTRINI_REACT_DEV_URL.");
                _webView.CoreWebView2.SetVirtualHostNameToFolderMapping("maestrini.local", folder, CoreWebView2HostResourceAccessKind.DenyCors);
                _origin = new Uri("https://maestrini.local");
            }
            _webView.CoreWebView2.NavigationStarting += (_, args) => { if (!IsTrusted(args.Uri)) args.Cancel = true; };
            _webView.CoreWebView2.NewWindowRequested += (_, args) => args.Handled = true;
            _webView.CoreWebView2.WebMessageReceived += OnMessage;
            var context = JsonSerializer.Serialize(new { version = DesktopProtocol.Version, windowId = WindowId.ToString() });
            await _webView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                "Object.defineProperty(window, 'maestriniDesktop', { value: Object.freeze(" + context + "), writable: false, configurable: false });");
            if (_closed) return;
            _webView.CoreWebView2.Navigate(new Uri(_origin, "/index.html#" + _route).AbsoluteUri);
        }
        catch (Exception error)
        {
            if (!_closed) { MessageBox.Show(this, error.Message, "Não foi possível abrir o React", MessageBoxButton.OK, MessageBoxImage.Error); Close(); }
        }
    }
    private bool IsTrusted(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && _origin != null && uri.GetLeftPart(UriPartial.Authority) == _origin.GetLeftPart(UriPartial.Authority);
    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (!IsTrusted(args.Source)) return;
        var response = await _bridge.HandleAsync(args.WebMessageAsJson);
        if (!_closed && response != null && IsTrusted(_webView.Source?.AbsoluteUri ?? "")) _webView.CoreWebView2.PostWebMessageAsJson(response);
    }
}
