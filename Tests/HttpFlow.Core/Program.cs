using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using MaestriniDev.Models;
using MaestriniDev.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

if (args is ["--benchmark-origin"])
{
    await HttpPreviewBenchmark.ServeAsync();
    return;
}

if (args is ["--benchmark-preview"])
{
    await HttpPreviewBenchmark.RunAsync();
    return;
}

if (args is ["--proxy-lock-probe", var probePath])
{
    try { using var lease = ProxySettingsBackup.AcquireLock(probePath); }
    catch (IOException error) when (error.InnerException is IOException)
    {
        Environment.ExitCode = 17;
    }
    return;
}

const int previewLimit = 1024 * 1024;
var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(options =>
{
    options.Listen(IPAddress.Loopback, 0);
    options.Listen(IPAddress.Loopback, 0);
});
await using var server = builder.Build();

server.MapGet("/preview/{size:int}", async (HttpContext context, int size) =>
{
    if (context.Request.Query.ContainsKey("binary"))
        context.Response.ContentType = "application/octet-stream";
    var buffer = Enumerable.Repeat((byte)'a', 8192).ToArray();
    for (var remaining = size; remaining > 0; remaining -= buffer.Length)
        await context.Response.Body.WriteAsync(buffer.AsMemory(0, Math.Min(remaining, buffer.Length)));
});
server.MapGet("/gzip/{size:int}", async (HttpContext context, int size) =>
{
    context.Response.ContentType = "text/plain; charset=utf-8";
    context.Response.Headers.ContentEncoding = context.Request.Query.ContainsKey("opaque") ? "x-opaque, gzip" : "gzip";
    await using var gzip = new GZipStream(context.Response.Body, CompressionLevel.Fastest, leaveOpen: true);
    var buffer = Enumerable.Repeat((byte)'g', 8192).ToArray();
    for (var remaining = size; remaining > 0; remaining -= buffer.Length)
        await gzip.WriteAsync(buffer.AsMemory(0, Math.Min(remaining, buffer.Length)));
});
server.MapGet("/typed/{kind}", (string kind) => kind switch
{
    "binary" => Results.Bytes([0, 255, 128, 9], "application/octet-stream"),
    "json" => Results.Text("{\"ok\":true}", "application/json"),
    "latin1" => Results.Bytes([0xE9], "text/plain; charset=iso-8859-1"),
    "unknown-charset" => Results.Bytes([0xC3, 0xA9], "text/plain; charset=x-panda-unknown"),
    "svg" => Results.Text("<svg/>", "image/svg+xml"),
    _ => Results.NotFound()
});
server.MapPost("/upload/{kind}", async (HttpContext context, string kind) =>
{
    if (kind == "binary")
    {
        Check(context.Request.ContentType == "application/octet-stream", "binary upload content type");
        return Results.Text(Convert.ToHexString(await SHA256.HashDataAsync(context.Request.Body)));
    }

    var form = await context.Request.ReadFormAsync();
    var file = form.Files.GetFile("attachment");
    Check(form["mode"] == "test" && file?.FileName == "fixture.bin"
        && file.ContentType == "application/octet-stream", "multipart upload metadata");
    await using var body = file!.OpenReadStream();
    return Results.Text(Convert.ToHexString(await SHA256.HashDataAsync(body)));
});

var uploadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var releaseUpload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
server.MapPost("/cancel-upload", async (HttpContext context) =>
{
    context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = null;
    await context.Request.Body.ReadExactlyAsync(new byte[1]);
    uploadStarted.TrySetResult();
    await releaseUpload.Task;
    context.Abort();
});

