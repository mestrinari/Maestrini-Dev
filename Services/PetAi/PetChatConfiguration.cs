using System.Globalization;

namespace MaestriniDev.Services.PetAi;

internal sealed record PetChatConfiguration(string Model, int Port, TimeSpan Timeout)
{
    private const string ModelVariable = "MAESTRINI_OLLAMA_MODEL";
    private const string PortVariable = "MAESTRINI_OLLAMA_PORT";
    private const string TimeoutVariable = "MAESTRINI_OLLAMA_TIMEOUT_SECONDS";
    private const int DefaultTimeoutSeconds = 120;
    // CancellationTokenSource.CancelAfter accepts at most UInt32.MaxValue - 1 milliseconds.
    private const int MaximumTimeoutSeconds = (int)((uint.MaxValue - 1) / 1000);

    public static PetChatConfiguration Default { get; } = new("qwen3:4b", 11434, TimeSpan.FromSeconds(DefaultTimeoutSeconds));

    public Uri Endpoint => new UriBuilder("http", "127.0.0.1", Port, "/api/chat").Uri;

    public static PetChatConfiguration Read(Func<string, string?> environment)
    {
        var model = environment(ModelVariable) ?? Default.Model;
        try { InferenceModelRegistry.RequireOllamaTag(model); }
        catch (InvalidOperationException error)
        {
            throw new InvalidOperationException($"{ModelVariable} deve conter o nome do modelo instalado no Ollama, sem espaços.", error);
        }

        var port = ReadNumber(PortVariable, environment(PortVariable), Default.Port, 65535);
        var seconds = ReadNumber(TimeoutVariable, environment(TimeoutVariable), DefaultTimeoutSeconds, MaximumTimeoutSeconds);
        return new PetChatConfiguration(model, port, TimeSpan.FromSeconds(seconds));
    }

    private static int ReadNumber(string name, string? value, int fallback, int maximum)
    {
        if (value is null)
            return fallback;
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1 || number > maximum)
            throw new InvalidOperationException($"{name} deve ser um número inteiro entre 1 e {maximum}.");

        return number;
    }
}
