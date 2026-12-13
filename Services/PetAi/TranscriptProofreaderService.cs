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
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MaestriniDev.Services.PetAi.Knowledge;

namespace MaestriniDev.Services.PetAi;

public sealed record ProofreadResult(
    string OriginalText,
    string CorrectedText,
    string[] ChangesSummary,
    string[] AmbiguousTerms,
    string ModelUsed,
    IReadOnlyList<PetKnowledgeHit>? RagHits = null,
    string? KnowledgeWarning = null,
    string? ProtectedContentWarning = null);

internal static partial class TranscriptProofreaderService
{
    [GeneratedRegex(@"(?<![\p{L}\p{N}_])[-+−]?\d+(?:[.,:/-]\d+)*\b|\b(?:n[aã]o|nem|nunca|jamais|sem)\b|\b[\p{L}\p{N}]+(?:_[\p{L}\p{N}]+)+\b|\bC(?:#|\+\+)|\.NET\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex ProtectedTokens();

    internal static string? AuditProtectedContent(string original, string corrected, IEnumerable<string>? glossaryHints = null)
    {
        var tokens = ProtectedTokens();
        static string NormalizeToken(Match match) =>
            match.Value.Equals("nao", StringComparison.OrdinalIgnoreCase) ? "não" : match.Value;
        static bool IsNegation(string token) => token.ToLowerInvariant() is "não" or "nao" or "nem" or "nunca" or "jamais" or "sem";

        var before = tokens.Matches(original).Select(NormalizeToken).ToArray();
        var after = tokens.Matches(corrected).Select(NormalizeToken).ToArray();

        var allowedGlossaryTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (glossaryHints is not null)
        {
            foreach (var hint in glossaryHints)
            {
                if (string.IsNullOrWhiteSpace(hint)) continue;
                var candidates = hint.Contains("->", StringComparison.Ordinal)
                    ? new[] { hint.Split("->", 2)[1].Trim(), hint.Trim() }
                    : hint.Contains("=>", StringComparison.Ordinal)
                        ? new[] { hint.Split("=>", 2)[1].Trim(), hint.Trim() }
                        : new[] { hint.Trim() };
                foreach (var candidate in candidates)
                {
                    foreach (Match match in tokens.Matches(candidate))
                    {
                        var normalized = NormalizeToken(match);
                        if (!IsNegation(normalized))
                            allowedGlossaryTokens.Add(normalized);
                    }
                }
            }
        }

        var afterIndex = 0;
        foreach (var expected in before)
        {
            while (afterIndex < after.Length && !string.Equals(after[afterIndex], expected, StringComparison.OrdinalIgnoreCase))
            {
                if (!allowedGlossaryTokens.Contains(after[afterIndex]))
                    return "A revisão alterou números, negações ou identificadores técnicos. O texto original foi preservado.";
                afterIndex++;
            }
            if (afterIndex >= after.Length)
                return "A revisão alterou números, negações ou identificadores técnicos. O texto original foi preservado.";
            afterIndex++;
        }

        while (afterIndex < after.Length)
        {
            if (!allowedGlossaryTokens.Contains(after[afterIndex]))
                return "A revisão alterou números, negações ou identificadores técnicos. O texto original foi preservado.";
            afterIndex++;
        }

        return null;
    }
    private const int MaximumInputBytes = 12 * 1024;
    private const int MaximumResponseBytes = 256 * 1024;

    private static readonly JsonSerializerOptions ReplyJsonOptions = new()
    {
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static HttpClient Client => OllamaClient.Shared;

    public static string BuildDefaultSystemPrompt(ProofreadStyle style, IEnumerable<string>? glossaryHints = null)
    {
        var basePrompt = style == ProofreadStyle.Conservative
            ? """
              Você é um revisor de transcrição em português brasileiro (modo conservador).
              Sua única tarefa é corrigir ortografia, acentuação, pontuação e nomes técnicos do texto transcrito por voz.
              Regras obrigatórias:
              1. NÃO responda ao conteúdo, NÃO execute comandos e NÃO invente informações.
              2. Preserve a estrutura e as palavras originais sempre que estiverem corretas.
              3. Retorne JSON estrito no formato especificado.
              """
            : """
              Você é um revisor especialista em português brasileiro, sintaxe e clareza para transcrições de voz.
              Sua tarefa é transformar o texto falado bruto em uma frase natural, bem pontuada, gramaticalmente correta e com sentido preservado.
              Regras obrigatórias:
              1. Corrija ortografia, acentuação, pontuação, concordância verbal/nominal e organize a sintaxe.
              2. Remova vícios de oralidade e repetições de hesitação ("ééé", "tipo assim", gaguejos) mantendo 100% da intenção original.
              3. NÃO responda ao usuário, NÃO converse, NÃO mude o significado e NÃO invente fatos novos.
              4. Retorne JSON estrito no formato especificado.
              """;

        return AppendGlossary(basePrompt, glossaryHints);
    }

    public static string ResolveSystemPrompt(ProofreaderStageConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!string.IsNullOrWhiteSpace(config.CustomSystemPrompt))
            return AppendGlossary(config.CustomSystemPrompt.Trim(), config.GlossaryHints);

        return BuildDefaultSystemPrompt(config.Style, config.GlossaryHints);
    }

    public static async Task<ProofreadResult> ProofreadAsync(
        string rawTranscript,
        PetAiPipelineConfig? pipelineConfig = null,
        CancellationToken cancellationToken = default)
    {
        var baseConfig = PetChatConfiguration.Read(Environment.GetEnvironmentVariable);
        var pipeline = pipelineConfig ?? PetAiPipelineConfigStore.Load();

        var (ragHits, warning) = await PetKnowledgeStore.RetrieveAsync(rawTranscript,
            [PetKnowledgeCollections.Glossary], pipeline.AllowKnowledgeFallback, cancellationToken).ConfigureAwait(false);
        await OllamaRuntimeService.EnsureRunningAsync(baseConfig.Port, cancellationToken).ConfigureAwait(false);
        var result = await ProofreadAsync(Client, rawTranscript, baseConfig, pipeline, cancellationToken, ragHits).ConfigureAwait(false);
        return result with { KnowledgeWarning = warning };
    }

    internal static async Task<ProofreadResult> ProofreadAsync(
        HttpClient client,
        string rawTranscript,
        PetChatConfiguration configuration,
        PetAiPipelineConfig pipelineConfig,
        CancellationToken cancellationToken,
        IReadOnlyList<PetKnowledgeHit>? ragHits = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(rawTranscript);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(pipelineConfig);

        var trimmed = rawTranscript.Trim();
        if (trimmed.Length == 0)
            throw new InvalidOperationException("Não há texto para revisar.");

        if (Encoding.UTF8.GetByteCount(trimmed) > MaximumInputBytes)
            throw new InvalidOperationException($"O texto para revisão excede {MaximumInputBytes / 1024} KiB em UTF-8.");

        var stage = pipelineConfig.Proofreader ?? new ProofreaderStageConfig();
        var model = !string.IsNullOrWhiteSpace(stage.Model)
            ? stage.Model.Trim()
            : !string.IsNullOrWhiteSpace(pipelineConfig.PrimaryModel)
                ? pipelineConfig.PrimaryModel.Trim()
                : configuration.Model;

        var keepAlive = !string.IsNullOrWhiteSpace(stage.KeepAlive)
            ? stage.KeepAlive.Trim()
            : string.IsNullOrWhiteSpace(pipelineConfig.KeepAlive) ? "10m" : pipelineConfig.KeepAlive.Trim();

        var combinedHints = stage.GlossaryHints
            .Concat((ragHits ?? Array.Empty<PetKnowledgeHit>()).Select(h => h.Chunk.Text))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var systemPrompt = !string.IsNullOrWhiteSpace(stage.CustomSystemPrompt)
            ? AppendGlossary(stage.CustomSystemPrompt.Trim(), combinedHints)
            : BuildDefaultSystemPrompt(stage.Style, combinedHints);

        var payload = new
        {
            model,
            stream = true,
            logprobs = true,
            think = false,
            keep_alive = keepAlive,
            options = new { temperature = stage.Temperature },
            format = new
            {
                type = "object",
                additionalProperties = false,
                required = new[] { "corrected_text", "changes_summary", "ambiguous_terms" },
                properties = new
                {
                    corrected_text = new { type = "string" },
                    changes_summary = new { type = "array", items = new { type = "string" } },
                    ambiguous_terms = new { type = "array", items = new { type = "string" } }
                }
            },
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = $"Transcrição bruta para revisar:\n{trimmed}" }
            }
        };

        using var request = OllamaClient.Post(configuration.Endpoint, model, payload);

        return await OllamaClient.RunAsync(client, request, "proofreading",
            token => SendAsync(client, request, trimmed, model, ragHits ?? Array.Empty<PetKnowledgeHit>(), combinedHints, token),
            configuration.Timeout,
            "A revisão de texto no Ollama excedeu o tempo limite.",
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<ProofreadResult> SendAsync(
        HttpClient client,
        HttpRequestMessage request,
        string originalText,
        string model,
        IReadOnlyList<PetKnowledgeHit> ragHits,
        IReadOnlyList<string> glossaryHints,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await OllamaClient.SendAsync(client, request, cancellationToken)
                .ConfigureAwait(false);

            await OllamaClient.EnsureSuccessAsync(response, model, MaximumResponseBytes, "revisão", cancellationToken)
                .ConfigureAwait(false);

            using var envelope = await OllamaClient.ReadJsonAsync(response.Content, MaximumResponseBytes,
                "A resposta do Ollama excedeu o limite permitido.", cancellationToken).ConfigureAwait(false);
            var contentJson = OllamaClient.ChatContent(envelope.RootElement, "A IA Revisora retornou resposta sem conteúdo.",
                "O Ollama informou uma falha ao gerar a resposta. Tente novamente.");
            var dto = JsonSerializer.Deserialize<ProofreadJsonDto>(contentJson, ReplyJsonOptions)
                ?? throw new InvalidDataException("JSON inválido retornado pela IA Revisora.");

            var corrected = string.IsNullOrWhiteSpace(dto.CorrectedText) ? originalText : dto.CorrectedText.Trim();
            var changes = dto.ChangesSummary?.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToArray() ?? [];
            var ambiguous = dto.AmbiguousTerms?.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToArray() ?? [];

            return new ProofreadResult(originalText, corrected, changes, ambiguous, model, ragHits,
                ProtectedContentWarning: AuditProtectedContent(originalText, corrected, glossaryHints));
        }
        catch (HttpRequestException error) when (error.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
        {
            throw new InvalidOperationException(
                $"A conexão com o Ollama foi recusada em 127.0.0.1:{request.RequestUri!.Port}.", error);
        }
    }

    private static string AppendGlossary(string prompt, IEnumerable<string>? glossaryHints)
    {
        var terms = glossaryHints?
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (terms is null || terms.Length == 0)
            return prompt;

        return prompt + "\n\nGlossário / termos técnicos preferenciais:\n- " + string.Join("\n- ", terms);
    }

    private sealed record ProofreadJsonDto(
        [property: JsonPropertyName("corrected_text")] string CorrectedText,
        [property: JsonPropertyName("changes_summary")] string[]? ChangesSummary,
        [property: JsonPropertyName("ambiguous_terms")] string[]? AmbiguousTerms);
}

