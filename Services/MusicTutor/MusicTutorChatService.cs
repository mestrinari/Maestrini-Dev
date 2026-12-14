using System;
using System.IO;
using System.Net;
using System.Net.Http;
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

    private static HttpClient Client => OllamaClient.Shared;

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

        var keepAlive = Environment.GetEnvironmentVariable("MAESTRINI_OLLAMA_KEEP_ALIVE");
        if (string.IsNullOrWhiteSpace(keepAlive)) keepAlive = "5m";

        var payload = new
        {
            model = configuration.Model,
            stream = false,
            think = false,
            keep_alive = keepAlive,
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

        using var request = OllamaClient.Post(configuration.Endpoint, configuration.Model, payload);

        return await OllamaClient.RunAsync(client, request, "musicTutor",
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
            using var response = await OllamaClient.SendAsync(client, request, cancellationToken)
                .ConfigureAwait(false);
            receivedHeaders = true;
            cancellationToken.ThrowIfCancellationRequested();

            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.ServiceUnavailable)
                {
                    var message = await OllamaClient.ReadErrorAsync(response.Content, MaximumResponseBytes, cancellationToken).ConfigureAwait(false);
                    if (response.StatusCode == HttpStatusCode.NotFound && OllamaClient.IsMissingModel(message, model))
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

    private static Task<JsonDocument> ReadResponseAsync(HttpContent content, CancellationToken cancellationToken) =>
        OllamaClient.ReadJsonAsync(content, MaximumResponseBytes, "A resposta do Ollama excedeu o limite de 256 KiB.", cancellationToken);

    private static MusicTutorFeedback ParseFeedback(JsonElement envelope)
    {
        var content = OllamaClient.ChatContent(envelope, "O Ollama retornou uma resposta sem conteúdo do tutor.",
            "O Ollama informou uma falha ao gerar o feedback musical.");

        var feedback = JsonSerializer.Deserialize<MusicTutorFeedback>(content, ReplyJsonOptions);
        if (feedback is null ||
            string.IsNullOrWhiteSpace(feedback.Summary) ||
            string.IsNullOrWhiteSpace(feedback.ShortPandaSpeech))
            throw new InvalidOperationException("O modelo do Ollama retornou um feedback musical inválido.");

        return feedback;
    }
}

