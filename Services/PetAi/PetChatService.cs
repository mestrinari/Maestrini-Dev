using System.Net.Http;
using System.Net.Http.Json;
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
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(120) };

    public static async Task<PetReply> AskAsync(string text, CancellationToken cancellationToken)
    {
        var payload = new
        {
            model = "qwen3:4b",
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
        using var response = await Client.PostAsJsonAsync("http://127.0.0.1:11434/api/chat", payload, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var envelope = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var content = envelope.RootElement.GetProperty("message").GetProperty("content").GetString();
        var reply = JsonSerializer.Deserialize<PetReply>(content ?? "");
        if (reply is null || reply.Action is not ("chat" or "create_task") ||
            string.IsNullOrWhiteSpace(reply.Reply) || reply.Reply.Length > 4000)
            throw new InvalidOperationException("O Qwen retornou uma resposta inválida.");

        if (reply.Action == "create_task" && (string.IsNullOrWhiteSpace(reply.Title) ||
            reply.Title.Length > 500 || reply.Steps is null || reply.Steps.Length > 30 ||
            reply.Steps.Any(step => string.IsNullOrWhiteSpace(step) || step.Length > 500)))
            return new PetReply("chat",
                "Se você queria criar uma tarefa, diga o título e o que deseja registrar. Para ouvir o texto original, use Ler transcrição.",
                "", []);

        return reply;
    }
}
