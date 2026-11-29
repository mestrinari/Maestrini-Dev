using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using MaestriniDev.Models;
namespace MaestriniDev.Services;
public sealed class NativeApiService : IDisposable
{
 private const int MaxResponsePreviewBytes = 1024 * 1024;
 private readonly string _source = "API " + Guid.NewGuid().ToString("N")[..8];
 private readonly HttpClient _follow = Create(true);
 private readonly HttpClient _manual = Create(false);
 private static HttpClient Create(bool follow) => new(new HttpClientHandler { AllowAutoRedirect = follow, UseCookies = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = Timeout.InfiniteTimeSpan };
 public static IEnumerable<KeyValuePair<string,string>> Pairs(string text, char separator)
 {
  foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
  {
   var index = line.IndexOf(separator);
   var key = (index < 0 ? line : line[..index]).Trim();
   if (key.Length > 0) yield return new(key, index < 0 ? "" : line[(index + 1)..].Trim());
  }
 }
 public async Task<ApiResponse> SendAsync(ApiRequest input, CancellationToken token)
 {
  var trace = ApiTrafficMonitor.Begin(input, _source);
  var elapsed = Stopwatch.StartNew();
  try
  {
   var response = await ExecuteAsync(input, token, trace);
   ApiTrafficMonitor.Complete(trace, response, elapsed.ElapsedMilliseconds);
   return response;
  }
  catch (OperationCanceledException)
  {
   var state = token.IsCancellationRequested ? "Cancelada" : "Timeout";
   ApiTrafficMonitor.Fail(trace, state, elapsed.ElapsedMilliseconds, state == "Timeout" ? "Tempo limite excedido." : "Cancelada pelo usuário ou fechamento da janela.");
   throw;
  }
  catch (Exception error)
  {
   ApiTrafficMonitor.Fail(trace, "Falha", elapsed.ElapsedMilliseconds, error is ArgumentException or System.Text.Json.JsonException ? "Requisição inválida. Confira URL, headers e payload." : "Falha de transporte ou leitura: " + error.GetType().Name);
   throw;
  }
 }
 private async Task<ApiResponse> ExecuteAsync(ApiRequest input, CancellationToken token, Guid trace)
 {
  if (!Uri.TryCreate(input.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new ArgumentException("Informe uma URL absoluta HTTP ou HTTPS.");
  using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
  if (input.TimeoutMs > 0) timeout.CancelAfter(input.TimeoutMs);
  var cancellation = timeout.Token;
  var watch = Stopwatch.StartNew();
  using var request = new HttpRequestMessage(new HttpMethod(input.Method), uri);
  if (input.Method is not ("GET" or "HEAD") && input.Payload != "Sem body")
  {
   switch (input.Payload)
   {
    case "Form URL Encoded": request.Content = new FormUrlEncodedContent(Pairs(input.Body, '=')); break;
    case "Multipart":
     var form = new MultipartFormDataContent(); request.Content = form;
     foreach (var pair in Pairs(input.Body, '=')) form.Add(new StringContent(pair.Value), pair.Key);
     if (!string.IsNullOrWhiteSpace(input.FilePath))
     {
      if (string.IsNullOrWhiteSpace(input.FileField)) throw new ArgumentException("Informe o campo do arquivo.");
      var data = OpenUpload(input.FilePath, cancellation);
      try
      {
       form.Add(data, input.FileField, Path.GetFileName(input.FilePath));
      }
      catch
      {
       data.Dispose();
       throw;
      }
     }
     break;
    case "Binário":
     if (string.IsNullOrWhiteSpace(input.FilePath)) throw new ArgumentException("Selecione um arquivo.");
     request.Content = OpenUpload(input.FilePath, cancellation);
     break;
    default:
     if (input.Payload == "JSON") { using var json = System.Text.Json.JsonDocument.Parse(input.Body); }
     request.Content = new StringContent(input.Body, Encoding.UTF8, input.Payload == "JSON" ? "application/json" : input.Payload == "GraphQL" ? "application/graphql" : "text/plain"); break;
   }
  }
  foreach (var pair in Pairs(input.Headers, ':'))
  {
   if (pair.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
   if (input.Payload == "Multipart" && pair.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) continue;
   if (!request.Headers.TryAddWithoutValidation(pair.Key, pair.Value))
   {
    request.Content ??= new ByteArrayContent([]);
    request.Content.Headers.Remove(pair.Key);
    if (!request.Content.Headers.TryAddWithoutValidation(pair.Key, pair.Value)) throw new ArgumentException($"Header inválido: {pair.Key}");
   }
  }
  if (input.Auth == "Bearer") request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", input.Token);
  if (input.Auth == "Basic") request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(input.Username + ":" + input.Password)));
  if (input.Auth == "API Key")
  {
   if (string.IsNullOrWhiteSpace(input.ApiKeyName)) throw new ArgumentException("Informe o nome da API Key.");
   request.Headers.Remove(input.ApiKeyName);
   request.Headers.Add(input.ApiKeyName, input.ApiKey);
  }
  ApiTrafficMonitor.Prepared(trace, request, input.ApiKeyName);
  if (input.LatencyMs > 0) await Task.Delay(input.LatencyMs, cancellation);
  using var response = await (input.FollowRedirects ? _follow : _manual).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
  using var body = await response.Content.ReadAsStreamAsync(cancellation);
  // Read one extra byte to distinguish an exact fit from a truncated preview.
  var bytes = new byte[MaxResponsePreviewBytes + 1];
  var read = await body.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken: cancellation);
  var previewLength = Math.Min(read, MaxResponsePreviewBytes);
  var isBinary = IsBinaryMediaType(response.Content.Headers.ContentType?.MediaType);
  var encoding = Encoding.UTF8;
  var usedCharsetFallback = false;
  if (!isBinary && response.Content.Headers.ContentType?.CharSet is string charset)
  {
   try { encoding = Encoding.GetEncoding(charset.Trim('"')); }
   catch (Exception error) when (error is ArgumentException or NotSupportedException)
   {
    usedCharsetFallback = true;
   }
  }
  return new((int)response.StatusCode, response.ReasonPhrase ?? "", string.Join("\n", response.Headers.Concat(response.Content.Headers).SelectMany(h => h.Value.Select(v => h.Key + ": " + v))), isBinary ? "" : encoding.GetString(bytes, 0, previewLength), previewLength, watch.ElapsedMilliseconds)
  { IsBinary = isBinary, IsTruncated = read > previewLength, UsedCharsetFallback = usedCharsetFallback };
 }
 private static bool IsBinaryMediaType(string? mediaType)
 {
  if (mediaType is null) return false;
  var normalized = mediaType.ToLowerInvariant();
  return normalized is "application/octet-stream" or "application/pdf" or "application/zip" or "application/gzip"
      || (normalized.StartsWith("image/", StringComparison.Ordinal) && normalized != "image/svg+xml")
      || normalized.StartsWith("audio/", StringComparison.Ordinal)
      || normalized.StartsWith("video/", StringComparison.Ordinal)
      || normalized.StartsWith("font/", StringComparison.Ordinal);
 }

 private static StreamContent OpenUpload(string path, CancellationToken cancellation)
 {
  cancellation.ThrowIfCancellationRequested();
  var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
      bufferSize: 4096, options: FileOptions.Asynchronous | FileOptions.SequentialScan);
  var content = new StreamContent(stream);
  content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
  return content;
 }

 public void Dispose() { _follow.Dispose(); _manual.Dispose(); }
}
