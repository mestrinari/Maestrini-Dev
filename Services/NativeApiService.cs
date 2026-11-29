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
 private const int MaxUrlCharacters = 16 * 1024;
 private const int MaxHeaderCharacters = 64 * 1024;
 private const int MaxInlineBodyBytes = 4 * 1024 * 1024;
 private const int InitialPreviewBytes = 8 * 1024 + 1;
 private const int MaxResponsePreviewBytes = 1024 * 1024;
 internal const int MaxSavedResponseBytes = 128 * 1024 * 1024;
 private const int MaxRedirects = 10;
 private readonly string _source = "API " + Guid.NewGuid().ToString("N")[..8];
 private readonly HttpClient _client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = Timeout.InfiniteTimeSpan };
 private static IEnumerable<KeyValuePair<string, string>> ParseFormFields(string text)
 {
  var lines = text.Split('\n');
  for (var index = 0; index < lines.Length; index++)
  {
   var line = lines[index];
   if (index < lines.Length - 1 && line.EndsWith('\r')) line = line[..^1];
   if (string.IsNullOrWhiteSpace(line)) continue;

   var separator = line.IndexOf('=');
   var name = (separator < 0 ? line : line[..separator]).Trim(' ', '\t');
   var value = separator < 0 ? "" : line[(separator + 1)..];
   if (!IsFormFieldName(name) || HttpHeaderSyntax.HasControlCharacter(value))
    throw new ArgumentException($"Campo de formulário inválido na linha {index + 1}.");
   yield return new(name, value);
  }
 }

 private static bool IsFormFieldName(string name) =>
     !string.IsNullOrWhiteSpace(name) && !name.Any(char.IsControl);

 private static IEnumerable<KeyValuePair<string, string>> ParseHeaders(string text)
 {
  var lines = text.Split('\n');
  for (var index = 0; index < lines.Length; index++)
  {
   var line = lines[index];
   if (index < lines.Length - 1 && line.EndsWith('\r')) line = line[..^1];
   if (line.Trim(' ', '\t').Length == 0) continue;

   var separator = line.IndexOf(':');
   if (separator < 1)
    throw new ArgumentException($"Informe os cabeçalhos no formato Nome: Valor (linha {index + 1}).");

   var name = line[..separator].Trim(' ', '\t');
   var value = line[(separator + 1)..].Trim(' ', '\t');
   ValidateHeader(name, value, $"cabeçalho na linha {index + 1}");
   yield return new(name, value);
  }
 }

 private static void ValidateHeader(string name, string value, string field)
 {
  if (!HttpHeaderSyntax.IsName(name))
   throw new ArgumentException($"Nome inválido no {field}.");

  if (HttpHeaderSyntax.HasControlCharacter(value))
   throw new ArgumentException($"Caractere de controle no valor do {field}.");
 }

 private static void ValidateInputSize(ApiRequest input)
 {
  if (input.Url.Length > MaxUrlCharacters)
   throw new ArgumentException("A URL excede o limite de 16.384 caracteres.");
  if (input.Headers.Length > MaxHeaderCharacters)
   throw new ArgumentException("O bloco de cabeçalhos excede o limite de 65.536 caracteres.");

  if (input.Method is "GET" or "HEAD" || input.Payload is "Sem body" or "Binário") return;
  if (input.Body.Length > MaxInlineBodyBytes || Encoding.UTF8.GetByteCount(input.Body) > MaxInlineBodyBytes)
   throw new ArgumentException("O corpo digitado excede o limite de 4 MiB em UTF-8.");
 }

 public async Task<ApiResponse> SendAsync(ApiRequest input, CancellationToken token, string? destinationPath = null)
 {
  ValidateInputSize(input);
  var trace = ApiTrafficMonitor.Begin(input, _source);
  var elapsed = Stopwatch.StartNew();
  try
  {
   var response = await ExecuteAsync(input, token, trace, destinationPath);
   ApiTrafficMonitor.Complete(trace, response, elapsed.ElapsedMilliseconds, input.ApiKeyName);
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
 private async Task<ApiResponse> ExecuteAsync(ApiRequest input, CancellationToken token, Guid trace, string? destinationPath)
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
    case "Form URL Encoded": request.Content = new FormUrlEncodedContent(ParseFormFields(input.Body)); break;
    case "Multipart":
     var form = new MultipartFormDataContent(); request.Content = form;
     foreach (var pair in ParseFormFields(input.Body)) form.Add(new StringContent(pair.Value), pair.Key);
     if (!string.IsNullOrWhiteSpace(input.FilePath))
     {
      if (!IsFormFieldName(input.FileField)) throw new ArgumentException("Informe um nome válido para o campo do arquivo.");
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
  foreach (var pair in ParseHeaders(input.Headers))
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
   ValidateHeader(input.ApiKeyName, input.ApiKey, "cabeçalho da API Key");
   request.Headers.Remove(input.ApiKeyName);
   request.Headers.Add(input.ApiKeyName, input.ApiKey);
  }
  ApiTrafficMonitor.Prepared(trace, request, input.ApiKeyName);
  if (input.LatencyMs > 0) await Task.Delay(input.LatencyMs, cancellation);
  var (result, redirectNotice) = await SendWithRedirectsAsync(request, uri, input.FollowRedirects, cancellation);
  using var response = result;
  using var body = await response.Content.ReadAsStreamAsync(cancellation);
  var bytes = new byte[InitialPreviewBytes];
  var read = await body.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken: cancellation);
  if (read == bytes.Length)
  {
   // Read one extra byte to distinguish an exact fit from a truncated preview.
   Array.Resize(ref bytes, MaxResponsePreviewBytes + 1);
   var remaining = bytes.AsMemory(read);
   read += await body.ReadAtLeastAsync(remaining, remaining.Length, throwOnEndOfStream: false,
       cancellationToken: cancellation);
  }
  var previewLength = Math.Min(read, MaxResponsePreviewBytes);
  var isBinary = IsBinaryMediaType(response.Content.Headers.ContentType?.MediaType);
  // The handler removes at most the outermost encoding. Any remaining coding may leave opaque bytes.
  var hasRemainingContentEncoding = previewLength > 0 && response.Content.Headers.ContentEncoding
      .Any(coding => !coding.Equals("identity", StringComparison.OrdinalIgnoreCase));
  var canDecodeText = !isBinary && !hasRemainingContentEncoding;
  var encoding = Encoding.UTF8;
  var usedCharsetFallback = false;
  if (canDecodeText && response.Content.Headers.ContentType?.CharSet is string charset)
  {
   try { encoding = Encoding.GetEncoding(charset.Trim('"')); }
   catch (Exception error) when (error is ArgumentException or NotSupportedException)
   {
    usedCharsetFallback = true;
   }
  }
  var preview = canDecodeText ? encoding.GetString(bytes, 0, previewLength) : "";
  long? savedBytes = destinationPath is null ? null
      : await SaveResponseAsync(destinationPath, body, bytes.AsMemory(0, read), cancellation);
  return new((int)response.StatusCode, response.ReasonPhrase ?? "", string.Join("\n", response.Headers.Concat(response.Content.Headers).SelectMany(h => h.Value.Select(v => h.Key + ": " + v))), preview, previewLength, watch.ElapsedMilliseconds)
  {
   IsBinary = isBinary,
   IsTruncated = read > previewLength,
   SavedBytes = savedBytes,
   HasRemainingContentEncoding = hasRemainingContentEncoding,
   UsedCharsetFallback = usedCharsetFallback,
   RedirectNotice = redirectNotice
  };
 }
 private async Task<(HttpResponseMessage Response, string? Notice)> SendWithRedirectsAsync(
     HttpRequestMessage original, Uri origin, bool follow, CancellationToken cancellation)
 {
  var response = await _client.SendAsync(original, HttpCompletionOption.ResponseHeadersRead, cancellation);
  var currentUri = origin;
  var method = original.Method;
  var content = original.Content;
  var followed = 0;
  while (follow && (int)response.StatusCode is 300 or 301 or 302 or 303 or 307 or 308
      && response.Headers.Location is Uri location)
  {
   if (!Uri.TryCreate(currentUri, location, out var target)
       || !string.Equals(target.Scheme, origin.Scheme, StringComparison.OrdinalIgnoreCase)
       || !string.Equals(target.IdnHost, origin.IdnHost, StringComparison.OrdinalIgnoreCase)
       || target.Port != origin.Port || target.UserInfo.Length != 0)
    return (response, "Redirecionamento bloqueado por mudança de origem ou credenciais na URL");

   if (followed == MaxRedirects)
    return (response, $"Limite de {MaxRedirects} redirecionamentos atingido");

   var status = (int)response.StatusCode;
   response.Dispose();
   if (((status is 301 or 302) && method == HttpMethod.Post)
       || (status == 303 && method != HttpMethod.Head))
   {
    method = HttpMethod.Get;
    content = null;
   }

   using var next = new HttpRequestMessage(method, target)
   {
    Version = original.Version,
    VersionPolicy = original.VersionPolicy
   };
   foreach (var header in original.Headers)
    next.Headers.TryAddWithoutValidation(header.Key, header.Value);
   if (content == null) next.Headers.TransferEncodingChunked = null;
   next.Content = content;
   try
   {
    response = await _client.SendAsync(next, HttpCompletionOption.ResponseHeadersRead, cancellation);
   }
   finally
   {
    // The original request owns the content and its upload stream.
    next.Content = null;
   }
   currentUri = target;
   followed++;
  }
  return (response, null);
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

 private static async Task<long> SaveResponseAsync(string destinationPath, Stream body,
     ReadOnlyMemory<byte> prefix, CancellationToken cancellation)
 {
  var destination = Path.GetFullPath(destinationPath);
  var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".response-{Guid.NewGuid():N}.tmp");
  long total = prefix.Length;
  try
  {
   await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
       bufferSize: 4096, options: FileOptions.Asynchronous | FileOptions.SequentialScan))
   {
    await file.WriteAsync(prefix, cancellation);
    var buffer = new byte[64 * 1024];
    while (true)
    {
     var maximumRead = (int)Math.Min(buffer.Length, MaxSavedResponseBytes - total + 1);
     var read = await body.ReadAsync(buffer.AsMemory(0, maximumRead), cancellation);
     if (read == 0) break;
     total += read;
     if (total > MaxSavedResponseBytes)
      throw new IOException("A resposta excede o limite de 128 MiB para salvar em disco.");
     await file.WriteAsync(buffer.AsMemory(0, read), cancellation);
    }
    await file.FlushAsync(cancellation);
   }
   cancellation.ThrowIfCancellationRequested();
   File.Move(temporary, destination, overwrite: true);
   return total;
  }
  finally
  {
   try { File.Delete(temporary); }
   catch (IOException) { }
   catch (UnauthorizedAccessException) { }
  }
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

 public void Dispose() => _client.Dispose();
}
