using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MaestriniDev.Services.PetAi;

internal static class OllamaClient
{
    internal static readonly HttpClient Shared = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseProxy = false
    }) { Timeout = Timeout.InfiniteTimeSpan };

    private static readonly HttpRequestOptionsKey<string> Model = new("Panda.OllamaModel");
    private static readonly ConcurrentDictionary<(int Port, string Model), (string[] Values, DateTimeOffset Until)> Capabilities = new();

    internal static Task<T> RunAsync<T>(HttpClient client, HttpRequestMessage request, string operation,
        Func<CancellationToken, Task<T>> execute, TimeSpan timeout, string timeoutMessage, CancellationToken token) =>
        ReferenceEquals(client, Shared)
            ? new InferenceRun("ollama", operation, request.Options.TryGetValue(Model, out var model) ? model : null)
                .ExecuteAsync(_ => PetOperationDeadline.RunAsync(execute, timeout, timeoutMessage, token), token)
            : PetOperationDeadline.RunAsync(execute, timeout, timeoutMessage, token);

    internal static HttpRequestMessage Post(Uri endpoint, string model, object payload)
    {
        InferenceModelRegistry.RequireOllamaTag(model);
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = JsonContent.Create(payload) };
        request.Options.Set(Model, model);
        return request;
    }

    internal static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request, CancellationToken token)
    {
        if (ReferenceEquals(client, Shared) && request.RequestUri is { } endpoint &&
            request.Options.TryGetValue(Model, out var model) &&
            endpoint.AbsolutePath is "/api/chat" or "/api/embed")
        {
            var key = (endpoint.Port, model);
            if (!Capabilities.TryGetValue(key, out var cached) || cached.Until <= DateTimeOffset.UtcNow)
            {
                var values = await ReadCapabilitiesAsync(client, endpoint, model, token).ConfigureAwait(false);
                cached = (values ?? [], DateTimeOffset.UtcNow.AddSeconds(values is null ? 5 : 60));
                if (Capabilities.Count >= 256)
                    Capabilities.Clear();
                Capabilities[key] = cached;
            }
            RequireCapability(cached.Values, endpoint.AbsolutePath, model);
        }
        var run = InferenceRun.Current;
        if (run is not null) run.Stage = "inference";
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (run is not null) run.HttpStatus = (int)response.StatusCode;
        return response;
    }

    internal static void RequireCapability(string[] values, string path, string model)
    {
        if (values.Length == 0)
            return;
        var required = path == "/api/embed" ? "embedding" : "completion";
        if (!values.Contains(required, StringComparer.Ordinal))
            throw new InvalidOperationException($"O modelo '{model}' não declara a capacidade '{required}' no Ollama.");
    }

    internal static async Task<string[]?> ReadCapabilitiesAsync(HttpClient client, Uri endpoint, string model, CancellationToken token)
    {
        try
        {
            return await PetOperationDeadline.RunAsync(async ct =>
            {
                using var request = Post(new Uri(endpoint, "/api/show"), model, new { model });
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    return null;
                using var doc = await ReadJsonAsync(response.Content, 1024 * 1024, "Metadados Ollama acima do limite.", ct).ConfigureAwait(false);
                if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                    !doc.RootElement.TryGetProperty("capabilities", out var capabilities) || capabilities.ValueKind != JsonValueKind.Array)
                    return null;
                var items = capabilities.EnumerateArray().ToArray();
                return items.All(item => item.ValueKind == JsonValueKind.String)
                    ? items.Select(item => item.GetString()!).ToArray() : null;
            }, TimeSpan.FromSeconds(2), "Ollama excedeu o prazo para consultar capacidades.", token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is TimeoutException or HttpRequestException or IOException or InvalidDataException or JsonException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    internal static async Task<JsonDocument> ReadJsonAsync(HttpContent content, int limit, string limitMessage, CancellationToken token)
    {
        if (string.Equals(content.Headers.ContentType?.MediaType, "application/x-ndjson", StringComparison.OrdinalIgnoreCase))
            return await ReadChatStreamAsync(content, limit, limitMessage, token).ConfigureAwait(false);
        if (content.Headers.ContentLength > limit)
            throw new InvalidDataException(limitMessage);

        using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (read == 0)
                break;
            if (read > limit - buffer.Length)
                throw new InvalidDataException(limitMessage);
            buffer.Write(chunk, 0, read);
        }
        var parsing = Stopwatch.GetTimestamp();
        var run = InferenceRun.Current is { HttpStatus: >= 200 and < 300 } active ? active : null;
        if (run is not null) run.Stage = "validation";
        var envelope = JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { AllowDuplicateProperties = false });
        if (run is not null && envelope.RootElement.ValueKind == JsonValueKind.Object)
        {
            run.Metrics.ValidationMs = Stopwatch.GetElapsedTime(parsing).TotalMilliseconds;
            ObserveMetrics(envelope.RootElement, run.Metrics);
        }
        return envelope;
    }

    private static async Task<JsonDocument> ReadChatStreamAsync(HttpContent content, int limit, string limitMessage,
        CancellationToken token)
    {
        using var input = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var line = new MemoryStream();
        var buffer = new byte[8192];
        var text = new StringBuilder();
        var receivedBytes = 0L;
        var textBytes = 0;
        var completed = false;
        JsonObject? final = null;
        var run = InferenceRun.Current;

        void ConsumeLine()
        {
            if (line.Length == 0) return;
            using var document = JsonDocument.Parse(line.ToArray(), new JsonDocumentOptions { AllowDuplicateProperties = false });
            line.SetLength(0);
            var chunk = document.RootElement;
            if (completed || chunk.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("O Ollama retornou uma sequência de resposta inválida.");
            if (chunk.TryGetProperty("error", out var streamError))
            {
                var detail = streamError.ValueKind == JsonValueKind.String ? streamError.GetString()?.Trim() : null;
                if (detail?.Length > 300) detail = detail[..300] + "…";
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(detail)
                    ? "O Ollama retornou um erro durante a geração."
                    : $"O Ollama retornou um erro durante a geração: {detail}");
            }
            if (!chunk.TryGetProperty("done", out var done) ||
                done.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidDataException("O Ollama retornou um indicador de conclusão inválido.");
            if (!chunk.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("O Ollama retornou um fragmento sem mensagem.");
            if (message.TryGetProperty("role", out var role) &&
                (role.ValueKind != JsonValueKind.String || !role.ValueEquals("assistant")))
                throw new InvalidDataException("O Ollama retornou uma mensagem com papel inesperado.");
            if (message.TryGetProperty("tool_calls", out var calls) &&
                (calls.ValueKind is not (JsonValueKind.Null or JsonValueKind.Array) ||
                 calls.ValueKind == JsonValueKind.Array && calls.GetArrayLength() > 0))
                throw new InvalidOperationException("O Ollama retornou uma chamada de ferramenta inesperada.");
            if (!message.TryGetProperty("content", out var part) || part.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("O Ollama retornou um fragmento sem conteúdo.");
            var fragment = part.GetString()!;
            text.Append(fragment);
            textBytes += Encoding.UTF8.GetByteCount(fragment);
            if (textBytes > limit)
                throw new InvalidDataException(limitMessage);
            var hasTokenData = chunk.TryGetProperty("logprobs", out var probabilities) &&
                               probabilities.ValueKind == JsonValueKind.Array;
            var count = hasTokenData ? probabilities.GetArrayLength() : 0;
            string? lastToken = null;
            if (count > 0 && probabilities[count - 1].ValueKind == JsonValueKind.Object &&
                probabilities[count - 1].TryGetProperty("token", out var tokenValue) && tokenValue.ValueKind == JsonValueKind.String)
                lastToken = tokenValue.GetString();
            run?.ObserveOllamaChunk(count, fragment.Length > 0, hasTokenData, lastToken);
            if (done.ValueKind == JsonValueKind.True)
            {
                completed = true;
                final = JsonNode.Parse(chunk.GetRawText())!.AsObject();
            }
        }

        while (true)
        {
            var read = await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
            if (read == 0) break;
            receivedBytes += read;
            if (receivedBytes > (long)limit * 16)
                throw new InvalidDataException(limitMessage);
            for (var i = 0; i < read; i++)
            {
                if (buffer[i] == '\n') { ConsumeLine(); continue; }
                if (line.Length >= limit) throw new InvalidDataException(limitMessage);
                line.WriteByte(buffer[i]);
            }
        }
        ConsumeLine();
        if (!completed || final is null)
            throw new InvalidDataException("O Ollama interrompeu a resposta antes da conclusão.");
        final["message"]!["content"] = text.ToString();
        var result = JsonDocument.Parse(final.ToJsonString());
        if (run is not null)
        {
            run.Stage = "validation";
            ObserveMetrics(result.RootElement, run.Metrics);
        }
        return result;
    }

    internal static string ChatContent(JsonElement envelope, string missingContent, string failure,
        string? tokenLimit = null, string? incomplete = null, string? unexpectedTool = null)
    {
        if (envelope.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException(missingContent);
        if (envelope.TryGetProperty("error", out var error))
        {
            if (error.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(error.GetString()))
                throw new InvalidDataException("O Ollama retornou um campo de erro inválido.");
            throw new InvalidOperationException(failure);
        }
        if (envelope.TryGetProperty("done_reason", out var reason))
        {
            if (reason.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("O Ollama retornou um motivo de encerramento inválido.");
            if (reason.ValueEquals("length"))
                throw new InvalidDataException(tokenLimit ?? "O Ollama atingiu o limite de tokens da resposta.");
        }
        if (envelope.TryGetProperty("done", out var done))
        {
            if (done.ValueKind == JsonValueKind.False)
                throw new InvalidDataException(incomplete ?? "O Ollama retornou uma resposta incompleta.");
            if (done.ValueKind != JsonValueKind.True)
                throw new InvalidDataException("O Ollama retornou um indicador de conclusão inválido.");
        }
        if (!envelope.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException(missingContent);
        if (message.TryGetProperty("role", out var role) &&
            (role.ValueKind != JsonValueKind.String || !role.ValueEquals("assistant")))
            throw new InvalidDataException("O Ollama retornou uma mensagem com papel inesperado.");
        if (message.TryGetProperty("tool_calls", out var calls) && calls.ValueKind != JsonValueKind.Null)
        {
            if (calls.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("O Ollama retornou um campo de chamadas de ferramenta inválido.");
            if (calls.GetArrayLength() > 0)
                throw new InvalidOperationException(unexpectedTool ?? "O Ollama retornou uma chamada de ferramenta inesperada.");
        }
        if (!message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String)
            throw new InvalidDataException(missingContent);
        if (ReadMetric(envelope, "total_duration") is { } duration)
            Trace.TraceInformation("Ollama: {0:F1} ms, tokens de entrada={1}, tokens gerados={2}.",
                duration / 1_000_000d, ReadMetric(envelope, "prompt_eval_count"), ReadMetric(envelope, "eval_count"));
        return content.GetString()!;
    }

    internal static void ObserveMetrics(JsonElement envelope, InferenceMetrics metrics)
    {
        metrics.ProviderTotalMs = ReadMetric(envelope, "total_duration") / 1_000_000d;
        metrics.ModelLoadMs = ReadMetric(envelope, "load_duration") / 1_000_000d;
        metrics.PromptEvaluationMs = ReadMetric(envelope, "prompt_eval_duration") / 1_000_000d;
        metrics.InferenceMs = ReadMetric(envelope, "eval_duration") / 1_000_000d;
        metrics.InputTokens = ReadMetric(envelope, "prompt_eval_count");
        metrics.OutputTokens = ReadMetric(envelope, "eval_count");
    }

    private static long? ReadMetric(JsonElement envelope, string name) =>
        envelope.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt64(out long number) && number >= 0 ? number : null;

    internal static async Task<string?> ReadErrorAsync(HttpContent content, int limit, CancellationToken token)
    {
        try
        {
            using var document = await ReadJsonAsync(content, limit, "O erro HTTP do Ollama excedeu o limite.", token).ConfigureAwait(false);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error) &&
                error.ValueKind == JsonValueKind.String ? error.GetString() : null;
        }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    internal static async Task EnsureSuccessAsync(HttpResponseMessage response, string model, int maxErrorBytes,
        string operationLabel, CancellationToken token)
    {
        if (response.IsSuccessStatusCode)
            return;

        if (response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.ServiceUnavailable)
        {
            var message = await ReadErrorAsync(response.Content, maxErrorBytes, token).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound && IsMissingModel(message, model))
                throw new InvalidOperationException(
                    $"O Ollama não encontrou o modelo '{model}' para {operationLabel}. Confira os modelos instalados e a configuração.");
            if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable &&
                message is "server busy, please try again.  maximum pending requests exceeded"
                    or "server busy, please try again. maximum pending requests exceeded")
                throw new InvalidOperationException(
                    "A fila de consultas do Ollama está cheia (HTTP 503). Aguarde um momento e tente novamente.");
        }

        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidOperationException($"O Ollama não encontrou o modelo '{model}' para {operationLabel}.");
        throw new InvalidOperationException($"O Ollama respondeu com HTTP {(int)response.StatusCode} em {operationLabel}.");
    }

    internal static async Task<int> UnloadGpuModelsAsync(CancellationToken token)
    {
        if (Environment.GetEnvironmentVariable("MAESTRINI_VULKAN_KEEP_OLLAMA_VRAM") == "1")
            return 0;

        int port;
        try { port = PetChatConfiguration.Read(Environment.GetEnvironmentVariable).Port; }
        catch (InvalidOperationException) { port = PetChatConfiguration.Default.Port; }

        var unloaded = 0;
        try
        {
            using var psTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            psTimeout.CancelAfter(TimeSpan.FromMilliseconds(600));
            using var psResponse = await Shared.GetAsync($"http://127.0.0.1:{port}/api/ps", psTimeout.Token).ConfigureAwait(false);
            if (!psResponse.IsSuccessStatusCode)
                return 0;

            using var doc = await ReadJsonAsync(psResponse.Content, 512 * 1024, "Resposta /api/ps acima do limite.", psTimeout.Token).ConfigureAwait(false);
            if (!doc.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
                return 0;

            foreach (var entry in models.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                    continue;
                var sizeVram = entry.TryGetProperty("size_vram", out var vramProp) && vramProp.ValueKind == JsonValueKind.Number &&
                               vramProp.TryGetInt64(out var vram) ? vram : 0;
                if (sizeVram <= 0)
                    continue;
                var name = entry.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String
                    ? nameProp.GetString()
                    : entry.TryGetProperty("model", out var modelProp) && modelProp.ValueKind == JsonValueKind.String
                        ? modelProp.GetString()
                        : null;
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                using var unloadTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                unloadTimeout.CancelAfter(TimeSpan.FromMilliseconds(1500));
                using var unloadReq = Post(new Uri($"http://127.0.0.1:{port}/api/generate"), name, new { model = name, keep_alive = 0 });
                using var unloadResp = await Shared.SendAsync(unloadReq, HttpCompletionOption.ResponseHeadersRead, unloadTimeout.Token).ConfigureAwait(false);
                if (unloadResp.IsSuccessStatusCode)
                    unloaded++;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Ignore when Ollama is offline or timed out; Vulkan will proceed normally.
        }

        if (unloaded > 0)
            InferenceRun.Event($"Vulkan · VRAM liberada do Ollama ({unloaded} modelo(s))");

        return unloaded;
    }

    internal static bool IsMissingModel(string? message, string model)
    {
        const string legacyHint = ", try pulling it first";
        if (message?.EndsWith(legacyHint, StringComparison.Ordinal) == true)
            message = message[..^legacyHint.Length];
        return message == $"model '{model}' not found" || message == $"model \"{model}\" not found";
    }
}
