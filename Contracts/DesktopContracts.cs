using System.Text.Json;
using System.Text.Json.Serialization;

namespace Maestrini_Dev.Contracts;

public static class DesktopProtocol
{
    public const int Version = 1;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}
public sealed record DesktopCommand(int Version, string Id, string WindowId, string Type, JsonElement Payload);
public sealed record HttpSendPayload(string Url, string Method, Dictionary<string, string> Headers, string? BodyBase64, string Redirect);
public sealed record NativeResponse(int Status, string StatusText, Dictionary<string, string> Headers, string Body);
public sealed record DesktopError(string Code, string Message);
public sealed record DesktopReply<T>(int Version, string Id, string WindowId, T? Result, DesktopError? Error);
// Reserved contracts: dispatch will be implemented with the window manager.
public sealed record WindowOpenPayload(string Route);
public sealed record WindowTargetPayload(string TargetWindowId);
public sealed record WindowResult(string WindowId);