var slowResponses = new Dictionary<string, TaskCompletionSource>
{
    ["timeout"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
    ["cancel"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
    ["save"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
    ["preview"] = new(TaskCreationOptions.RunContinuationsAsynchronously)
};
server.MapGet("/slow/{kind}", async (HttpContext context, string kind) =>
{
    var size = kind is "save" or "preview" ? previewLimit + 1 : 1;
    var buffer = new byte[8192];
    for (var remaining = size; remaining > 0; remaining -= buffer.Length)
        await context.Response.Body.WriteAsync(buffer.AsMemory(0, Math.Min(remaining, buffer.Length)), context.RequestAborted);
    await context.Response.Body.FlushAsync(context.RequestAborted);
    slowResponses[kind].TrySetResult();
    await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted);
});

server.MapPost("/redirect/upload/{kind}", (HttpContext context, string kind) =>
{
    context.Response.Headers.Location = $"/upload/{kind}";
    return Results.StatusCode(307);
});

var redirectHits = 0;
var loopHits = 0;
server.MapMethods("/redirect/start/{status:int}", ["GET", "POST"], (HttpContext context, int status) =>
{
    context.Response.Headers.Location = "../finish";
    return Results.StatusCode(status);
});
server.MapMethods("/redirect/finish", ["GET", "POST"], async (HttpContext context) =>
{
    Interlocked.Increment(ref redirectHits);
    using var reader = new StreamReader(context.Request.Body);
    var body = await reader.ReadToEndAsync();
    return Results.Text($"{context.Request.Method}|{body}|{context.Request.Headers.Authorization}|{context.Request.Headers.Cookie}|{context.Request.Headers["X-Local-Key"]}");
});
server.MapGet("/redirect/external/{kind}", (HttpContext context, string kind) =>
{
    var current = new Uri($"http://{context.Request.Host}");
    var other = server.Urls.Select(address => new Uri(address)).Single(uri => uri.Port != current.Port);
    context.Response.Headers.Location = kind == "scheme"
        ? $"https://{context.Request.Host}/redirect/finish"
        : new Uri(other, "/redirect/finish").AbsoluteUri;
    return Results.StatusCode(302);
});
server.MapGet("/redirect/loop", (HttpContext context) =>
{
    Interlocked.Increment(ref loopHits);
    context.Response.Headers.Location = "/redirect/loop";
    return Results.StatusCode(302);
});

server.MapPost("/privacy", async (HttpContext context) =>
{
    using var body = new StreamReader(context.Request.Body);
    var payload = await body.ReadToEndAsync();
    Check(context.Request.Query["token"] == "query-secret"
        && context.Request.Query["x-local-proof"] == "custom-query-secret"
        && context.Request.Headers["X-Local-Proof"] == "request-header-secret"
        && payload == "{\"password\":\"body-secret\"}", "Flow privacy preserves the transmitted request");
    context.Response.Headers["X-Local-Proof"] = "response-header-secret";
    context.Response.Headers.Location = "/resource?token=location-secret";
    return Results.Text(payload, "application/json");
});

var headerRequests = 0;
server.MapPost("/headers", (HttpContext context) =>
{
    Interlocked.Increment(ref headerRequests);
    var values = context.Request.Headers["X-Custom"].ToString().Split(',', StringSplitOptions.TrimEntries);
    return Results.Text($"{string.Join(',', values)}|{context.Request.ContentType}");
});

var sizeLimitRequests = 0;
server.MapMethods("/size-limit", ["GET", "POST"], async (HttpContext context) =>
{
    Interlocked.Increment(ref sizeLimitRequests);
    await context.Request.Body.CopyToAsync(Stream.Null);
    return Results.Text($"{context.Request.ContentLength ?? 0}");
});

server.MapPost("/curl-import", async (HttpContext context) =>
{
    using var reader = new StreamReader(context.Request.Body);
    return Results.Text($"{context.Request.ContentType}|{await reader.ReadToEndAsync()}");
});

server.MapGet("/query-editor", (HttpContext context) =>
    Results.Text(context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()!.RawTarget));

var formRequests = 0;
server.MapPost("/form-fields", async (HttpContext context) =>
{
    Interlocked.Increment(ref formRequests);
    var form = await context.Request.ReadFormAsync();
    return Results.Text(JsonSerializer.Serialize(new
    {
        Tag = form["tag"].ToArray(), Memo = form["memo"].ToString(),
        Empty = form.ContainsKey("empty") && form["empty"].ToString().Length == 0,
        Flag = form.ContainsKey("flag") && form["flag"].ToString().Length == 0
    }));
});

await server.StartAsync();
var origin = server.Urls.First();
using var client = new NativeApiService();
var smallRequest = new ApiRequest { Url = $"{origin}/preview/3" };
await client.SendAsync(smallRequest, CancellationToken.None);
var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
for (var i = 0; i < 16; i++)
    await client.SendAsync(smallRequest, CancellationToken.None);
var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
Check(allocated < 12 * 1024 * 1024, $"small responses avoid full-size preview allocations ({allocated:N0} bytes for 16 requests)");

foreach (var size in new[] { 0, 3, 8191, 8192, 8193, 8194, previewLimit, previewLimit + 1 })
{
    var response = await client.SendAsync(new ApiRequest { Url = $"{origin}/preview/{size}" }, CancellationToken.None);
    Check(response.Status == 200 && response.Bytes == Math.Min(size, previewLimit)
        && response.Body.Length == response.Bytes && response.IsTruncated == (size > previewLimit)
        && !response.IsBinary, $"preview of {size} bytes");
}

using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
{
    var response = await client.SendAsync(new ApiRequest { Url = $"{origin}/slow/preview", TimeoutMs = 0 }, deadline.Token);
    Check(response.Status == 200 && response.IsTruncated && response.Bytes == previewLimit,
        "preview returns after its limit even when the server never completes the body");
}

foreach (var size in new[] { 128, previewLimit, previewLimit + 1 })
{
    var response = await client.SendAsync(new ApiRequest { Url = $"{origin}/gzip/{size}" }, CancellationToken.None);
    var expectedLength = Math.Min(size, previewLimit);
    Check(response.Status == 200 && response.Bytes == expectedLength
        && response.Body == new string('g', expectedLength)
        && !response.HasRemainingContentEncoding && response.IsTruncated == (size > previewLimit),
        $"gzip preview counts {size} decoded bytes against the limit");
}
var opaque = await client.SendAsync(new ApiRequest { Url = $"{origin}/gzip/128?opaque" }, CancellationToken.None);
Check(opaque.Status == 200 && opaque.Bytes == 128 && opaque.HasRemainingContentEncoding
    && opaque.Body.Length == 0 && !opaque.IsTruncated
    && opaque.Headers.Contains("x-opaque", StringComparison.Ordinal),
    "remaining Content-Encoding suppresses text preview after outer gzip decoding");

var binary = await client.SendAsync(new ApiRequest { Url = $"{origin}/typed/binary" }, CancellationToken.None);
Check(binary.Status == 200 && binary.IsBinary && !binary.IsTruncated && binary.Bytes == 4 && binary.Body.Length == 0,
    "binary response keeps byte count without decoding content");
Check(ApiTrafficMonitor.Snapshot().Entries.First().ResponseBody.Length == 0, "binary response body is absent from Flow");
var largeBinary = await client.SendAsync(
    new ApiRequest { Url = $"{origin}/preview/{previewLimit + 1}?binary" }, CancellationToken.None);
Check(largeBinary.IsBinary && largeBinary.IsTruncated && largeBinary.Bytes == previewLimit && largeBinary.Body.Length == 0,
    "oversized binary response respects the preview limit");
foreach (var (kind, expected) in new[] { ("json", "{\"ok\":true}"), ("svg", "<svg/>") })
{
    var response = await client.SendAsync(new ApiRequest { Url = $"{origin}/typed/{kind}" }, CancellationToken.None);
    Check(response.Status == 200 && !response.IsBinary && !response.UsedCharsetFallback && response.Body == expected, $"{kind} remains textual");
}

foreach (var (kind, fallback) in new[] { ("latin1", false), ("unknown-charset", true) })
{
    var response = await client.SendAsync(new ApiRequest { Url = $"{origin}/typed/{kind}" }, CancellationToken.None);
    Check(response.Status == 200 && response.Body == "é" && response.UsedCharsetFallback == fallback,
        $"decoding {kind} reports the expected charset fallback");
}

foreach (var (kind, state) in new[] { ("timeout", "Timeout"), ("cancel", "Cancelada") })
{
    using var cancellation = new CancellationTokenSource();
    var request = new ApiRequest { Url = $"{origin}/slow/{kind}", TimeoutMs = kind == "timeout" ? 2000 : 0 };
    var pending = client.SendAsync(request, cancellation.Token);
    try
    {
        await slowResponses[kind].Task.WaitAsync(TimeSpan.FromSeconds(10));
        Check(!pending.IsCompleted, $"response headers and partial body sent before {kind}");
        if (kind == "cancel")
            cancellation.Cancel();
        try
        {
            await pending.WaitAsync(TimeSpan.FromSeconds(10));
            throw new InvalidOperationException($"FAIL: expected {kind} during response body read");
        }
        catch (OperationCanceledException)
        {
            Check(ApiTrafficMonitor.Snapshot().Entries.First().State == state, $"Flow records {kind} during response body read");
        }
    }
    finally
    {
        cancellation.Cancel();
    }
}

const string redirectHeaders = "Cookie: example=local\nX-Local-Key: test-key";
foreach (var (status, expected) in new[] { (302, "GET||Bearer example|example=local|test-key"),
                                         (307, "POST|hello|Bearer example|example=local|test-key") })
{
    var response = await client.SendAsync(new ApiRequest
    {
        Url = $"{origin}/redirect/start/{status}", Method = "POST", Payload = "Texto", Body = "hello",
        Auth = "Bearer", Token = "example", Headers = redirectHeaders
    }, CancellationToken.None);
    Check(response.Status == 200 && response.RedirectNotice is null && response.Body == expected,
        $"same-origin {status} has the expected method, body and headers");
}
var hitsBeforeBlocked = Volatile.Read(ref redirectHits);
foreach (var kind in new[] { "port", "scheme", "disabled" })
{
    var response = await client.SendAsync(new ApiRequest
    {
        Url = kind == "disabled" ? $"{origin}/redirect/start/302" : $"{origin}/redirect/external/{kind}",
        FollowRedirects = kind != "disabled", Auth = "Bearer", Token = "example", Headers = redirectHeaders
    }, CancellationToken.None);
    Check(response.Status == 302 && (response.RedirectNotice is null) == (kind == "disabled")
        && Volatile.Read(ref redirectHits) == hitsBeforeBlocked, $"redirect {kind} returns the original response");
}
var loop = await client.SendAsync(new ApiRequest { Url = $"{origin}/redirect/loop" }, CancellationToken.None);
Check(loop.Status == 302 && loop.RedirectNotice is not null && Volatile.Read(ref loopHits) == 11,
    "redirect loop stops after ten hops");

var privateResponse = await client.SendAsync(new ApiRequest
{
    Url = $"{origin}/privacy?%74oken=query-secret&x-local-proof=custom-query-secret&page=2#fragment-secret",
    Method = "POST", Payload = "JSON", Body = "{\"password\":\"body-secret\"}",
    Auth = "API Key", ApiKeyName = "X-Local-Proof", ApiKey = "request-header-secret"
}, CancellationToken.None);
Check(privateResponse.Status == 200 && privateResponse.Body.Contains("body-secret")
    && privateResponse.Headers.Contains("response-header-secret"), "HTTP response remains available to the caller");
var privateEntry = ApiTrafficMonitor.Snapshot().Entries.First();
Check(privateEntry.Url.Contains("page=2") && privateEntry.RequestBody == "[corpo omitido no histórico]"
    && privateEntry.ResponseBody == privateEntry.RequestBody, "Flow keeps safe metadata and marks omitted bodies");
var exportedEntry = System.Text.Json.JsonSerializer.Serialize(privateEntry);
Check(!exportedEntry.Contains("-secret", StringComparison.Ordinal), "serialized Flow entry excludes the fixture secrets");

var external = ApiTrafficMonitor.BeginExternal("POST", "http://user-secret:pass-secret@localhost/path?token=query-secret",
    "Teste", "Cookie: session-secret");
ApiTrafficMonitor.ExternalDetails(external, true, "Set-Cookie: response-secret", true, 200, 9, 1, "Concluída");
var externalEntry = ApiTrafficMonitor.Snapshot().Entries.First();
Check(externalEntry.Id == external && externalEntry.RequestBody == "[corpo omitido no histórico]"
    && externalEntry.ResponseBody == externalEntry.RequestBody
    && !System.Text.Json.JsonSerializer.Serialize(externalEntry).Contains("-secret", StringComparison.Ordinal),
    "external Flow records omit bodies and mask URL credentials and cookies");

var validHeaders = await client.SendAsync(new ApiRequest
{
    Url = $"{origin}/headers", Method = "POST", Payload = "Texto", Body = "hello",
    Headers = "X-Custom: first\r\n\r\nX-Custom: second\nContent-Type: text/custom"
}, CancellationToken.None);
Check(validHeaders.Status == 200 && validHeaders.Body == "first,second|text/custom",
    "LF and CRLF headers preserve repeated custom values and content headers");

foreach (var (name, headers, keyName, keyValue) in new[]
{
    ("missing separator", "X-Custom", "", ""),
    ("invalid name", "X Custom: value", "", ""),
    ("control character", "X-Custom: value\0", "", ""),
    ("bare carriage return", "X-Custom: first\rX-Another: second", "", ""),
    ("API key name", "", "X Key", "value"),
    ("API key value", "", "X-Key", "value\nsecond")
})
{
    try
    {
        await client.SendAsync(new ApiRequest
        {
            Url = $"{origin}/headers", Method = "POST", Headers = headers,
            Auth = keyName.Length > 0 ? "API Key" : "Nenhuma", ApiKeyName = keyName, ApiKey = keyValue
        }, CancellationToken.None);
        throw new InvalidOperationException($"FAIL: invalid header reached transport ({name})");
    }
    catch (ArgumentException)
    {
        Check(ApiTrafficMonitor.Snapshot().Entries.First().State == "Falha"
            && Volatile.Read(ref headerRequests) == 1, $"rejects {name} before transport");
    }
}

const int urlLimit = 16 * 1024;
const int headerLimit = 64 * 1024;
const int inlineBodyLimit = 4 * 1024 * 1024;
var sizeUrl = $"{origin}/size-limit";
var urlAtLimit = sizeUrl + "#" + new string('a', urlLimit - sizeUrl.Length - 1);
var headersAtLimit = "X-Local: a" + new string(' ', headerLimit - "X-Local: a".Length);
var bodyAtLimit = new string('é', inlineBodyLimit / 2);
var exactLimits = await client.SendAsync(new ApiRequest
{
    Url = urlAtLimit, Headers = headersAtLimit, Body = bodyAtLimit, Method = "POST", Payload = "Texto"
}, CancellationToken.None);
Check(exactLimits.Status == 200 && exactLimits.Body == inlineBodyLimit.ToString()
    && Volatile.Read(ref sizeLimitRequests) == 1, "exact URL, header block and UTF-8 body limits reach the server");

foreach (var (field, request) in new[]
{
    ("URL", new ApiRequest { Url = urlAtLimit + "a" }),
    ("cabeçalhos", new ApiRequest { Url = sizeUrl, Headers = headersAtLimit + "a" }),
    ("4 MiB", new ApiRequest { Url = sizeUrl, Body = bodyAtLimit + "a", Method = "POST", Payload = "Texto" })
})
{
    try
    {
        await client.SendAsync(request, CancellationToken.None);
        throw new InvalidOperationException($"FAIL: oversized input should be rejected ({field})");
    }
    catch (ArgumentException error) when (error.Message.Contains(field, StringComparison.Ordinal))
    {
        Check(Volatile.Read(ref sizeLimitRequests) == 1, $"oversized {field} rejected before transport");
    }
}
var ignoredGetBody = await client.SendAsync(new ApiRequest
{
    Url = sizeUrl, Body = bodyAtLimit + "a", Method = "GET", Payload = "Texto"
}, CancellationToken.None);
Check(ignoredGetBody.Status == 200 && ignoredGetBody.Body == "0", "ignored GET body does not count against inline body limit");

var directory = Directory.CreateTempSubdirectory();
try
{
    var path = Path.Combine(directory.FullName, "fixture.bin");
    await using (var file = File.Create(path))
    {
        for (var i = 0; i < 128; i++)
            await file.WriteAsync(RandomNumberGenerator.GetBytes(65536));
    }
    string expected;
    await using (var file = File.OpenRead(path))
        expected = Convert.ToHexString(await SHA256.HashDataAsync(file));

    foreach (var (kind, payload) in new[] { ("binary", "Binário"), ("multipart", "Multipart") })
    {
        var response = await client.SendAsync(new ApiRequest
        {
            Url = $"{origin}/upload/{kind}", Method = "POST", Payload = payload,
            FilePath = path, FileField = "attachment", Body = "mode=test"
        }, CancellationToken.None);
        Check(response.Status == 200 && response.Body == expected, $"{kind} upload preserves file hash");
        response = await client.SendAsync(new ApiRequest
        {
            Url = $"{origin}/redirect/upload/{kind}", Method = "POST", Payload = payload,
            FilePath = path, FileField = "attachment", Body = "mode=test"
        }, CancellationToken.None);
        Check(response.Status == 200 && response.Body == expected, $"{kind} upload preserves file hash after 307");
        using var releasedFile = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }
    using (var file = File.OpenWrite(path))
        file.SetLength(128L * 1024 * 1024);
    using var cancellation = new CancellationTokenSource();
    var pending = client.SendAsync(new ApiRequest
    {
        Url = $"{origin}/cancel-upload", Method = "POST", Payload = "Binário", FilePath = path
    }, cancellation.Token);
    try
    {
        await uploadStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Check(!pending.IsCompleted, "upload is in progress before cancellation");
        cancellation.Cancel();
        try
        {
            await pending.WaitAsync(TimeSpan.FromSeconds(10));
            throw new InvalidOperationException("FAIL: upload should have been canceled");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Check(ApiTrafficMonitor.Snapshot().Entries.First().State == "Cancelada", "Flow records upload cancellation");
        }
        using var releasedFile = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }
    finally
    {
        cancellation.Cancel();
        releaseUpload.TrySetResult();
    }
}
finally
{
    directory.Delete(recursive: true);
}

await TestSaveResponseAsync();
await TestTlsTrustAsync();
await TestCurlImportAsync();
await TestQueryParameterEditorAsync();
await TestFormFieldsAsync();
TestHistoryHeaderPrivacy();
TestTrafficHistory();
TestRequestStore();
TestJsonResponseTree();
TestProxySettingsRollback();
TestProxyBackup();
TestProxyOwner();

static void TestProxyOwner()
{
    using var process = Process.GetCurrentProcess();
    var started = process.StartTime.ToUniversalTime().Ticks;
    var backup = new ProxySettingsBackup(process.Id, started, ProxySettingsBackup.ServerForPort(8123), []);
    Check(backup.IsOwnerRunning(), "proxy recovery recognizes its live owner process");
    Check(!(backup with { Started = started - 1 }).IsOwnerRunning(),
        "matching PID with a different process start time is orphaned");

    var exited = false;
    Check(!ProcessIdentity.MatchesRunningOwner(started, () => exited, () =>
    {
        exited = true;
        throw new InvalidOperationException("process exited while reading its start time");
    }), "proxy recovery recognizes an owner that exits during the start time query");

    exited = false;
    Check(!ProcessIdentity.MatchesRunningOwner(started, () => exited, () =>
    {
        exited = true;
        return started;
    }), "proxy recovery rechecks liveness after reading a matching start time");

    var denied = new System.ComponentModel.Win32Exception(5);
    try
    {
        ProcessIdentity.MatchesRunningOwner(started, () => false, () => throw denied);
        throw new InvalidOperationException("FAIL: access denial could trigger unsafe proxy recovery");
    }
    catch (System.ComponentModel.Win32Exception error) when (ReferenceEquals(error, denied))
    {
        Check(true, "proxy owner lookup propagates access denial while the owner may still be alive");
    }
}
await TestProxyBackupLockAsync();

static async Task TestProxyBackupLockAsync()
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var path = Path.Combine(directory.FullName, "backup.json");
        var server = ProxySettingsBackup.ServerForPort(8123);
        var values = ProxySettingsRollback.InstalledValues(server)
            .Select(entry => ProxySavedValue.Capture(entry.Key, entry.Value)).ToArray();
        var backup = new ProxySettingsBackup(17, 42, server, values);
        backup.Publish(path);
        try
        {
            using var lease = ProxySettingsBackup.AcquireLock(path);
            Check(await RunProxyLockProbeAsync(path) == 17 && ProxySettingsBackup.Load(path)?.Pid == backup.Pid,
                "a competing process cannot access the recovery section while its owner holds the lock");
            throw new InvalidOperationException("simulated failure during recovery");
        }
        catch (InvalidOperationException error) when (error.Message == "simulated failure during recovery") { }

        Check(await RunProxyLockProbeAsync(path) == 0 && ProxySettingsBackup.Load(path)?.Pid == backup.Pid,
            "a failed recovery releases the lock and preserves the backup for another process");
    }
    finally { directory.Delete(recursive: true); }
}

