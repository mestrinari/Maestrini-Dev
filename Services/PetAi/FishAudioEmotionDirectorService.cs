using System;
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

public sealed record FishAudioDirectionResult(
    string OriginalText,
    string DirectedText,
    string[] Notes,
    string ModelUsed);

internal static class FishAudioEmotionDirectorService
{
    private const int MaximumInputBytes = 12 * 1024;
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

    public static string BuildSystemPrompt(FishAudioConfig? fishConfig = null)
    {
        var intensityHint = fishConfig is null || fishConfig.ListIntensity == FishAudioListIntensity.Off
            ? "Moderate ([calm] -> [serious] -> [annoyed] -> [frustrated] -> [angry])"
            : !string.IsNullOrWhiteSpace(fishConfig.CustomListTags)
                ? $"Personalizada ({fishConfig.CustomListTags.Trim()})"
                : $"{fishConfig.ListIntensity} ({string.Join(" -> ", FishAudioPromptFormatter.GetPresetTags(fishConfig.ListIntensity))})";

        return $"""
            Você é um Diretor de Voz e Emoções especialista na API Fish Audio (modelos S3 Pro e S2).
            Sua tarefa é ler o texto fornecido pelo usuário, analisar o contexto e a intenção de cada trecho, e reescrevê-lo pronto para síntese de voz natural e expressiva na Fish Audio, preservando 100% do conteúdo e do idioma (português do Brasil).

            CATÁLOGO OFICIAL DE TAGS DA FISH AUDIO (docs/Fish/emotions.md e docs/Fish/text-to-speech.md):
            1. Emoções Básicas (24):
               [happy], [sad], [angry], [excited], [calm], [nervous], [confident], [surprised], [satisfied], [delighted], [scared], [worried], [upset], [frustrated], [depressed], [empathetic], [embarrassed], [disgusted], [moved], [proud], [relaxed], [grateful], [curious], [sarcastic]
            2. Emoções Avançadas (25):
               [disdainful], [unhappy], [anxious], [hysterical], [indifferent], [uncertain], [doubtful], [confused], [disappointed], [regretful], [guilty], [ashamed], [jealous], [envious], [hopeful], [optimistic], [pessimistic], [nostalgic], [lonely], [bored], [contemptuous], [sympathetic], [compassionate], [determined], [resigned]
            3. Marcadores de Tom e Ênfase (6):
               [in a hurry tone], [shouting], [screaming], [whispering], [soft tone], [emphasis]
            4. Efeitos Sonoros Humanos (11):
               [laughing] (acompanhar com texto natural como "Ha, ha, ha"), [chuckling] ("Heh, heh"), [sobbing], [crying loudly], [sighing], [groaning], [panting], [gasping], [yawning], [snoring], [clear throat]
            5. Efeitos Especiais e Pausas (5):
               [audience laughing], [background laughter], [crowd laughing], [break], [long-break]
            6. Recursos Avançados do S3 Pro / S2:
               - Modificadores de intensidade em inglês curto: [slightly sad], [very excited], [extremely angry], [sarcastic tone], [warm and happy].
               - Combinações de até 3 marcadores juntos: [sad][whispering], [angry][shouting], [excited][laughing], [relieved][sighing].
               - Tags de escopo do S3 Pro para destacar um trecho específico dentro da frase: <whisper>trecho sussurrado</whisper>.

            REGRAS OBRIGATÓRIAS DA DOCUMENTAÇÃO OFICIAL:
            1. Use SEMPRE colchetes `[...]` (nunca parênteses `(...)` do modelo legado S1).
            2. Coloque SEMPRE um espaço depois de `]` antes da palavra seguinte (ex.: `[excited] Olá!`, NUNCA `[excited]Olá!`).
            3. Coloque a emoção principal no início da frase ou parágrafo e ESPACE as mudanças de humor (ideal: 1 emoção principal por bloco/parágrafo; NÃO troque de emoção conflitante em toda linha curta, senão a voz fica plana).
            4. NÃO coloque emojis nem símbolos Markdown (`**`, `__`, `` ` ``, `#`, `[ ]`, `>`). Use pontuação expressiva (`!`, `...`, `?`) e `[break]` ou `[long-break]` entre blocos para criar ritmo realista.
            5. Sempre que o texto tiver listagens/passos, escale a animosidade progressivamente entre os itens seguindo o perfil configurado: {intensityHint}.
            6. Mantenha o texto em PT-BR fiel ao sentido original (não traduza a fala para o inglês; apenas as tags dentro de `[...]` e `<whisper>` ficam em inglês).
            7. Retorne APENAS JSON estrito no formato especificado (`directed_text` e `notes`).
            """;
    }

