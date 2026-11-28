using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Titanium.Web.Proxy;
using Titanium.Web.Proxy.EventArguments;
using Titanium.Web.Proxy.Http;
using Titanium.Web.Proxy.Models;

namespace MaestriniDev.Services;

public sealed class HttpCaptureService : IDisposable
{
    private ProxyServer? _server;
    private SystemProxyLease? _lease;
    private X509Certificate2? _root;
    private IDisposable? _trust;
    private readonly Func<X509Certificate2, IDisposable> _trustRoot;
    public HttpCaptureService() : this(certificate => new TemporaryRootTrust(certificate)) { }
    internal HttpCaptureService(Func<X509Certificate2, IDisposable> trustRoot) => _trustRoot = trustRoot;
    private readonly ConcurrentDictionary<Guid, Capture> _pending = new();
    private bool _decryptHttps;
    private sealed class Capture(Guid id)
    {
        public Guid Id { get; } = id;
        public Stopwatch Clock { get; } = Stopwatch.StartNew();
        public string RequestBody = "";
        public string ResponseBody = "";
    }
    public bool Running => _server?.ProxyRunning == true;
    public int Port { get; private set; }

    public void Start(int port, bool decryptHttps, bool systemProxy)
    {
        if (_server != null) throw new InvalidOperationException("A captura já foi iniciada.");
        // The library defaults to trusting a CA: explicitly disable those defaults.
        var server = new ProxyServer(userTrustRootCertificate: false, machineTrustRootCertificate: false, trustRootCertificateAsAdmin: false)
        {
            EnableHttp2 = true,
            ReuseSocket = false,
            MaxConcurrentClientConnections = 256,
            EnableDecryptFailureBypass = true,
            IgnoreServerCertificateErrors = false
        };
        _server = server;
        Port = port;
        _decryptHttps = decryptHttps;
        try
        {
            if (decryptHttps)
            {
                using var key = RSA.Create(2048);
                var request = new CertificateRequest("CN=Maestrini Dev - Captura local", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
                using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(7));
                _root = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
                server.CertificateManager.RootCertificate = _root;
                _trust = _trustRoot(_root);
            }
            server.BeforeRequest += BeforeRequest;
            server.BeforeResponse += BeforeResponse;
            server.AfterResponse += AfterResponse;
            var endpoint = new ExplicitProxyEndPoint(IPAddress.Loopback, port, decryptHttps);
            endpoint.BeforeTunnelConnectRequest += BeforeTunnel;
            server.AddEndPoint(endpoint);
            server.Start(changeSystemProxySettings: false);
            if (systemProxy)
            {
                _lease = new SystemProxyLease();
                _lease.Enable(port);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static string HeaderText(RequestResponseBase message) =>
        string.Join("\n", message.Headers.GetAllHeaders().Select(h => $"{h.Name}: {h.Value}"));

    private async Task BeforeRequest(object sender, SessionEventArgs e)
    {
        var request = e.HttpClient.Request;
        var capture = new Capture(ApiTrafficMonitor.BeginExternal(request.Method, request.Url,
            $"Proxy · {e.ClientRemoteEndPoint}", HeaderText(request)));
        e.UserData = capture;
        _pending[capture.Id] = capture;
        capture.RequestBody = await Preview(e, request, true);
        Publish(e, capture, "Pendente");
    }

    private async Task BeforeResponse(object sender, SessionEventArgs e)
    {
        if (e.UserData is not Capture capture) return;
        capture.ResponseBody = await Preview(e, e.HttpClient.Response, false);
        Publish(e, capture, "Recebendo");
    }

    private Task AfterResponse(object sender, SessionEventArgs e)
    {
        if (e.UserData is Capture capture)
        {
            _pending.TryRemove(capture.Id, out _);
            Publish(e, capture, e.Exception != null ? "Falha" : e.HttpClient.Response.StatusCode >= 400 ? "Erro HTTP" : "Concluída");
        }
        return Task.CompletedTask;
    }

    private static void Publish(SessionEventArgs e, Capture capture, string state)
    {
        var response = e.HttpClient.Response;
        ApiTrafficMonitor.ExternalDetails(capture.Id, capture.RequestBody, HeaderText(response), capture.ResponseBody,
            response.StatusCode > 0 ? response.StatusCode : null, Math.Max(0, response.ContentLength),
            capture.Clock.ElapsedMilliseconds, state, e.Exception?.Message ?? "");
    }

    private static async Task<string> Preview(SessionEventArgs e, RequestResponseBase message, bool request)
    {
        if (!message.HasBody) return "";
        var type = message.ContentType ?? "";
        if (!(type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || type.Contains("json", StringComparison.OrdinalIgnoreCase)
            || type.Contains("xml", StringComparison.OrdinalIgnoreCase) || type.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase)))
            return "[Conteúdo binário ou tipo desconhecido; corpo não armazenado.]";
        // Never buffer unbounded streams/SSE, large downloads, or compressed expansion.
        if (message.IsChunked || message.ContentLength < 0 || message.ContentLength > 32768 || !string.IsNullOrEmpty(message.ContentEncoding))
            return "[Corpo não armazenado: streaming, compactado, tamanho desconhecido ou superior a 32 KiB. Tráfego encaminhado normalmente.]";
        try { return request ? await e.GetRequestBodyAsString() : await e.GetResponseBodyAsString(); }
        catch (Exception ex) { return "[Prévia indisponível: " + ex.Message + "]"; }
    }

    private Task BeforeTunnel(object sender, TunnelConnectSessionEventArgs e)
    {
        e.DecryptSsl = e.DecryptSsl && _decryptHttps;
        var target = e.HttpClient.Request.RequestUri;
        var id = ApiTrafficMonitor.BeginExternal("CONNECT", target.AbsoluteUri, $"Túnel · {e.ClientRemoteEndPoint}", HeaderText(e.HttpClient.Request));
        ApiTrafficMonitor.ExternalDetails(id, "", "", "", null, 0, 0, "Túnel solicitado",
            e.DecryptSsl ? "Inspeção HTTPS habilitada; aplicativos com pinning podem recusar ou usar passagem criptografada."
                : "HTTPS encaminhado como túnel criptografado; conteúdo não inspecionado.");
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        // Restore Windows before stopping the listener. If restoration fails, keep it available for retry.
        _lease?.Dispose();
        _lease = null;
        try { if (_server?.ProxyRunning == true) _server.Stop(); }
        finally
        {
            _server?.Dispose();
            _server = null;
            foreach (var capture in _pending.Values)
                ApiTrafficMonitor.Fail(capture.Id, "Captura encerrada", capture.Clock.ElapsedMilliseconds, "A captura foi encerrada antes da conclusão.");
            _pending.Clear();
            if (_trust != null)
            {
                _trust.Dispose();
                _trust = null;
            }
            _root?.Dispose();
            _root = null;
        }
    }
}