static async Task<int> RunProxyLockProbeAsync(string path)
{
    var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Test executable unavailable.");
    var start = new ProcessStartInfo(executable) { UseShellExecute = false };
    if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        start.ArgumentList.Add(System.Reflection.Assembly.GetExecutingAssembly().Location);
    start.ArgumentList.Add("--proxy-lock-probe");
    start.ArgumentList.Add(path);
    using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start proxy lock probe.");
    try
    {
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        return process.ExitCode;
    }
    finally
    {
        if (!process.HasExited)
        {
            process.Kill();
            await process.WaitForExitAsync();
        }
    }
}

static void TestProxyBackup()
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var path = Path.Combine(directory.FullName, "backup.json");
        Check(ProxySettingsBackup.Load(path) is null, "missing proxy backup is recognized");
        const string legacy = """
            {"Pid":17,"Started":42,"Server":"http=127.0.0.1:8123;https=127.0.0.1:8123","Values":[
              {"Name":"ProxyEnable","Exists":true,"Text":null,"Number":0},
              {"Name":"ProxyServer","Exists":true,"Text":"original-proxy","Number":null},
              {"Name":"ProxyOverride","Exists":false,"Text":null,"Number":null},
              {"Name":"AutoConfigURL","Exists":false,"Text":null,"Number":null}
            ]}
            """;
        File.WriteAllText(path, legacy);
        var previous = ProxySettingsBackup.Load(path);
        Check(previous is { Pid: 17, Started: 42 }
            && Equals(previous.Values.Single(value => value.Name == "ProxyEnable").ToRegistryValue(), 0),
            "proxy backup keeps the previous JSON schema");
        var expandable = new ProxyExpandableString("%TEMP%/proxy.pac");
        var candidate = previous! with
        {
            Pid = 18,
            SessionId = Guid.NewGuid(),
            Server = ProxySettingsBackup.ServerForPort(8124),
            Values = [.. previous.Values.Where(value => value.Name != "AutoConfigURL"), ProxySavedValue.Capture("AutoConfigURL", expandable)]
        };
        try
        {
            candidate.Publish(path);
            throw new InvalidOperationException("FAIL: publication must not overwrite a previous backup");
        }
        catch (IOException)
        {
            Check(File.ReadAllText(path) == legacy && !Directory.EnumerateFiles(directory.FullName, "*.tmp").Any(),
                "failed proxy backup publication preserves the existing file and removes the temporary file");
        }

        File.Delete(path);
        var owners = new[] { candidate, candidate with { Pid = 19, Server = ProxySettingsBackup.ServerForPort(8125) } };
        var published = new System.Collections.Concurrent.ConcurrentBag<ProxySettingsBackup>();
        Parallel.ForEach(owners, owner =>
        {
            try
            {
                owner.Publish(path);
                published.Add(owner);
            }
            catch (IOException error) when (error.InnerException is IOException || File.Exists(path)) { }
        });
        var winner = published.Single();
        var stored = ProxySettingsBackup.Load(path);
        Check(stored?.Pid == winner.Pid && stored.Server == winner.Server && stored.Values.SequenceEqual(winner.Values)
            && !Directory.EnumerateFiles(directory.FullName, "*.tmp").Any(),
            "competing proxy backup writers publish exactly one complete recovery file");
        Check(Equals(stored!.Values.Single(value => value.Name == "AutoConfigURL").ToRegistryValue(), expandable),
            "proxy backup round-trips expandable registry values without expanding variables");

        var owned = ProxySettingsBackup.LoadOwned(path, winner);
        Check(owned.SessionId == winner.SessionId && owned.Values.SequenceEqual(winner.Values),
            "active session can reload its own backup");
        foreach (var (scenario, different) in new[]
        {
            ("another session on the same process and port", winner with { SessionId = Guid.NewGuid() }),
            ("changed settings under the same session ID", winner with
            {
                Values = [.. winner.Values[..^1], ProxySavedValue.Capture("AutoConfigURL", "different")]
            }),
            ("legacy backup without a session ID", winner with { SessionId = null })
        })
        {
            var contents = JsonSerializer.Serialize(different);
            File.WriteAllText(path, contents);
            try
            {
                ProxySettingsBackup.LoadOwned(path, winner);
                throw new InvalidOperationException($"FAIL: expected ownership rejection ({scenario})");
            }
            catch (IOException)
            {
                Check(File.ReadAllText(path) == contents, $"active recovery refuses {scenario} and keeps the file");
            }
        }

        foreach (var (scenario, invalid) in new[]
        {
            ("invalid owner", candidate with { Pid = 0 }),
            ("empty session ID", candidate with { SessionId = Guid.Empty }),
            ("invalid address", candidate with { Server = "http=127.0.0.1:70000;https=127.0.0.1:70000" }),
            ("mismatched ports", candidate with { Server = "http=127.0.0.1:8124;https=127.0.0.1:8125" }),
            ("missing setting", candidate with { Values = candidate.Values[..^1] }),
            ("duplicate setting", candidate with { Values = [.. candidate.Values[..^1], candidate.Values[0]] }),
            ("inconsistent value", candidate with
            {
                Values = [.. candidate.Values[..^1], new ProxySavedValue("AutoConfigURL", false, "value", null)]
            })
        })
        {
            var json = JsonSerializer.Serialize(invalid);
            File.WriteAllText(path, json);
            try
            {
                ProxySettingsBackup.Load(path);
                throw new InvalidOperationException($"FAIL: invalid proxy backup accepted ({scenario})");
            }
            catch (InvalidDataException)
            {
                Check(File.ReadAllText(path) == json, $"proxy backup rejects {scenario} and leaves the file intact");
            }
        }
    }
    finally { directory.Delete(recursive: true); }
}

