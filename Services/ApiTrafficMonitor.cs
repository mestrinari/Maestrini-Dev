using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using MaestriniDev.Models;

namespace MaestriniDev.Services;

public sealed record ApiTrafficEntry(
    Guid Id, DateTimeOffset Started, string Source, string Method, string Url,
    string State, int? Status, long DurationMs, long Bytes,
    string RequestHeaders, string RequestBody, string ResponseHeaders, string ResponseBody, string Error)
{
    public string Time => Started.ToLocalTime().ToString("HH:mm:ss.fff");
    public string StatusLabel => Status?.ToString() ?? State;
}

// Session-wide bounded history. Closing Flow never stops collection or HTTP calls.
public static class ApiTrafficMonitor
{
    private static readonly object Gate = new();
    private static readonly LinkedList<ApiTrafficEntry> Entries = new();
    private static readonly Dictionary<Guid, LinkedListNode<ApiTrafficEntry>> ById = [];
    private const int Limit = 300;
    private const int TextLimit = 32_768;
    private static long _revision;
    public static (long Revision, ApiTrafficEntry[] Entries) Snapshot()
    {
        lock (Gate) return (_revision, Entries.ToArray());
    }
    public static (long Revision, ApiTrafficEntry[] Entries)? SnapshotSince(long revision)
    {
        lock (Gate) return revision == _revision ? null : (_revision, Entries.ToArray());
    }

    public static void Clear()
    {
        lock (Gate)
        {
            Entries.Clear();
            ById.Clear();
            _revision++;
        }
    }
    private const string PreviewLimitNotice = "\n… [prévia limitada a 32 Ki caracteres]";
    private static readonly Regex SecretName = new(
        "authorization|cookie|token|secret|password|passwd|senha|credential|api[-_ ]?key|session[-_ ]?id",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static string Clip(string text) => text.Length <= TextLimit ? text : text[..TextLimit] + PreviewLimitNotice;
    private static bool Sensitive(ReadOnlySpan<char> name, string? customKey) =>
        SecretName.IsMatch(name) || (!string.IsNullOrEmpty(customKey) && name.Equals(customKey, StringComparison.OrdinalIgnoreCase));

    private static string BodyNotice(bool hasBody) => hasBody ? "[corpo omitido no histórico]" : "";

    public static string Headers(string text, string? customKey = null)
    {
        var raw = text.AsSpan();
        var result = new StringBuilder(Math.Min(raw.Length, 1024));
        foreach (var range in raw.Split('\n'))
        {
            var line = raw[range];
            if (line.EndsWith("\r")) line = line[..^1];

            // Omit continuation and malformed lines before retaining any values.
            var separator = line.IndexOf(':');
            if (separator < 1 || !HttpHeaderSyntax.IsName(line[..separator])
                || HttpHeaderSyntax.HasControlCharacter(line[(separator + 1)..]))
                continue;

            var name = line[..separator];
            var masked = Sensitive(name, customKey)
                || name.Equals("Location", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Content-Location", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Referer", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Link", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Refresh", StringComparison.OrdinalIgnoreCase)
                || name.Equals("WWW-Authenticate", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Proxy-Authenticate", StringComparison.OrdinalIgnoreCase);
            ReadOnlySpan<char> value = masked ? " [oculto]" : line[(separator + 1)..];
            var separatorLength = result.Length == 0 ? 0 : 1;
            if ((long)result.Length + separatorLength + name.Length + 1 + value.Length > TextLimit)
                return result.Append(PreviewLimitNotice).ToString();

            if (separatorLength != 0) result.Append('\n');
            result.Append(name).Append(':').Append(value);
        }
        return result.ToString();
    }
    private static string SafeUrl(string value, string? customKey)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return "[URL inválida]";
        var builder = new UriBuilder(uri) { UserName = "", Password = "", Fragment = "" };
        builder.Query = string.Join("&", uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(pair =>
        {
            var key = pair.Split('=', 2)[0];
            return Sensitive(Uri.UnescapeDataString(key.Replace('+', ' ')), customKey) ? key + "=[oculto]" : pair;
        }));
        return Clip(builder.Uri.AbsoluteUri);
    }
    public static Guid Begin(ApiRequest input, string source)
    {
        var id = Guid.NewGuid();
        var hasBody = input.Method is not ("GET" or "HEAD") && input.Payload != "Sem body"
            && (!string.IsNullOrEmpty(input.Body)
                || ((input.Payload is "Binário" or "Multipart") && !string.IsNullOrWhiteSpace(input.FilePath)));
        var entry = new ApiTrafficEntry(id, DateTimeOffset.Now, source, input.Method, SafeUrl(input.Url, input.ApiKeyName),
            "Pendente", null, 0, 0, Headers(input.Headers, input.ApiKeyName), BodyNotice(hasBody), "", "", "");
        lock (Gate)
        {
            ById.Add(id, Entries.AddFirst(entry));
            if (Entries.Count > Limit)
            {
                ById.Remove(Entries.Last!.Value.Id);
                Entries.RemoveLast();
            }
            _revision++;
        }
        return id;
    }
    private static void Update(Guid id, Func<ApiTrafficEntry, ApiTrafficEntry> update)
    {
        lock (Gate)
        {
            if (!ById.TryGetValue(id, out var node)) return; // Cleared/evicted requests must not reappear.
            node.Value = update(node.Value);
            _revision++;
        }
    }
    public static void Prepared(Guid id, HttpRequestMessage request, string key)
    {
        var headers = Headers(request.Headers + "\n" + request.Content?.Headers, key);
        Update(id, item => item with { RequestHeaders = headers });
    }

    public static void Complete(Guid id, ApiResponse response, long elapsed, string? customKey)
    {
        var headers = Headers(response.Headers, customKey);
        Update(id, item => item with { State = response.Status >= 400 ? "Erro HTTP" : "Concluída",
            Status = response.Status, DurationMs = elapsed, Bytes = response.SavedBytes ?? response.Bytes,
            ResponseHeaders = headers, ResponseBody = BodyNotice(!response.IsBinary && response.Bytes > 0) });
    }

    public static void Fail(Guid id, string state, long elapsed, string error) =>
        Update(id, item => item with { State = state, DurationMs = elapsed, Error = error });

    public static Guid BeginExternal(string method, string url, string source, string headers) =>
        Begin(new ApiRequest { Method = method, Url = url, Headers = headers }, source);

    public static void ExternalDetails(Guid id, bool hasRequestBody, string responseHeaders, bool hasResponseBody,
        int? status, long bytes, long elapsed, string state, string error = "")
    {
        var headers = Headers(responseHeaders);
        Update(id, item => item with { RequestBody = BodyNotice(hasRequestBody), ResponseHeaders = headers,
            ResponseBody = BodyNotice(hasResponseBody), Status = status, Bytes = bytes, DurationMs = elapsed,
            State = state, Error = error });
    }
}
