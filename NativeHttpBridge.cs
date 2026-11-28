using Maestrini_Dev.Contracts;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Maestrini_Dev;

public sealed class NativeHttpBridge : IDisposable
{
    private readonly string _windowId;
    public NativeHttpBridge(Guid windowId) => _windowId = windowId.ToString();
    private string Reply(string id, NativeResponse? result, DesktopError? error) =>
        JsonSerializer.Serialize(new DesktopReply<NativeResponse>(DesktopProtocol.Version, id, _windowId, result, error), DesktopProtocol.Json);
    private readonly Dictionary<string, CancellationTokenSource> _pending = new();
    private readonly HttpClient _follow = CreateClient(true);
    private readonly HttpClient _manual = CreateClient(false);
    private static HttpClient CreateClient(bool follow) => new(new HttpClientHandler {
        AllowAutoRedirect = follow, UseCookies = false, AutomaticDecompression = DecompressionMethods.All
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public async Task<string?> HandleAsync(string json)
    {
        string? id = null;
        CancellationTokenSource? cancellation = null;
        try
        {
            var command = JsonSerializer.Deserialize<DesktopCommand>(json, DesktopProtocol.Json)
                ?? throw new ArgumentException("Mensagem vazia.");
            id = command.Id;
            if (!Guid.TryParse(id, out _)) return null;
            if (command.Version != DesktopProtocol.Version)
                return Reply(id, null, new("unsupported_version", "Versão do contrato incompatível. Atualize o frontend e o host juntos."));
            if (command.WindowId != _windowId)
                return Reply(id, null, new("invalid_window", "A mensagem não pertence a esta janela."));
            if (command.Type == "http.cancel") { if (_pending.TryGetValue(id, out var pending)) pending.Cancel(); return null; }
            if (command.Type != "http.send") return Reply(id, null, new("unsupported_command", "Comando não implementado nesta etapa."));
            if (_pending.ContainsKey(id)) return Reply(id, null, new("duplicate_request", "Identificador de requisição duplicado."));
            var payload = command.Payload.Deserialize<HttpSendPayload>(DesktopProtocol.Json)
                ?? throw new ArgumentException("Payload HTTP ausente.");
            if (!Uri.TryCreate(payload.Url, UriKind.Absolute, out var url) || (url.Scheme != "http" && url.Scheme != "https"))
                throw new ArgumentException("Informe uma URL absoluta HTTP ou HTTPS.");
            if (string.IsNullOrWhiteSpace(payload.Method) || payload.Headers == null || payload.Redirect is not ("follow" or "manual" or "error"))
                throw new ArgumentException("Método, headers ou política de redirecionamento inválidos.");
            using var request = new HttpRequestMessage(new HttpMethod(payload.Method), url);
            if (payload.BodyBase64 != null) request.Content = new ByteArrayContent(Convert.FromBase64String(payload.BodyBase64));
            foreach (var header in payload.Headers)
            {
                if (string.IsNullOrWhiteSpace(header.Key) || header.Key.Any(c => c <= 32 || c >= 127 || "()<>@,;:\"/[]?={}\\".Contains(c)) || header.Value == null || header.Value.Contains('\r') || header.Value.Contains('\n'))
                    throw new ArgumentException("Header HTTP inválido.");
                if (header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) || header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase)) continue;
                if (!request.Headers.TryAddWithoutValidation(header.Key, header.Value))
                {
                    request.Content ??= new ByteArrayContent([]);
                    if (!request.Content.Headers.TryAddWithoutValidation(header.Key, header.Value)) throw new ArgumentException("Header HTTP não aceito.");
                }
            }
            cancellation = new CancellationTokenSource(); _pending.Add(id, cancellation);
            var redirect = payload.Redirect;
            using var result = await (redirect == "follow" ? _follow : _manual).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation.Token);
            if (redirect == "error" && (int)result.StatusCode is >= 300 and <= 399) throw new HttpRequestException("Redirecionamento bloqueado pela configuração da chamada.");
            var body = await result.Content.ReadAsStringAsync(cancellation.Token);
            var headers = result.Headers.Concat(result.Content.Headers).ToDictionary(header => header.Key, header => string.Join(", ", header.Value), StringComparer.OrdinalIgnoreCase);
            return Reply(id, new NativeResponse((int)result.StatusCode, result.ReasonPhrase ?? "", headers, body), null);
        }
        catch (Exception error)
        {
            var code = error is OperationCanceledException ? "request_cancelled"
                : error is JsonException or ArgumentException or FormatException ? "invalid_payload" : "http_error";
            var message = code == "request_cancelled" ? "Requisição cancelada ou tempo limite excedido."
                : code == "invalid_payload" ? "Dados inválidos na requisição enviada ao host." : "Não foi possível concluir a chamada HTTP.";
            return id == null ? null : Reply(id, null, new(code, message));
        }
        finally
        {
            if (cancellation != null) { if (id != null) _pending.Remove(id); cancellation.Dispose(); }
        }
    }
    public void Dispose()
    {
        foreach (var pending in _pending.Values) pending.Cancel();
        _follow.Dispose(); _manual.Dispose();
    }
}