static void TestProxySettingsRollback()
{
    const string server = "session-proxy";
    var originalConfig = new ProxyExpandableString("%TEMP%/proxy.pac");
    var saved = new Dictionary<string, object?>
    {
        ["ProxyServer"] = "original-proxy",
        ["ProxyEnable"] = 0,
        ["ProxyOverride"] = null,
        ["AutoConfigURL"] = originalConfig
    };
    var current = ProxySettingsRollback.InstalledValues(server);
    current["ProxyOverride"] = "external-bypass";
    var refreshes = 0;
    ProxySettingsRollback.Restore(server, saved, name => current[name],
        (name, value) => current[name] = value, () => refreshes++);
    Check(Equals(current["ProxyOverride"], "external-bypass") && Equals(current["ProxyServer"], "original-proxy")
        && Equals(current["ProxyEnable"], 0) && Equals(current["AutoConfigURL"], originalConfig) && refreshes == 1,
        "proxy recovery preserves an externally changed field and restores session values");

    current = ProxySettingsRollback.InstalledValues(server);
    var externalOverride = new ProxyExpandableString("<-loopback>");
    current["ProxyOverride"] = externalOverride;
    ProxySettingsRollback.Restore(server, saved, name => current[name],
        (name, value) => current[name] = value, () => { });
    Check(Equals(current["ProxyOverride"], externalOverride) && Equals(current["AutoConfigURL"], originalConfig),
        "proxy restore distinguishes a changed registry type from the session value");

    current = ProxySettingsRollback.InstalledValues(server);
    current["ProxyServer"] = "external-proxy";
    ProxySettingsRollback.Restore(server, saved, name => current[name],
        (_, _) => throw new InvalidOperationException("FAIL: recovery modified external proxy settings"), () => refreshes++);
    Check(refreshes == 1 && Equals(current["ProxyServer"], "external-proxy"), "external proxy ownership prevents rollback");

    foreach (var changedAfter in new[] { "ProxyEnable", "AutoConfigURL" })
    {
        current = ProxySettingsRollback.InstalledValues(server);
        var writes = new List<string>();
        ProxySettingsRollback.Restore(server, saved, name => current[name], (name, value) =>
        {
            writes.Add(name);
            current[name] = value;
            if (name == changedAfter) current["ProxyServer"] = "external-proxy";
        }, () => refreshes++);
        Check(writes.Count > 0 && writes[^1] == changedAfter && !writes.Contains("ProxyServer")
            && Equals(current["ProxyServer"], "external-proxy") && refreshes == 1,
            $"proxy rollback stops if ownership changes after writing {changedAfter}");
    }

    current = ProxySettingsRollback.InstalledValues(server);
    try
    {
        ProxySettingsRollback.Restore(server, saved, name => current[name], (name, value) =>
        {
            if (name == "AutoConfigURL") throw new IOException("simulated registry failure");
            current[name] = value;
        }, () => refreshes++);
        throw new InvalidOperationException("FAIL: expected a simulated registry failure");
    }
    catch (IOException)
    {
        Check(Equals(current["ProxyServer"], server), "partial restoration retains the session marker for retry");
    }

    try
    {
        ProxySettingsRollback.Restore(server, saved, name => current[name],
            (name, value) => current[name] = value, () => throw new IOException("simulated refresh failure"));
        throw new InvalidOperationException("FAIL: expected a simulated refresh failure");
    }
    catch (IOException)
    {
        Check(saved.All(pair => Equals(current[pair.Key], pair.Value)), "retry restores all fields before refreshing Windows");
    }

    ProxySettingsRollback.Restore(server, saved, name => current[name],
        (_, _) => throw new InvalidOperationException("FAIL: refresh retry rewrote restored settings"), () => refreshes++);
    Check(refreshes == 2, "recovery retries the notification after all fields are restored");
}