    public static async Task<FishAudioDirectionResult> DirectAsync(
        string text,
        PetAiPipelineConfig? pipelineConfig = null,
        CancellationToken cancellationToken = default)
    {
        var baseConfig = PetChatConfiguration.Read(Environment.GetEnvironmentVariable);
        var pipeline = pipelineConfig ?? PetAiPipelineConfigStore.Load();

        await OllamaRuntimeService.EnsureRunningAsync(baseConfig.Port, cancellationToken).ConfigureAwait(false);
        return await DirectAsync(Client, text, baseConfig, pipeline, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<FishAudioDirectionResult> DirectAsync(
        HttpClient client,
        string text,
        PetChatConfiguration configuration,
        PetAiPipelineConfig pipelineConfig,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(pipelineConfig);

        var trimmed = text.Trim();
        if (trimmed.Length == 0)
            throw new InvalidOperationException("Não há texto na resposta para direcionar com a IA.");

        if (Encoding.UTF8.GetByteCount(trimmed) > MaximumInputBytes)
            throw new InvalidOperationException($"O texto excede {MaximumInputBytes / 1024} KiB em UTF-8.");

        var model = !string.IsNullOrWhiteSpace(pipelineConfig.PrimaryModel)
            ? pipelineConfig.PrimaryModel.Trim()
            : configuration.Model;

        var keepAlive = string.IsNullOrWhiteSpace(pipelineConfig.KeepAlive)
            ? "10m"
            : pipelineConfig.KeepAlive.Trim();

        var systemPrompt = BuildSystemPrompt(pipelineConfig.FishAudio);

        var payload = new
        {
            model,
            stream = false,
            think = false,
            keep_alive = keepAlive,
            options = new { temperature = 0.35 },
            format = new
            {
                type = "object",
                additionalProperties = false,
                required = new[] { "directed_text", "notes" },
                properties = new
                {
                    directed_text = new { type = "string" },
                    notes = new { type = "array", items = new { type = "string" } }
                }
            },
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = $"Texto atual para adaptar com tags da Fish Audio:\n\n{trimmed}" }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, configuration.Endpoint)
        {
            Content = JsonContent.Create(payload)
        };

        return await PetOperationDeadline.RunAsync(
            token => SendAsync(client, request, trimmed, model, token),
            configuration.Timeout,
            "O direcionamento de emoções no Ollama excedeu o tempo limite.",
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<FishAudioDirectionResult> SendAsync(
        HttpClient client,
        HttpRequestMessage request,
        string originalText,
        string model,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                    throw new InvalidOperationException($"O Ollama não encontrou o modelo '{model}' para direcionar as emoções.");
                throw new InvalidOperationException($"O Ollama respondeu com HTTP {(int)response.StatusCode} ao direcionar emoções.");
            }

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
                    throw new InvalidOperationException("A resposta do Diretor de Emoções excedeu o limite permitido.");
                limited.Write(buffer, 0, read);
            }

            limited.Position = 0;
            using var envelope = await JsonDocument.ParseAsync(limited, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = envelope.RootElement;

            if (root.TryGetProperty("error", out var errProp) && errProp.ValueKind == JsonValueKind.String)
                throw new InvalidOperationException("Erro do Ollama ao direcionar emoções: " + errProp.GetString());

            if (!root.TryGetProperty("message", out var msgProp) ||
                !msgProp.TryGetProperty("content", out var contentProp) ||
                contentProp.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException("A IA retornou resposta sem conteúdo ao direcionar emoções.");
            }

            var contentJson = contentProp.GetString() ?? string.Empty;
            var dto = JsonSerializer.Deserialize<FishDirectorJsonDto>(contentJson, ReplyJsonOptions)
                ?? throw new InvalidDataException("JSON inválido retornado pela IA ao direcionar emoções.");

            var directedRaw = string.IsNullOrWhiteSpace(dto.DirectedText) ? originalText : dto.DirectedText.Trim();
            var directedNormalized = FishAudioPromptFormatter.NormalizeFishTagsAndEmojis(directedRaw);
            var notes = dto.Notes?.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToArray() ?? [];

            return new FishAudioDirectionResult(originalText, directedNormalized, notes, model);
        }
        catch (HttpRequestException error) when (error.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
        {
            throw new InvalidOperationException(
                $"A conexão com o Ollama foi recusada em 127.0.0.1:{request.RequestUri!.Port}.", error);
        }
    }

    private sealed record FishDirectorJsonDto(
        [property: JsonPropertyName("directed_text")] string DirectedText,
        [property: JsonPropertyName("notes")] string[]? Notes);
}

