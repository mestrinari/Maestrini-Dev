using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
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

    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false
    }) { Timeout = Timeout.InfiniteTimeSpan };

    internal static Task<MusicRagReply> AskAsync(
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
        return AskAsync(Client, question, context, cfg, token);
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

        var userPrompt = $"PERGUNTA DO MÚSICO:\n{question.Trim()}\n\nTRECHOS RECUPERADOS DA BASE DE CONHECIMENTO:\n{context.FormattedContext}";
        var payload = new
        {
            model = configuration.Model,
            stream = false,
            think = false,
            options = new { temperature = 0.1 },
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

        using var request = new HttpRequestMessage(HttpMethod.Post, configuration.Endpoint)
        {
            Content = JsonContent.Create(payload)
        };

        return await PetOperationDeadline.RunAsync(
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
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                    throw new InvalidOperationException($"O modelo '{model}' não foi encontrado no Ollama.");
                throw new InvalidOperationException($"O Ollama respondeu com HTTP {(int)response.StatusCode}.");
            }

            if (response.Content.Headers.ContentLength > MaximumResponseBytes)
                throw new InvalidDataException("A resposta RAG do Ollama excedeu 256 KiB.");

            using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            while (true)
            {
                var read = await stream.ReadAsync(chunk, token).ConfigureAwait(false);
                if (read == 0) break;
                if (buffer.Length + read > MaximumResponseBytes)
                    throw new InvalidDataException("A resposta RAG do Ollama excedeu 256 KiB.");
                buffer.Write(chunk, 0, read);
            }

            using var doc = JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
                throw new InvalidOperationException($"O Ollama informou falha: {error.GetString()}");

            if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Resposta do Ollama sem objeto message.");

            if (message.TryGetProperty("tool_calls", out var calls) && calls.ValueKind == JsonValueKind.Array && calls.GetArrayLength() > 0)
                throw new InvalidOperationException("O Ollama retornou uma chamada de ferramenta inesperada.");

            if (!message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("Resposta do Ollama sem conteúdo textual.");

            var parsed = JsonSerializer.Deserialize<MusicRagReply>(content.GetString()!, ReplyJsonOptions);
            if (parsed is null || string.IsNullOrWhiteSpace(parsed.Answer))
                throw new InvalidDataException("O modelo retornou uma resposta RAG vazia ou inválida.");
            if (parsed.Citations.Any(citation => !sourceIds.Contains(citation, StringComparer.Ordinal)))
                throw new InvalidDataException("O modelo citou uma fonte que não foi enviada na consulta RAG.");

            return parsed with { Citations = parsed.Citations.Distinct(StringComparer.Ordinal).ToArray() };
        }
        catch (HttpRequestException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
        {
            throw new InvalidOperationException($"A conexão com o Ollama foi recusada em 127.0.0.1:{request.RequestUri!.Port}.", ex);
        }
    }
}