static void TestJsonResponseTree()
{
    using var array = JsonDocument.Parse(JsonSerializer.Serialize(Enumerable.Range(0, 251)));
    var pages = JsonResponseTree.Pages(array.RootElement).ToArray();
    Check(pages.Select(page => page.Length).SequenceEqual(new[] { 100, 100, 51 }),
        "wide JSON arrays are split into bounded pages");
    var items = pages.SelectMany(page => page);
    Check(items.Select(item => item.Value.GetInt32()).SequenceEqual(Enumerable.Range(0, 251))
        && items.Select(item => item.Label).SequenceEqual(Enumerable.Range(0, 251).Select(index => index.ToString(System.Globalization.CultureInfo.InvariantCulture))),
        "array labels and values stay in order across pages");

    var repeatedProperties = string.Join(",", Enumerable.Range(0, 200).Select(index => $"\"key\":{index}"));
    using var obj = JsonDocument.Parse("{" + repeatedProperties + "}");
    var objectPages = JsonResponseTree.Pages(obj.RootElement).ToArray();
    Check(objectPages.Length == 2 && objectPages.All(page => page.Length == 100)
        && objectPages.SelectMany(page => page).All(item => item.Label == "key")
        && objectPages.SelectMany(page => page).Select(item => item.Value.GetInt32()).SequenceEqual(Enumerable.Range(0, 200)),
        "object paging preserves duplicate properties and has no trailing empty page");

    using var nested = JsonDocument.Parse("""{"root":[{},[],false]}""");
    var children = JsonResponseTree.Pages(JsonResponseTree.Pages(nested.RootElement).Single().Single().Value).Single();
    Check(children.Length == 3 && children.All(item => !JsonResponseTree.Pages(item.Value).Any()),
        "nested containers, empty containers and scalars enumerate correctly");
}

