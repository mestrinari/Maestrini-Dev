using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.PetAi;

internal sealed record PetReply(
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("reply")] string Reply,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("steps")] string[] Steps);

internal static class PetChatService
{
    private const int MaximumInputBytes = 8 * 1024;
    internal const int MaximumResponseBytes = 256 * 1024;
    private static readonly JsonSerializerOptions ReplyJsonOptions = new()
    {
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public static async Task<PetReply> AskAsync(string text, CancellationToken cancellationToken)
    {
        var configuration = PetChatConfiguration.Read(Environment.GetEnvironmentVariable);
        await OllamaRuntimeService.EnsureRunningAsync(configuration.Endpoint.Port, cancellationToken).ConfigureAwait(false);
        return await AskAsync(Client, text, configuration, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<PetReply> AskAsync(
        HttpClient client, string text, PetChatConfiguration configuration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaximumInputBytes || Encoding.UTF8.GetByteCount(text) > MaximumInputBytes)
            throw new InvalidOperationException(
                $"O texto para o Ollama excede {MaximumInputBytes / 1024} KiB em UTF-8. Selecione um trecho menor da transcrição e tente novamente.");
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Escreva uma pergunta ou envie um trecho da transcrição.", nameof(text));

        var payload = new
        {
            model = configuration.Model,
            stream = false,
            think = false,
            options = new { temperature = 0 },
            format = new
            {
                type = "object",
                properties = new
                {
                    action = new { type = "string", @enum = new[] { "chat", "create_task" } },
                    reply = new { type = "string", maxLength = 4000 },
                    title = new { type = "string", maxLength = 500 },
                    steps = new { type = "array", maxItems = 30, items = new { type = "string", maxLength = 500 } }
                },
                required = new[] { "action", "reply", "title", "steps" },
                additionalProperties = false
            },
            messages = new[]
            {
                new { role = "system", content = """
                    Você é o assistente Panda Metaleiro do MaestriniDev. Responda em português brasileiro.
                    Use create_task somente para um pedido explícito para criar uma tarefa. Preencha
                    title com o título e steps com os itens do checklist na ordem pedida.
                    Uma história, uma fala citada ou um relato transcrito sem pedido de criação é chat.
                    Para esses relatos, reconheça o conteúdo e pergunte como pode ajudar.
                    O usuário ainda vai confirmar a criação. Nunca diga que a tarefa já foi salva.
                    Para conversa use chat, title vazio e steps vazio. Use reply para responder.
                    """ },
                new { role = "user", content = text }
            }
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, configuration.Endpoint) { Content = JsonContent.Create(payload) };
        return await PetOperationDeadline.RunAsync(token => SendAsync(client, request, configuration.Model, token), configuration.Timeout,
            "A consulta ao Ollama excedeu o tempo limite.", cancellationToken).ConfigureAwait(false);
    }

    private static async Task<PetReply> SendAsync(
        HttpClient client, HttpRequestMessage request, string model, CancellationToken cancellationToken)
    {
        const string interrupted = "A conexão com o Ollama foi interrompida durante a resposta.";
        var receivedHeaders = false;
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            receivedHeaders = true;
            cancellationToken.ThrowIfCancellationRequested();
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.ServiceUnavailable)
                {
                    var message = await ReadOllamaErrorAsync(response.Content, cancellationToken).ConfigureAwait(false);
                    if (response.StatusCode == HttpStatusCode.NotFound && IsMissingModel(message, model))
                        throw new InvalidOperationException(
                            $"O Ollama não encontrou o modelo {model}. Confira os modelos instalados e MAESTRINI_OLLAMA_MODEL.");
                    if (response.StatusCode == HttpStatusCode.ServiceUnavailable &&
                        message is "server busy, please try again.  maximum pending requests exceeded"
                            or "server busy, please try again. maximum pending requests exceeded")
                        throw new InvalidOperationException("A fila de consultas do Ollama está cheia (HTTP 503). Aguarde um momento e tente novamente.");
                }

                throw new InvalidOperationException($"O Ollama local respondeu com HTTP {(int)response.StatusCode}.");
            }

            using var envelope = await ReadResponseAsync(response.Content, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return ParseReply(envelope.RootElement);
        }
        catch (HttpRequestException error)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (receivedHeaders || error.HttpRequestError == HttpRequestError.ResponseEnded ||
                error.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset or SocketError.ConnectionAborted })
                throw new InvalidOperationException(interrupted, error);
            if (error.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
                throw new InvalidOperationException(
                    $"A conexão com o Ollama foi recusada em 127.0.0.1:{request.RequestUri!.Port}. Confira se ele está em execução e verifique MAESTRINI_OLLAMA_PORT.", error);

            throw new InvalidOperationException("Não foi possível consultar o Ollama local. Verifique se ele está em execução.", error);
        }
        catch (IOException error) when (receivedHeaders || error is HttpIOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException(interrupted, error);
        }
        catch (JsonException error)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidDataException("O Ollama retornou JSON inválido ou fora do formato esperado.", error);
        }
    }

    private static async Task<string?> ReadOllamaErrorAsync(HttpContent content, CancellationToken cancellationToken)
    {
        try
        {
            using var envelope = await ReadResponseAsync(content, cancellationToken).ConfigureAwait(false);
            var root = envelope.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.String)
                return null;

            return error.GetString();
        }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static bool IsMissingModel(string? message, string model)
    {
        const string legacyHint = ", try pulling it first";
        if (message?.EndsWith(legacyHint, StringComparison.Ordinal) == true)
            message = message[..^legacyHint.Length];

        return message == $"model '{model}' not found" || message == $"model \"{model}\" not found";
    }

    private static async Task<JsonDocument> ReadResponseAsync(HttpContent content, CancellationToken cancellationToken)
    {
        static InvalidDataException TooLarge() =>
            new("A resposta do Ollama excedeu o limite de 256 KiB.");

        if (content.Headers.ContentLength > MaximumResponseBytes)
            throw TooLarge();

        using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (read == 0)
                break;
            if (read > MaximumResponseBytes - buffer.Length)
                throw TooLarge();
            buffer.Write(chunk, 0, read);
        }

        return JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { AllowDuplicateProperties = false });
    }

    private static PetReply ParseReply(JsonElement envelope)
    {
        const string missingContent = "O Ollama retornou uma resposta sem conteúdo de conversa.";
        if (envelope.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException(missingContent);

        if (envelope.TryGetProperty("error", out var error))
        {
            if (error.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(error.GetString()))
                throw new InvalidDataException("O Ollama retornou um campo de erro inválido.");

            throw new InvalidOperationException("O Ollama informou uma falha ao gerar a resposta. Tente novamente.");
        }

        if (envelope.TryGetProperty("done_reason", out var reason))
        {
            if (reason.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("O Ollama retornou um motivo de encerramento inválido.");
            if (reason.ValueEquals("length"))
                throw new InvalidDataException("O Ollama atingiu o limite de tokens da resposta. Envie um pedido mais curto ou divida-o em partes.");
        }

        if (envelope.TryGetProperty("done", out var done))
        {
            if (done.ValueKind == JsonValueKind.False)
                throw new InvalidDataException("O Ollama retornou uma resposta incompleta. Tente novamente.");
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
                throw new InvalidOperationException("O Ollama retornou uma chamada de ferramenta. O Panda aceita apenas conversa e propostas de tarefa.");
        }

        if (!message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String)
            throw new InvalidDataException(missingContent);

        var reply = JsonSerializer.Deserialize<PetReply>(content.GetString()!, ReplyJsonOptions);
        if (reply is null || reply.Action is not ("chat" or "create_task") ||
            string.IsNullOrWhiteSpace(reply.Reply) || reply.Reply.Length > 4000)
            throw new InvalidOperationException("O modelo do Ollama retornou uma resposta inválida.");

        if (reply.Action == "chat" && (reply.Title.Length != 0 || reply.Steps.Length != 0))
            throw new InvalidOperationException("A resposta de conversa do Ollama contém campos de tarefa.");

        if (reply.Action == "create_task" && !PetTaskProposal.CanCreate(reply))
            return new PetReply("chat",
                "Se você queria criar uma tarefa, diga o título e o que deseja registrar. Para ouvir o texto original, use Ler transcrição.",
                "", []);

        return reply;
    }
}
