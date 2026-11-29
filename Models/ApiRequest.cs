using System.Text.Json.Serialization;
namespace MaestriniDev.Models;
public sealed class ApiRequest
{
 public Guid Id { get; set; } = Guid.NewGuid();
 public string Name { get; set; } = "Nova chamada";
 public string Description { get; set; } = "";
 public string Method { get; set; } = "GET";
 public string Url { get; set; } = "https://jsonplaceholder.typicode.com/todos/1";
 public string Headers { get; set; } = "Accept: application/json";
 public string Auth { get; set; } = "Nenhuma";
 [JsonIgnore] public string Token { get; set; } = "";
 public string Username { get; set; } = "";
 [JsonIgnore] public string Password { get; set; } = "";
 public string ApiKeyName { get; set; } = "X-API-Key";
 [JsonIgnore] public string ApiKey { get; set; } = "";
 public string Payload { get; set; } = "Sem body";
 public string Body { get; set; } = "";
 public string FilePath { get; set; } = "";
 public string FileField { get; set; } = "file";
 public int TimeoutMs { get; set; } = 30000;
 public int LatencyMs { get; set; }
 public bool FollowRedirects { get; set; } = true;
 public override string ToString() => $"{Name} · {Method}";
}
public sealed record ApiResponse(int Status, string StatusText, string Headers, string Body, long Bytes, long DurationMs)
{
    public bool IsBinary { get; init; }
    public bool IsTruncated { get; init; }
    public long? SavedBytes { get; init; }
    public bool HasRemainingContentEncoding { get; init; }
    public bool UsedCharsetFallback { get; init; }
    public string? RedirectNotice { get; init; }
}
