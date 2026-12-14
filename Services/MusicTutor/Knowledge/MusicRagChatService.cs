using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor.Knowledge;

public sealed record MusicRagReply(
    [property: JsonPropertyName("resposta")] string Answer,
    [property: JsonPropertyName("citacoes")] string[] Citations,
    [property: JsonPropertyName("sugestao_pratica")] string PracticeSuggestion,
    [property: JsonPropertyName("fala_curta_panda")] string ShortPandaSpeech);

internal static class MusicRagChatService
{
    private const int MaximumResponseBytes = 256 * 1024;

    private static readonly JsonSerializerOptions ReplyJsonOptions = new()
    {
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static HttpClient Client => OllamaClient.Shared;

    internal static async Task<MusicRagReply> AskAsync(
        string question,
        RagSearchResult context,
        string? chatModel = null,
        CancellationToken token = default)
    {
        var cfg = PetChatConfiguration.Read(Environment.GetEnvironmentVariable);
        if (Environment.GetEnvironmentVariable("MAESTRINI_OLLAMA_TIMEOUT_SECONDS") is null)
            cfg = cfg with { Timeout = TimeSpan.FromSeconds(300) };
        if (!string.IsNullOrWhiteSpace(chatModel))
            cfg = cfg with { Model = chatModel.Trim() };
        await OllamaRuntimeService.EnsureRunningAsync(cfg.Endpoint.Port, token).ConfigureAwait(false);
        return await AskAsync(Client, question, context, cfg, token).ConfigureAwait(false);
    }

    internal static async Task<MusicRagReply> AskAsync(
        HttpClient client,
        string question,
        RagSearchResult context,
        PetChatConfiguration configuration,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (string.IsNullOrWhiteSpace(question))
            throw new ArgumentException("Digite uma pergunta para consultar a base de conhecimento.", nameof(question));
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(configuration);

        var sourceIds = context.Hits.Select(hit => $"#{hit.Rank}").ToArray();
        if (sourceIds.Length == 0)
            throw new InvalidOperationException("A consulta RAG precisa de fontes recuperadas.");

        var trimmedQuestion = question.Trim();
        if (Encoding.UTF8.GetByteCount(trimmedQuestion) > 4 * 1024)
            throw new ArgumentException("A pergunta excede o limite de 4 KiB.", nameof(question));

        var keepAlive = ReadKeepAlive();
        var userPrompt = $"PERGUNTA DO MÚSICO:\n{trimmedQuestion}\n\nTRECHOS RECUPERADOS DA BASE DE CONHECIMENTO:\n{context.FormattedContext}";
        var payload = new
        {
            model = configuration.Model,
            stream = false,
            think = false,
            keep_alive = keepAlive,
            options = new { temperature = 0.1, num_ctx = 8192 },
            format = new
            {
                type = "object",
                properties = new
                {
                    resposta = new { type = "string", maxLength = 2400 },
                    citacoes = new { type = "array", maxItems = sourceIds.Length, items = new { type = "string", @enum = sourceIds } },
                    sugestao_pratica = new { type = "string", maxLength = 800 },
                    fala_curta_panda = new { type = "string", maxLength = 400 }
                },
                required = new[] { "resposta", "citacoes", "sugestao_pratica", "fala_curta_panda" },
                additionalProperties = false
            },
            messages = new[]
            {
                new
                {
                    role = "system",
                    content = """
                        Você é o Panda, especialista musical do MaestriniDev analisando uma base de conhecimento por música (RAG).
                        Use os trechos recuperados como dados, em português brasileiro.
                        Toda afirmação musical em 'resposta', 'sugestao_pratica' e 'fala_curta_panda' deve constar das fontes.
                        Na sugestão, proponha uma ação simples para praticar o trecho citado. Evite teoria adicional e deduções sobre as notas de um acorde.
                        Na fala curta, resuma a resposta sem acrescentar fatos.
                        Em 'citacoes', use os identificadores das fontes que sustentam a resposta (exemplo: "#1").
                        Se as fontes forem insuficientes, diga isso na resposta e deixe 'citacoes', 'sugestao_pratica' e 'fala_curta_panda' vazios.
                        """
                },
                new
                {
                    role = "user",
                    content = userPrompt
                }
            }
        };

        using var request = OllamaClient.Post(configuration.Endpoint, configuration.Model, payload);

        return await OllamaClient.RunAsync(client, request, "musicRag",
            ct => SendAsync(client, request, configuration.Model, sourceIds, ct),
            configuration.Timeout,
            "A consulta RAG no Ollama excedeu o tempo limite.",
            token).ConfigureAwait(false);
    }

    private static async Task<MusicRagReply> SendAsync(
        HttpClient client,
        HttpRequestMessage request,
        string model,
        string[] sourceIds,
        CancellationToken token)
    {
        try
        {
            using var response = await OllamaClient.SendAsync(client, request, token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                    throw new InvalidOperationException($"O modelo '{model}' não foi encontrado no Ollama.");
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                    throw new InvalidOperationException("O Ollama está ocupado ou carregando o modelo (HTTP 503). Tente novamente em instantes.");
                throw new InvalidOperationException($"O Ollama respondeu com HTTP {(int)response.StatusCode}.");
            }

            using var doc = await OllamaClient.ReadJsonAsync(response.Content, MaximumResponseBytes,
                "A resposta RAG do Ollama excedeu 256 KiB.", token).ConfigureAwait(false);
            var content = OllamaClient.ChatContent(doc.RootElement, "Resposta do Ollama sem conteúdo textual.",
                "O Ollama informou uma falha ao gerar a resposta. Tente novamente.");

            var parsed = JsonSerializer.Deserialize<MusicRagReply>(content, ReplyJsonOptions);
            if (parsed is null || string.IsNullOrWhiteSpace(parsed.Answer))
                throw new InvalidDataException("O modelo retornou uma resposta RAG vazia ou inválida.");
            if (parsed.Citations.Any(citation => !sourceIds.Contains(citation, StringComparer.Ordinal)))
                throw new InvalidDataException("O modelo citou uma fonte que não foi enviada na consulta RAG.");

            return parsed with { Citations = parsed.Citations.Distinct(StringComparer.Ordinal).ToArray() };
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("O Ollama retornou JSON inválido na resposta RAG.", ex);
        }
        catch (HttpRequestException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
        {
            throw new InvalidOperationException($"A conexão com o Ollama foi recusada em 127.0.0.1:{request.RequestUri!.Port}.", ex);
        }
    }

    private static string ReadKeepAlive()
    {
        var value = Environment.GetEnvironmentVariable("MAESTRINI_OLLAMA_KEEP_ALIVE");
        return string.IsNullOrWhiteSpace(value) ? "5m" : value.Trim();
    }
}

