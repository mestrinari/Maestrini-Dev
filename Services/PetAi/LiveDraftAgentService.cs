using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MaestriniDev.Services.PetAi.Knowledge;

namespace MaestriniDev.Services.PetAi;

public sealed record LiveDraftTurnResult(
    string AssistantReply,
    IReadOnlyList<DraftPatchOp> AppliedPatches,
    IReadOnlyList<TemplateSlotDefinition> MissingRequiredSlots,
    string RenderedMarkdown,
    IReadOnlyList<PetKnowledgeHit>? RagHits = null,
    string? KnowledgeWarning = null,
    bool UsedStructuredExtraction = false);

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

    private static HttpClient Client => OllamaClient.Shared;

    public static async Task<LiveDraftTurnResult> ProcessTurnAsync(
        LiveDraftSession session,
        string userText,
        PetAiPipelineConfig? pipelineConfig = null,
        CancellationToken cancellationToken = default)
    {
        var computed = await ComputeTurnAsync(session, userText, pipelineConfig, cancellationToken).ConfigureAwait(false);
        ApplyComputedTurn(session, userText, computed);
        return computed with
        {
            MissingRequiredSlots = session.GetMissingRequiredSlots(),
            RenderedMarkdown = session.RenderMarkdown()
        };
    }

    internal static async Task<LiveDraftTurnResult> ComputeTurnAsync(
        LiveDraftSession session,
        string userText,
        PetAiPipelineConfig? pipelineConfig = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var baseConfig = PetChatConfiguration.Read(Environment.GetEnvironmentVariable);
        var pipeline = pipelineConfig ?? PetAiPipelineConfigStore.Load();

        var (ragHits, warning) = await PetKnowledgeStore.RetrieveAsync(userText,
            [PetKnowledgeCollections.Templates, PetKnowledgeCollections.WorkspaceDocs],
            pipeline.AllowKnowledgeFallback, cancellationToken).ConfigureAwait(false);
        await OllamaRuntimeService.EnsureRunningAsync(baseConfig.Port, cancellationToken).ConfigureAwait(false);
        var result = await ComputeTurnAsync(Client, session, userText, baseConfig, pipeline, cancellationToken, ragHits).ConfigureAwait(false);
        return result with { KnowledgeWarning = warning };
    }

    internal static void ApplyComputedTurn(LiveDraftSession session, string userText, LiveDraftTurnResult turn)
    {
        if (turn.UsedStructuredExtraction)
            session.TryExtractStructuredFields(userText?.Trim());
        else if (turn.AppliedPatches.Count > 0)
            session.ApplyPatches(turn.AppliedPatches);
    }

    internal static async Task<LiveDraftTurnResult> ProcessTurnAsync(
        HttpClient client,
        LiveDraftSession session,
        string userText,
        PetChatConfiguration configuration,
        PetAiPipelineConfig pipelineConfig,
        CancellationToken cancellationToken,
        IReadOnlyList<PetKnowledgeHit>? ragHits = null)
    {
        var computed = await ComputeTurnAsync(client, session, userText, configuration, pipelineConfig, cancellationToken, ragHits).ConfigureAwait(false);
        ApplyComputedTurn(session, userText, computed);
        return computed with
        {
            MissingRequiredSlots = session.GetMissingRequiredSlots(),
            RenderedMarkdown = session.RenderMarkdown()
        };
    }

    internal static async Task<LiveDraftTurnResult> ComputeTurnAsync(
        HttpClient client,
        LiveDraftSession session,
        string userText,
        PetChatConfiguration configuration,
        PetAiPipelineConfig pipelineConfig,
        CancellationToken cancellationToken,
        IReadOnlyList<PetKnowledgeHit>? ragHits = null)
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
                ? $"Beleza! Modo {session.Mode} iniciado. {missingInitial[0].QuestionPrompt}"
                : "Rascunho pronto! Diga mais algum detalhe ou 'finaliza' para concluir.";
            return new LiveDraftTurnResult(prompt, Array.Empty<DraftPatchOp>(), missingInitial, session.RenderMarkdown());
        }

        // Snapshot state on the caller thread so background execution never mutates the live UI session.
        var probeSession = CloneSnapshotSession(session);
        var extractedCount = probeSession.TryExtractStructuredFields(trimmed);
        if (extractedCount > 0)
        {
            var missingAfter = probeSession.GetMissingRequiredSlots();
            var replyMsg = missingAfter.Count > 0
                ? $"Preenchi {extractedCount} campo(s) diretamente do texto! {missingAfter[0].QuestionPrompt}"
                : $"Show! Preenchi todos os {extractedCount} campos automaticamente. Clique em 'Juntar Tudo', 'Abrir na Lista de Tarefas' ou 'Abrir no Editor'.";
            return new LiveDraftTurnResult(replyMsg, Array.Empty<DraftPatchOp>(), missingAfter, probeSession.RenderMarkdown(), ragHits,
                UsedStructuredExtraction: true);
        }

        var model = !string.IsNullOrWhiteSpace(pipelineConfig.PrimaryModel)
            ? pipelineConfig.PrimaryModel.Trim()
            : configuration.Model;

        var keepAlive = string.IsNullOrWhiteSpace(pipelineConfig.KeepAlive) ? "10m" : pipelineConfig.KeepAlive.Trim();

        var allowedFieldsList = string.Join(", ", probeSession.ActiveSlots.Select(s => s.Key));
        var stateJson = probeSession.ToStateJson();
        var systemPrompt = $"""
            Você é o assistente Panda Metaleiro preenchendo e atualizando um Campo Vivo ({probeSession.Mode}) em português brasileiro.
            Regras obrigatórias:
            1. NÃO reescreva campos já preenchidos a menos que o usuário peça explicitamente para mudar ou corrigir.
            2. Gere apenas operações incrementais ("patches") para atualizar o estado atual:
               - op: "set_field" | "append_field" | "add_item" | "replace_item" | "remove_item" | "add_note"
               - Chaves permitidas em "field": {allowedFieldsList}.
               - Para "add_item", "replace_item", "remove_item", "add_note", preencha "value" (e "index" base-0 quando aplicável) e deixe "field" vazio "".
            3. Em "assistant_reply", responda de forma curta confirmando o que foi atualizado; NUNCA pergunte um campo que já esteja preenchido em "fields".
            4. Retorne JSON estrito no formato especificado.
            """;

        var ragSection = ragHits is { Count: > 0 }
            ? "\n\nContexto recuperado (RAG):\n" + string.Join("\n", ragHits.Select(h =>
                $"- [{h.Chunk.Collection} | {h.Chunk.SourceName} | {h.Chunk.SectionTitle}]: {h.Chunk.Text}"))
            : string.Empty;

        var userPayload = $"Estado atual do Campo Vivo:\n{stateJson}{ragSection}\n\nNova fala do usuário:\n{trimmed}";

        var payload = new
        {
            model,
            stream = true,
            logprobs = true,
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

        using var request = OllamaClient.Post(configuration.Endpoint, model, payload);

        return await OllamaClient.RunAsync(client, request, "liveDraft",
            token => SendAsync(client, request, model, probeSession, ragHits ?? Array.Empty<PetKnowledgeHit>(), token),
            configuration.Timeout,
            "A atualização do Campo Vivo no Ollama excedeu o tempo limite.",
            cancellationToken).ConfigureAwait(false);
    }

    private static LiveDraftSession CloneSnapshotSession(LiveDraftSession source)
    {
        var copy = new LiveDraftSession();
        if (source.ActiveRule is not null)
            copy.StartFromRule(source.ActiveRule);
        else if (source.Mode == LiveDraftMode.Task)
            copy.StartTaskTemplate();
        else if (source.Mode == LiveDraftMode.FreeText)
            copy.StartTextTemplate();
        else
            copy.StartTicketTemplate();

        foreach (var (key, value) in source.Fields)
            copy.Fields[key] = value;
        foreach (var item in source.Items)
            copy.Items.Add(item);
        foreach (var note in source.Notes)
            copy.Notes.Add(note);
        return copy;
    }

    private static async Task<LiveDraftTurnResult> SendAsync(
        HttpClient client,
        HttpRequestMessage request,
        string model,
        LiveDraftSession snapshotSession,
        IReadOnlyList<PetKnowledgeHit> ragHits,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await OllamaClient.SendAsync(client, request, cancellationToken)
                .ConfigureAwait(false);

            await OllamaClient.EnsureSuccessAsync(response, model, MaximumResponseBytes, "atualização do Campo Vivo", cancellationToken)
                .ConfigureAwait(false);

            using var envelope = await OllamaClient.ReadJsonAsync(response.Content, MaximumResponseBytes,
                "A resposta do Ollama excedeu o limite permitido.", cancellationToken).ConfigureAwait(false);
            var contentJson = OllamaClient.ChatContent(envelope.RootElement, "Resposta sem conteúdo do agente de Campo Vivo.",
                "O Ollama informou uma falha ao gerar a resposta. Tente novamente.");
            var dto = JsonSerializer.Deserialize<AgentJsonDto>(contentJson, ReplyJsonOptions)
                ?? throw new InvalidDataException("JSON inválido retornado pelo agente de Campo Vivo.");

            var patches = dto.Patches?.Select(p => new DraftPatchOp(p.Op, p.Field, p.Value, p.Index)).ToArray() ?? [];
            cancellationToken.ThrowIfCancellationRequested();
            snapshotSession.ApplyPatches(patches);

            var missing = snapshotSession.GetMissingRequiredSlots();
            var reply = dto.AssistantReply?.Trim() ?? string.Empty;
            if (missing.Count > 0 && patches.Length > 0)
            {
                var nextQuestion = missing[0].QuestionPrompt;
                if (!reply.Contains(nextQuestion, StringComparison.OrdinalIgnoreCase))
                    reply = string.IsNullOrEmpty(reply) ? nextQuestion : $"{reply} {nextQuestion}";
            }
            else if (missing.Count == 0 && string.IsNullOrEmpty(reply))
            {
                reply = "Todos os campos obrigatórios foram preenchidos! Clique em 'Juntar Tudo' ou diga 'finaliza'.";
            }

            return new LiveDraftTurnResult(reply, patches, missing, snapshotSession.RenderMarkdown(), ragHits);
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
