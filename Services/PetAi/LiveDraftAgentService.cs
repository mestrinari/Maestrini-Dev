using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace MaestriniDev.Services.PetAi;

public sealed record LiveDraftTurnResult(
    string AssistantReply,
    IReadOnlyList<DraftPatchOp> AppliedPatches,
    IReadOnlyList<TemplateSlotDefinition> MissingRequiredSlots,
    string RenderedMarkdown);

internal static class LiveDraftAgentService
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

    public static async Task<LiveDraftTurnResult> ProcessTurnAsync(
        LiveDraftSession session,
        string userText,
        PetAiPipelineConfig? pipelineConfig = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var baseConfig = PetChatConfiguration.Read(Environment.GetEnvironmentVariable);
        var pipeline = pipelineConfig ?? PetAiPipelineConfigStore.Load();

        await OllamaRuntimeService.EnsureRunningAsync(baseConfig.Port, cancellationToken).ConfigureAwait(false);
        return await ProcessTurnAsync(Client, session, userText, baseConfig, pipeline, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<LiveDraftTurnResult> ProcessTurnAsync(
        HttpClient client,
        LiveDraftSession session,
        string userText,
        PetChatConfiguration configuration,
        PetAiPipelineConfig pipelineConfig,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(pipelineConfig);

        var trimmed = userText?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            var missingInitial = session.GetMissingRequiredSlots();
            var prompt = missingInitial.Count > 0
                ? $"Beleza! Comecei o chamado. {missingInitial[0].QuestionPrompt}"
                : "Chamado pronto! Diga mais algum detalhe ou 'finaliza' para concluir.";
            return new LiveDraftTurnResult(prompt, Array.Empty<DraftPatchOp>(), missingInitial, session.RenderMarkdown());
        }

        var model = !string.IsNullOrWhiteSpace(pipelineConfig.PrimaryModel)
            ? pipelineConfig.PrimaryModel.Trim()
            : configuration.Model;

        var keepAlive = string.IsNullOrWhiteSpace(pipelineConfig.KeepAlive) ? "10m" : pipelineConfig.KeepAlive.Trim();

        var systemPrompt = """
            Você é o assistente Panda Metaleiro preenchendo e atualizando um Campo Vivo de chamado técnico / prompt em português brasileiro.
            Regras obrigatórias:
            1. NÃO reescreva campos já preenchidos a menos que o usuário peça explicitamente para mudar ou corrigir.
            2. Gere apenas operações incrementais ("patches") para atualizar o estado atual:
               - op: "set_field" | "append_field" | "add_item" | "replace_item" | "remove_item" | "add_note"
               - Chaves permitidas em "field": titulo, sistema_modulo, problema_objetivo, comportamento_esperado, passos_reproducao, urgencia.
               - Para "add_item", "replace_item", "remove_item", "add_note", preencha "value" (e "index" base-0 quando aplicável) e deixe "field" vazio "".
            3. Em "assistant_reply", responda de forma curta e objetiva confirmando o que foi atualizado; se ainda faltar algum campo obrigatório listado em missingRequiredSlots, faça a pergunta do próximo campo faltante.
            4. Retorne JSON estrito no formato especificado.
            """;

        var userPayload = $"Estado atual do Campo Vivo:\n{session.ToStateJson()}\n\nNova fala do usuário:\n{trimmed}";

        var payload = new
        {
            model,
            stream = false,
            think = false,
            keep_alive = keepAlive,
            options = new { temperature = 0.1 },
            format = new
            {
                type = "object",
                additionalProperties = false,
                required = new[] { "patches", "assistant_reply" },
                properties = new
                {
                    patches = new
                    {
                        type = "array",
                        items = new
                        {
                            type = "object",
                            additionalProperties = false,
                            required = new[] { "op", "field", "value" },
                            properties = new
                            {
                                op = new { type = "string", @enum = new[] { "set_field", "append_field", "add_item", "replace_item", "remove_item", "add_note" } },
                                field = new { type = "string" },
                                value = new { type = "string" },
                                index = new { type = new[] { "integer", "null" } }
                            }
                        }
                    },
                    assistant_reply = new { type = "string" }
                }
            },
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPayload }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, configuration.Endpoint)
        {
            Content = JsonContent.Create(payload)
        };

        return await PetOperationDeadline.RunAsync(
            token => SendAsync(client, request, session, token),
            configuration.Timeout,
            "A atualização do Campo Vivo no Ollama excedeu o tempo limite.",
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<LiveDraftTurnResult> SendAsync(
        HttpClient client,
        HttpRequestMessage request,
        LiveDraftSession session,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"O Ollama respondeu com HTTP {(int)response.StatusCode} ao atualizar o Campo Vivo.");

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var limited = new MemoryStream();
            var buffer = new byte[8192];
            int total = 0;
            while (true)
            {
                var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    break;
                total += read;
                if (total > MaximumResponseBytes)
                    throw new InvalidOperationException("A resposta do Campo Vivo excedeu o limite permitido.");
                limited.Write(buffer, 0, read);
            }

            limited.Position = 0;
            using var envelope = await JsonDocument.ParseAsync(limited, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = envelope.RootElement;

            if (root.TryGetProperty("error", out var errProp) && errProp.ValueKind == JsonValueKind.String)
                throw new InvalidOperationException("Erro do Ollama: " + errProp.GetString());

            if (!root.TryGetProperty("message", out var msgProp) ||
                !msgProp.TryGetProperty("content", out var contentProp) ||
                contentProp.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException("Resposta sem conteúdo do agente de Campo Vivo.");
            }

            var contentJson = contentProp.GetString() ?? string.Empty;
            var dto = JsonSerializer.Deserialize<AgentJsonDto>(contentJson, ReplyJsonOptions)
                ?? throw new InvalidDataException("JSON inválido retornado pelo agente de Campo Vivo.");

            var patches = dto.Patches?.Select(p => new DraftPatchOp(p.Op, p.Field, p.Value, p.Index)).ToArray() ?? [];
            session.ApplyPatches(patches);

            var missing = session.GetMissingRequiredSlots();
            var reply = dto.AssistantReply?.Trim() ?? string.Empty;
            if (missing.Count > 0 && !reply.Contains('?', StringComparison.Ordinal))
            {
                var question = missing[0].QuestionPrompt;
                reply = string.IsNullOrEmpty(reply) ? question : $"{reply} {question}";
            }
            else if (missing.Count == 0 && string.IsNullOrEmpty(reply))
            {
                reply = "Todos os campos obrigatórios foram preenchidos! Diga mais algum detalhe ou 'finaliza' para concluir.";
            }

            return new LiveDraftTurnResult(reply, patches, missing, session.RenderMarkdown());
        }
        catch (HttpRequestException error) when (error.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
        {
            throw new InvalidOperationException(
                $"A conexão com o Ollama foi recusada em 127.0.0.1:{request.RequestUri!.Port}.", error);
        }
    }

    private sealed record PatchDto(
        [property: JsonPropertyName("op")] string Op,
        [property: JsonPropertyName("field")] string? Field = null,
        [property: JsonPropertyName("value")] string? Value = null,
        [property: JsonPropertyName("index")] int? Index = null);

    private sealed record AgentJsonDto(
        [property: JsonPropertyName("patches")] PatchDto[]? Patches,
        [property: JsonPropertyName("assistant_reply")] string AssistantReply);
}
