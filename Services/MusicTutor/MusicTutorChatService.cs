using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor;

/// <summary>
/// Envia o resumo estruturado da sessão musical para o Ollama local e valida a resposta pedagógica em JSON.
/// </summary>
public static class MusicTutorChatService
{
    private const int MaximumInputBytes = 8 * 1024;
    internal const int MaximumResponseBytes = 256 * 1024;

    private static readonly JsonSerializerOptions PayloadJsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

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

    public static async Task<MusicTutorFeedback> AskAsync(
        MusicTutorSessionPayload session,
        CancellationToken cancellationToken = default)
    {
        var cfg = PetChatConfiguration.Read(Environment.GetEnvironmentVariable);
        if (Environment.GetEnvironmentVariable("MAESTRINI_OLLAMA_TIMEOUT_SECONDS") is null)
            cfg = cfg with { Timeout = TimeSpan.FromSeconds(300) };

        await OllamaRuntimeService.EnsureRunningAsync(cfg.Endpoint.Port, cancellationToken).ConfigureAwait(false);
        return await AskAsync(Client, session, cfg, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<MusicTutorFeedback> AskAsync(
        HttpClient client,
        MusicTutorSessionPayload session,
        PetChatConfiguration configuration,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(configuration);

        var sessionJson = JsonSerializer.Serialize(session, PayloadJsonOptions);
        if (Encoding.UTF8.GetByteCount(sessionJson) > MaximumInputBytes)
            throw new InvalidOperationException(
                $"O resumo musical enviado ao Ollama excede {MaximumInputBytes / 1024} KiB em UTF-8.");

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
                    resumo = new { type = "string", maxLength = 600 },
                    dicas_afinacao = new { type = "array", maxItems = 8, items = new { type = "string", maxLength = 240 } },
                    analise_harmonica = new { type = "string", maxLength = 1200 },
                    exercicio_sugerido = new { type = "string", maxLength = 800 },
                    fala_curta_panda = new { type = "string", maxLength = 400 }
                },
                required = new[] { "resumo", "dicas_afinacao", "analise_harmonica", "exercicio_sugerido", "fala_curta_panda" },
                additionalProperties = false
            },
            messages = new[]
            {
                new
                {
                    role = "system",
                    content = """
                        Você é o Panda Metaleiro atuando como tutor de violão do MaestriniDev. Responda em português brasileiro,
                        de forma objetiva, musical e encorajadora.
                        Use exatamente os valores numéricos, status e acao_mecanica já calculados no JSON (nunca inverta
                        apertar_tarraxa vs afrouxar_tarraxa e nunca invente notas ou acordes que não estejam no JSON).
                        Preencha:
                        - resumo: síntese direta do que foi analisado;
                        - dicas_afinacao: lista curta com os ajustes necessários por corda (vazia se tudo ok);
                        - analise_harmonica: comentário sobre os acordes, tonalidade e funções harmônicas detectadas;
                        - exercicio_sugerido: 1 exercício prático curto focado nas transições ou afinação observadas;
                        - fala_curta_panda: frase natural de até 2 sentenças para o Panda falar em voz alta.
                        """
                },
                new
                {
                    role = "user",
                    content = sessionJson
                }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, configuration.Endpoint)
        {
            Content = JsonContent.Create(payload)
        };

        return await PetOperationDeadline.RunAsync(
            token => SendAsync(client, request, configuration.Model, token),
            configuration.Timeout,
            "A consulta ao tutor musical no Ollama excedeu o tempo limite.",
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<MusicTutorFeedback> SendAsync(
        HttpClient client,
        HttpRequestMessage request,
        string model,
        CancellationToken cancellationToken)
    {
        const string interrupted = "A conexão com o Ollama foi interrompida durante a resposta do tutor.";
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
            return ParseFeedback(envelope.RootElement);
        }
        catch (HttpRequestException error)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (receivedHeaders || error.HttpRequestError == HttpRequestError.ResponseEnded ||
                error.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset or SocketError.ConnectionAborted })
                throw new InvalidOperationException(interrupted, error);
            if (error.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
                throw new InvalidOperationException(
                    $"A conexão com o Ollama foi recusada em 127.0.0.1:{request.RequestUri!.Port}. Confira se ele está em execução e verifique MAESTRINI_OLLAMA_PORT.",
                    error);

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
            throw new InvalidDataException("O Ollama retornou JSON inválido ou fora do formato esperado para o tutor.", error);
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

    private static MusicTutorFeedback ParseFeedback(JsonElement envelope)
    {
        const string missingContent = "O Ollama retornou uma resposta sem conteúdo do tutor.";
        if (envelope.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException(missingContent);

        if (envelope.TryGetProperty("error", out var error))
        {
            if (error.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(error.GetString()))
                throw new InvalidDataException("O Ollama retornou um campo de erro inválido.");

            throw new InvalidOperationException("O Ollama informou uma falha ao gerar o feedback musical.");
        }

        if (envelope.TryGetProperty("done_reason", out var reason))
        {
            if (reason.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("O Ollama retornou um motivo de encerramento inválido.");
            if (reason.ValueEquals("length"))
                throw new InvalidDataException("O Ollama atingiu o limite de tokens da resposta.");
        }

        if (envelope.TryGetProperty("done", out var done))
        {
            if (done.ValueKind == JsonValueKind.False)
                throw new InvalidDataException("O Ollama retornou uma resposta incompleta.");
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
                throw new InvalidOperationException("O Ollama retornou uma chamada de ferramenta inesperada.");
        }

        if (!message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String)
            throw new InvalidDataException(missingContent);

        var feedback = JsonSerializer.Deserialize<MusicTutorFeedback>(content.GetString()!, ReplyJsonOptions);
        if (feedback is null ||
            string.IsNullOrWhiteSpace(feedback.Summary) ||
            string.IsNullOrWhiteSpace(feedback.ShortPandaSpeech))
            throw new InvalidOperationException("O modelo do Ollama retornou um feedback musical inválido.");

        return feedback;
    }
}