async Task TestSaveResponseAsync()
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var path = Path.Combine(directory.FullName, "response.bin");
        File.WriteAllText(path, "previous response");
        var size = previewLimit + 17;
        var response = await client.SendAsync(new ApiRequest { Url = $"{origin}/gzip/{size}" }, CancellationToken.None, path);
        Check(response.Status == 200 && response.IsTruncated && response.Bytes == previewLimit && response.SavedBytes == size
            && File.ReadAllText(path) == new string('g', size), "save streams the full decoded body beyond the preview");
        Check(ApiTrafficMonitor.Snapshot().Entries.First().Bytes == size, "Flow reports full bytes saved");

        File.WriteAllText(path, "keep existing");
        using var cancellation = new CancellationTokenSource();
        var pending = client.SendAsync(new ApiRequest { Url = $"{origin}/slow/save" }, cancellation.Token, path);
        try
        {
            await slowResponses["save"].Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!Directory.EnumerateFiles(directory.FullName, "*.tmp").Any())
                await Task.Delay(10, deadline.Token);
            cancellation.Cancel();
            try
            {
                await pending.WaitAsync(TimeSpan.FromSeconds(10));
                throw new InvalidOperationException("FAIL: saving should have been canceled");
            }
            catch (OperationCanceledException)
            {
                Check(File.ReadAllText(path) == "keep existing"
                    && !Directory.EnumerateFiles(directory.FullName, "*.tmp").Any(),
                    "canceling a partial save preserves destination and removes the temporary file");
            }
        }
        finally { cancellation.Cancel(); }

        try
        {
            var oversized = NativeApiService.MaxSavedResponseBytes + 1;
            await client.SendAsync(new ApiRequest { Url = $"{origin}/gzip/{oversized}", TimeoutMs = 60000 },
                CancellationToken.None, path);
            throw new InvalidOperationException("FAIL: saving above the limit should fail");
        }
        catch (IOException error) when (error.Message.Contains("128 MiB", StringComparison.Ordinal))
        {
            Check(File.ReadAllText(path) == "keep existing" && !Directory.EnumerateFiles(directory.FullName, "*.tmp").Any(),
                "decoded save limit preserves the destination and removes the temporary file");
        }
    }
    finally { directory.Delete(recursive: true); }
}

async Task TestFormFieldsAsync()
{
    foreach (var payload in new[] { "Form URL Encoded", "Multipart" })
    {
        var result = await client.SendAsync(new ApiRequest
        {
            Url = $"{origin}/form-fields", Method = "POST", Payload = payload,
            Body = " tag=first\r\nmemo=  a=b  \n\ntag=second\nempty=\nflag"
        }, CancellationToken.None);
        Check(result.Status == 200 && result.Body == """{"Tag":["first","second"],"Memo":"  a=b  ","Empty":true,"Flag":true}""",
            $"{payload} preserves repeated fields, significant spaces and empty values");
    }

    foreach (var (payload, body) in new[] { ("Form URL Encoded", "=no-name"), ("Multipart", "field=one\rtwo") })
    {
        try
        {
            await client.SendAsync(new ApiRequest
            {
                Url = $"{origin}/form-fields", Method = "POST", Payload = payload, Body = body
            }, CancellationToken.None);
            throw new InvalidOperationException("Expected malformed form input to fail.");
        }
        catch (ArgumentException error) when (error.Message.Contains("linha 1", StringComparison.Ordinal))
        {
            Check(Volatile.Read(ref formRequests) == 2, $"{payload} rejects malformed field syntax before sending");
        }
    }

    try
    {
        await client.SendAsync(new ApiRequest
        {
            Url = $"{origin}/form-fields", Method = "POST", Payload = "Multipart",
            FilePath = "unopened.etl", FileField = " "
        }, CancellationToken.None);
        throw new InvalidOperationException("Expected invalid multipart file field to fail.");
    }
    catch (ArgumentException error) when (error.Message.Contains("campo do arquivo", StringComparison.Ordinal))
    {
        Check(Volatile.Read(ref formRequests) == 2, "Multipart validates file field names before opening or sending files");
    }
}

async Task TestQueryParameterEditorAsync()
{
    var url = $"{origin}/query-editor?q=a+b&q=a%20b&flag&empty=&amp=%26&hash=%23&line=%0A#section?keep";
    var lines = QueryParameterEditor.Read(url);
    Check(lines == "q=a+b\nq=a%20b\nflag\nempty=\namp=%26\nhash=%23\nline=%0A",
        "query editor preserves repeated names, flags, empty values and encoded delimiters");
    Check(QueryParameterEditor.Apply(url, lines.Replace("\n", "\r\n", StringComparison.Ordinal)) == url,
        "Windows editor line endings round-trip the original query and fragment");
    Check(QueryParameterEditor.Apply(url, "") == $"{origin}/query-editor#section?keep"
        && QueryParameterEditor.Read($"{origin}/query-editor#section?keep") == "",
        "clearing parameters retains the fragment and ignores its question marks");
    Check(QueryParameterEditor.Read("http://localhost/?a&&b&") == "a\n\nb\n"
        && QueryParameterEditor.Apply("http://localhost/", "a\n\nb\n") == "http://localhost/?a&&b&",
        "query editor preserves empty segments and trailing separators");

    var edited = QueryParameterEditor.Apply(url, lines + "\nadded=%2B");
    var response = await client.SendAsync(new ApiRequest { Url = edited }, CancellationToken.None);
    Check(response.Status == 200 && response.Body ==
        "/query-editor?q=a+b&q=a%20b&flag&empty=&amp=%26&hash=%23&line=%0A&added=%2B",
        "editing a query preserves existing encoded values on the wire");

    foreach (var invalid in new[] { "q=unescaped space", "q=a&b", "q=#fragment", "q=%2", "q=%xy" })
    {
        try
        {
            QueryParameterEditor.Apply(url, invalid);
            throw new InvalidOperationException("Expected invalid query editor input.");
        }
        catch (ArgumentException)
        {
            Check(true, "query editor rejects unencoded separators, spaces and malformed escapes");
        }
    }
}

