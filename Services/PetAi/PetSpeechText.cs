using System.Text;

namespace MaestriniDev.Services.PetAi;

internal static class PetSpeechText
{
    private const int MaximumBytes = 16 * 1024;

    public static void Validate(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaximumBytes || Encoding.UTF8.GetByteCount(text) > MaximumBytes)
            throw new InvalidOperationException(
                $"A leitura aceita até {MaximumBytes / 1024} KiB de texto em UTF-8. Selecione um trecho menor.");
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Escolha um texto para ler.", nameof(text));
    }
}
