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

public enum HttpCaptureState
{
    Stopped,
    Starting,
    Running,
    Stopping,
    CleanupPending
}

public sealed class HttpCaptureService : IDisposable
{
    private volatile ProxyServer? _server;
    private int _state;
    private ISystemProxyLease? _lease;
    private X509Certificate2? _root;
    private IDisposable? _trust;
    private readonly Func<X509Certificate2, IDisposable> _trustRoot;
    public HttpCaptureService() : this(certificate => new TemporaryRootTrust(certificate)) { }
    private readonly Func<ISystemProxyLease> _createLease;
    internal HttpCaptureService(Func<X509Certificate2, IDisposable> trustRoot,
        Func<ISystemProxyLease>? createLease = null)
    {
        _trustRoot = trustRoot;
        _createLease = createLease ?? (() => new SystemProxyLease());
    }
    private readonly ConcurrentDictionary<Guid, Capture> _pending = new();
    private bool _decryptHttps;
    private sealed class Capture(Guid id)
    {
        public Guid Id { get; } = id;
        public Stopwatch Clock { get; } = Stopwatch.StartNew();
        public bool HasRequestBody;
    }
    public bool Running => _server?.ProxyRunning == true;
    public HttpCaptureState State => (HttpCaptureState)Volatile.Read(ref _state);
    public bool CleanupPending => State == HttpCaptureState.CleanupPending;
    public int Port { get; private set; }

    public void Start(int port, bool decryptHttps, bool systemProxy)
    {
        if (!TryTransition(HttpCaptureState.Stopped, HttpCaptureState.Starting))
            throw new InvalidOperationException("A captura já está ativa ou tem uma operação pendente.");

        try
        {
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
                _lease = _createLease();
                _lease.Enable(port);
            }
            SetState(HttpCaptureState.Running);
        }
        catch (Exception startError)
        {
            SetState(HttpCaptureState.Stopping);
            try { CompleteStop(); }
            catch (Exception cleanupError)
            {
                throw new AggregateException("Falha ao iniciar e encerrar a captura HTTP.", startError, cleanupError);
            }
            throw;
        }
    }

    private static string HeaderText(RequestResponseBase message) =>
        string.Join("\n", message.Headers.GetAllHeaders().Select(h => $"{h.Name}: {h.Value}"));

    private Task BeforeRequest(object sender, SessionEventArgs e)
    {
        var request = e.HttpClient.Request;
        var capture = new Capture(ApiTrafficMonitor.BeginExternal(request.Method, request.Url,
            $"Proxy · {e.ClientRemoteEndPoint}", HeaderText(request)));
        e.UserData = capture;
        _pending[capture.Id] = capture;
        capture.HasRequestBody = request.HasBody;
        Publish(e, capture, "Pendente");
        return Task.CompletedTask;
    }

    private Task BeforeResponse(object sender, SessionEventArgs e)
    {
        if (e.UserData is Capture capture)
            Publish(e, capture, "Recebendo");
        return Task.CompletedTask;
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
        ApiTrafficMonitor.ExternalDetails(capture.Id, capture.HasRequestBody, HeaderText(response), response.HasBody,
            response.StatusCode > 0 ? response.StatusCode : null, Math.Max(0, response.ContentLength),
            capture.Clock.ElapsedMilliseconds, state, e.Exception is null ? "" : "Falha durante a captura HTTP.");
    }

    private Task BeforeTunnel(object sender, TunnelConnectSessionEventArgs e)
    {
        e.DecryptSsl = e.DecryptSsl && _decryptHttps;
        var target = e.HttpClient.Request.RequestUri;
        var id = ApiTrafficMonitor.BeginExternal("CONNECT", target.AbsoluteUri, $"Túnel · {e.ClientRemoteEndPoint}", HeaderText(e.HttpClient.Request));
        ApiTrafficMonitor.ExternalDetails(id, false, "", false, null, 0, 0, "Túnel solicitado",
            e.DecryptSsl ? "Inspeção HTTPS habilitada; aplicativos com pinning podem recusar ou usar passagem criptografada."
                : "HTTPS encaminhado como túnel criptografado; conteúdo não inspecionado.");
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        var state = State;
        if (state == HttpCaptureState.Stopped) return;
        if (state is not (HttpCaptureState.Running or HttpCaptureState.CleanupPending)
            || !TryTransition(state, HttpCaptureState.Stopping))
            throw new InvalidOperationException("Já existe uma operação de captura em andamento.");

        CompleteStop();
    }

    private bool TryTransition(HttpCaptureState from, HttpCaptureState to) =>
        Interlocked.CompareExchange(ref _state, (int)to, (int)from) == (int)from;

    private void SetState(HttpCaptureState state) => Volatile.Write(ref _state, (int)state);

    private void CompleteStop()
    {
        try
        {
            StopAndRelease();
            SetState(HttpCaptureState.Stopped);
        }
        catch
        {
            SetState(HttpCaptureState.CleanupPending);
            throw;
        }
    }

    private void StopAndRelease()
    {
        // Restore Windows before stopping the listener. If restoration fails, keep it available for retry.
        _lease?.Dispose();
        _lease = null;
        var server = _server;
        try { if (server?.ProxyRunning == true) server.Stop(); }
        finally
        {
            server?.Dispose();
            _server = null;
            foreach (var capture in _pending.Values)
                ApiTrafficMonitor.Fail(capture.Id, "Captura encerrada", capture.Clock.ElapsedMilliseconds, "A captura foi encerrada antes da conclusão.");
            _pending.Clear();
            try
            {
                _trust?.Dispose();
                _trust = null;
            }
            finally
            {
                // The trust lease can retry by certificate identity after the private key is released.
                _root?.Dispose();
                _root = null;
            }
        }
    }
}