async Task TestTlsTrustAsync()
{
    using var key = RSA.Create(2048);
    var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    var names = new SubjectAlternativeNameBuilder();
    names.AddIpAddress(IPAddress.Loopback);
    request.CertificateExtensions.Add(names.Build());
    using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(10));
    var pfx = generated.Export(X509ContentType.Pfx);
    using var certificate = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.DefaultKeySet);
    CryptographicOperations.ZeroMemory(pfx);

    var tlsBuilder = WebApplication.CreateBuilder();
    tlsBuilder.Logging.ClearProviders();
    tlsBuilder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listener => listener.UseHttps(certificate)));
    await using var tls = tlsBuilder.Build();
    var accepted = 0;
    tls.MapGet("/", () =>
    {
        Interlocked.Increment(ref accepted);
        return Results.Text("loopback TLS");
    });
    await tls.StartAsync();
    var url = tls.Urls.Single();

    var fingerprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);
    using var fixtureHandler = new HttpClientHandler
    {
        UseProxy = false,
        ServerCertificateCustomValidationCallback = (_, presented, _, _) =>
            presented?.GetCertHashString(HashAlgorithmName.SHA256) == fingerprint
    };
    using var fixture = new HttpClient(fixtureHandler) { Timeout = TimeSpan.FromSeconds(10) };
    Check(await fixture.GetStringAsync(url) == "loopback TLS", "TLS fixture responds when its test certificate is pinned");

    try
    {
        await client.SendAsync(new ApiRequest { Url = url, TimeoutMs = 10000 }, CancellationToken.None);
        throw new InvalidOperationException("Expected the HTTP client to reject an untrusted certificate.");
    }
    catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.SecureConnectionError)
    {
        Check(Volatile.Read(ref accepted) == 1 && ApiTrafficMonitor.Snapshot().Entries.First().State == "Falha",
            "HTTP client rejects the untrusted certificate before sending a request");
    }
}

async Task TestCurlImportAsync()
{
    var url = $"{origin}/curl-import";
    var form = CurlImporter.Parse($"curl --url='{url}' -d '' \\\r\n --data='q=a%2Bb&empty=' --max-time=.125");
    Check(form.Method == "POST" && form.TimeoutMs == 125 && !form.FollowRedirects
        && form.Body == "q=a%2Bb&empty=", "cURL handles a leading empty argument without adding a separator and preserves the redirect default");
    var emptyOnly = CurlImporter.Parse($"curl --data='' '{url}'");
    Check(emptyOnly.Method == "POST" && emptyOnly.Body.Length == 0 && emptyOnly.Payload == "Texto",
        "An explicitly empty cURL body still selects POST");
    var formResponse = await client.SendAsync(form, CancellationToken.None);
    Check(formResponse.Status == 200 && formResponse.Body == "application/x-www-form-urlencoded|q=a%2Bb&empty=",
        "cURL form data reaches loopback verbatim without being encoded twice");

    var json = CurlImporter.Parse($$"""curl -XPOST -H'Content-Type: application/json' --data-binary="{\"message\":\"a\tb\"}" '{{url}}'""");
    var jsonResponse = await client.SendAsync(json, CancellationToken.None);
    Check(jsonResponse.Status == 200 && jsonResponse.Body == """application/json|{"message":"a\tb"}""",
        "cURL preserves JSON escapes inside Bash double quotes and the declared media type");

    var raw = CurlImporter.Parse($"curl -L --user='local:example:password' --data-raw='@literal' '{url}'");
    Check(raw.Body == "@literal" && raw.FollowRedirects && raw.Auth == "Basic"
        && raw.Username == "local" && raw.Password == "example:password",
        "cURL preserves literal data, explicit redirects and Basic credentials");

    foreach (var command in new[]
    {
        $"curl '{url}' --url='{url}'",
        $"curl '{url}' --data '@file'",
        $"curl '{url}' --request=GET --data='payload'",
        $"curl '{url}' --max-time=invalid",
        $"curl '{url}' -H 'Accept:'",
        $"curl '{url}' --unsupported=hidden-option-value",
        $"curl '{url}' --data \"$VARIABLE\"",
        $"curl '{url}' --data 'unterminated"
    })
    {
        try
        {
            CurlImporter.Parse(command);
            throw new InvalidOperationException("Expected cURL input to be rejected.");
        }
        catch (ArgumentException error)
        {
            Check(!error.Message.Contains("hidden-option-value", StringComparison.Ordinal),
                "Unsupported or malformed cURL input is rejected without echoing option values");
        }
    }
}

static void TestHistoryHeaderPrivacy()
{
    const string rawHeaders = "Authorization: first-private\r\n second-private\r\n"
        + "\tFollow-on: folded-private\nmissing-separator-private\nInvalid Name: invalid-private\n"
        + "X-Local-Key: key-private\nX-Trace: safe-value\nLink: <http://localhost/url-private>\n";
    var headers = ApiTrafficMonitor.Headers(rawHeaders, "x-local-key");
    Check(headers == "Authorization: [oculto]\nX-Local-Key: [oculto]\nX-Trace: safe-value\nLink: [oculto]",
        "history masks credentials and URI headers and omits malformed and continuation lines");

    var clipped = ApiTrafficMonitor.Headers("X-Trace: safe\nX-Huge: " + new string('a', 32768) + "\nX-Later: value");
    Check(clipped.StartsWith("X-Trace: safe\n", StringComparison.Ordinal) && clipped.Contains("32 Ki")
        && !clipped.Contains("X-Huge") && !clipped.Contains("X-Later"),
        "history bounds the sanitized header preview without exposing partial lines");

    var id = ApiTrafficMonitor.BeginExternal("GET",
        "http://localhost/resource?Session%5FId=session-private&api+key=api-private&userCredential=credential-private&page=3",
        "test", rawHeaders.Replace("X-Local-Key", "X-Api-Key", StringComparison.Ordinal));
    ApiTrafficMonitor.ExternalDetails(id, false, "WWW-Authenticate: challenge-private\nContent-Location: /other-private", false,
        401, 0, 1, "Erro HTTP");
    var entry = ApiTrafficMonitor.Snapshot().Entries.First();
    Check(entry.Id == id && entry.Url.Contains("page=3") && !JsonSerializer.Serialize(entry).Contains("-private"),
        "history removes recognized query, header and challenge secrets from serialized records");
}

