using System.Net.Http;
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
    private static readonly List<ApiTrafficEntry> Entries = [];
    private const int Limit = 300;
    private const int TextLimit = 32_768;
    private static long _revision;
    public static (long Revision, ApiTrafficEntry[] Entries) Snapshot()
    {
        lock (Gate) return (_revision, Entries.ToArray());
    }
    public static void Clear() { lock (Gate) { Entries.Clear(); _revision++; } }
    private static string Clip(string text) => text.Length <= TextLimit ? text : text[..TextLimit] + "\n… [prévia limitada a 32 Ki caracteres]";
    private static bool Secret(string name) =>
        Regex.IsMatch(name, "authorization|cookie|token|secret|password|senha|api[-_]?key", RegexOptions.IgnoreCase);
    private static bool Sensitive(string name, string? customKey) =>
        Secret(name) || string.Equals(name, customKey, StringComparison.OrdinalIgnoreCase);

    private static string BodyNotice(bool hasBody) => hasBody ? "[corpo omitido no histórico]" : "";

    public static string Headers(string text, string? customKey = null) => Clip(string.Join("\n",
        text.Split('\n').Select(line =>
        {
            var index = line.IndexOf(':');
            if (index < 0) return line;
            var key = line[..index].Trim();
            return Sensitive(key, customKey) || key.Equals("Location", StringComparison.OrdinalIgnoreCase)
                || key.Equals("Referer", StringComparison.OrdinalIgnoreCase) ? key + ": [oculto]" : line;
        })));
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
            Entries.Insert(0, entry);
            if (Entries.Count > Limit) Entries.RemoveAt(Entries.Count - 1);
            _revision++;
        }
        return id;
    }
    private static void Update(Guid id, Func<ApiTrafficEntry, ApiTrafficEntry> update)
    {
        lock (Gate)
        {
            var index = Entries.FindIndex(item => item.Id == id);
            if (index < 0) return; // Cleared/evicted requests must not reappear on completion.
            Entries[index] = update(Entries[index]); _revision++;
        }
    }
    public static void Prepared(Guid id, HttpRequestMessage request, string key) =>
        Update(id, item => item with { RequestHeaders = Headers(request.Headers + "\n" + request.Content?.Headers, key) });
    public static void Complete(Guid id, ApiResponse response, long elapsed, string? customKey) =>
        Update(id, item => item with { State = response.Status >= 400 ? "Erro HTTP" : "Concluída",
            Status = response.Status, DurationMs = elapsed, Bytes = response.SavedBytes ?? response.Bytes,
            ResponseHeaders = Headers(response.Headers, customKey), ResponseBody = BodyNotice(!response.IsBinary && response.Bytes > 0) });
    public static void Fail(Guid id, string state, long elapsed, string error) =>
        Update(id, item => item with { State = state, DurationMs = elapsed, Error = error });

    public static Guid BeginExternal(string method, string url, string source, string headers) =>
        Begin(new ApiRequest { Method = method, Url = url, Headers = headers }, source);

    public static void ExternalDetails(Guid id, bool hasRequestBody, string responseHeaders, bool hasResponseBody,
        int? status, long bytes, long elapsed, string state, string error = "") =>
        Update(id, item => item with { RequestBody = BodyNotice(hasRequestBody), ResponseHeaders = Headers(responseHeaders),
            ResponseBody = BodyNotice(hasResponseBody), Status = status, Bytes = bytes, DurationMs = elapsed,
            State = state, Error = error });
}