static void TestTrafficHistory()
{
    ApiTrafficMonitor.Clear();
    Guid Add() => ApiTrafficMonitor.BeginExternal("GET", "http://localhost/history", "test", "");
    var before = ApiTrafficMonitor.Snapshot();
    Check(ApiTrafficMonitor.SnapshotSince(before.Revision) is null, "unchanged Flow revision returns no snapshot");

    var pending = Add();
    var captured = ApiTrafficMonitor.SnapshotSince(before.Revision)!.Value;
    Check(captured.Entries.Single().Id == pending && captured.Entries[0].State == "Pendente",
        "changed revision returns the current immutable entries");
    ApiTrafficMonitor.Fail(pending, "Timeout", 3, "");
    Check(captured.Entries[0].State == "Pendente"
        && ApiTrafficMonitor.SnapshotSince(captured.Revision)!.Value.Entries[0].State == "Timeout",
        "a published snapshot retains its previous values after a status update");

    var cleared = Add();
    ApiTrafficMonitor.Clear();
    var empty = ApiTrafficMonitor.Snapshot();
    ApiTrafficMonitor.Complete(cleared, new ApiResponse(200, "OK", "", "", 0, 1), 1, null);
    Check(empty.Entries.Length == 0 && ApiTrafficMonitor.SnapshotSince(empty.Revision) is null,
        "completion after clearing history cannot recreate a request or advance the revision");

    var oldest = Add();
    var ids = new Guid[350];
    Parallel.For(0, ids.Length, index => ids[index] = Add());
    var full = ApiTrafficMonitor.Snapshot();
    Check(full.Entries.Length == 300 && full.Entries.Select(entry => entry.Id).Distinct().Count() == 300
        && full.Entries.All(entry => entry.Id != oldest),
        "concurrent traffic keeps a bounded, unique history and evicts the oldest row");

    Parallel.ForEach(ids, id => ApiTrafficMonitor.Fail(id, "Timeout", 1, ""));
    ApiTrafficMonitor.Fail(oldest, "Timeout", 1, "");
    var updated = ApiTrafficMonitor.Snapshot();
    Check(updated.Revision == full.Revision + 300 && updated.Entries.All(entry => entry.State == "Timeout")
        && updated.Entries.Select(entry => entry.Id).SequenceEqual(full.Entries.Select(entry => entry.Id)),
        "concurrent completion updates only retained rows and preserves insertion order");
    ApiTrafficMonitor.Clear();
}

static void TestRequestStore()
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var path = Path.Combine(directory.FullName, "requests.json");
        var key = RandomNumberGenerator.GetBytes(32);
        byte[] Protect(byte[] plaintext)
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var ciphertext = new byte[plaintext.Length];
            using var aes = new AesGcm(key, tag.Length);
            aes.Encrypt(nonce, plaintext, ciphertext, tag);
            return [.. nonce, .. tag, .. ciphertext];
        }
        byte[] Unprotect(byte[] payload)
        {
            var plaintext = new byte[payload.Length - 28];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(payload.AsSpan(0, 12), payload.AsSpan(28), payload.AsSpan(12, 16), plaintext);
            return plaintext;
        }
        var first = new NativeRequestStore(path, Protect, Unprotect);
        var second = new NativeRequestStore(path, Protect, Unprotect);
        Check(first.Load().Count == 0, "missing request store loads an empty collection");

        var legacyId = Guid.NewGuid();
        File.WriteAllText(path, $$"""[{"Id":"{{legacyId}}","Name":"Legacy","Token":"legacy-secret"}]""");
        var stale = first.Load().Single();
        Check(stale.Id == legacyId && stale.Name == "Legacy" && stale.Token == "", "legacy JSON array still loads");

        var added = new ApiRequest
        {
            Name = "Independent", Token = "token-secret", Password = "password-secret", ApiKey = "api-secret",
            Url = "https://localhost/?token=query-secret", Headers = "Authorization: Bearer header-secret",
            Body = "{\"password\":\"body-secret\"}"
        };
        var legacyContents = File.ReadAllText(path);
        var failedProtection = new NativeRequestStore(path, _ => throw new CryptographicException(), Unprotect);
        try
        {
            failedProtection.Add(added);
            throw new InvalidOperationException("FAIL: failed protection must reject the write");
        }
        catch (CryptographicException)
        {
            Check(File.ReadAllText(path) == legacyContents, "failed migration preserves the legacy file");
        }
        var updated = new ApiRequest { Id = legacyId, Name = "Updated" };
        Parallel.Invoke(() => second.Add(added), () => first.Update(stale, updated));
        Check(first.Load().Select(request => request.Name).Order().SequenceEqual(new[] { "Independent", "Updated" }),
            "concurrent mutations preserve both identities");
        var saved = File.ReadAllText(path);
        using (var envelope = System.Text.Json.JsonDocument.Parse(saved))
        {
            Check(envelope.RootElement.GetProperty("Version").GetInt32() == 1
                && envelope.RootElement.GetProperty("Payload").GetBytesFromBase64().Length > 28
                && !saved.Contains("-secret", StringComparison.Ordinal), "legacy data migrates to a protected envelope");
        }
        var restored = second.Load().Single(request => request.Id == added.Id);
        Check(restored.Url == added.Url && restored.Headers == added.Headers && restored.Body == added.Body
            && restored.Token == "" && restored.Password == "" && restored.ApiKey == "",
            "protected fields round-trip while dedicated auth secrets stay out of storage");

        var unreadable = new NativeRequestStore(path, Protect, _ => throw new CryptographicException());
        try
        {
            unreadable.Add(new ApiRequest());
            throw new InvalidOperationException("FAIL: unreadable protected data must reject mutations");
        }
        catch (CryptographicException)
        {
            Check(File.ReadAllText(path) == saved, "unreadable protected data is preserved without plaintext fallback");
        }

        if (OperatingSystem.IsWindows())
        {
            var windowsPath = Path.Combine(directory.FullName, "windows-dpapi.json");
            new NativeRequestStore(windowsPath).Add(added);
            var windowsRestored = new NativeRequestStore(windowsPath).Load().Single();
            Check(windowsRestored.Headers == added.Headers && !File.ReadAllText(windowsPath).Contains("header-secret"),
                "Windows DPAPI CurrentUser protects and restores saved requests");
        }

        ExpectConflict(() => second.Update(stale, new ApiRequest { Id = legacyId, Name = "Stale" }));
        ExpectConflict(() => second.Delete(stale));
        ExpectConflict(() => second.Add(added));
        Check(File.ReadAllText(path) == saved && !Directory.EnumerateFiles(directory.FullName, "*.tmp").Any(),
            "conflicts leave the saved file untouched");
        second.Delete(second.Load().Single(request => request.Id == legacyId));
        ExpectConflict(() => first.Update(updated, new ApiRequest { Id = legacyId }));
        Check(first.Load().Single().Id == added.Id, "a stale update cannot recreate a deleted identity");

        const string invalidJson = "{broken";
        File.WriteAllText(path, invalidJson);
        try
        {
            first.Add(new ApiRequest());
            throw new InvalidOperationException("FAIL: corrupt request store must reject mutations");
        }
        catch (System.Text.Json.JsonException)
        {
            Check(File.ReadAllText(path) == invalidJson, "corrupt request store is preserved");
        }
    }
    finally
    {
        directory.Delete(recursive: true);
    }
}

static void ExpectConflict(Action operation)
{
    try
    {
        operation();
        throw new InvalidOperationException("FAIL: stale request mutation should conflict");
    }
    catch (NativeRequestConflictException) { }
}

static void Check(bool condition, string name)
{
    if (!condition)
        throw new InvalidOperationException($"FAIL: {name}");
    Console.WriteLine($"PASS: {name}");
}
