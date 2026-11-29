using System.IO;
using System.Text;

namespace MaestriniDev.Services.PetAi;

internal static class WslPiperVoice
{
    internal static readonly string[] Regions =
        ["Brasil", "Norte", "Nordeste", "Centro-Oeste", "Sudeste", "Sul"];

    private const string SynthesisCode = """
        import io, sys, wave
        from piper import PiperVoice

        text = sys.stdin.buffer.read().decode("utf-8")
        voice = PiperVoice.load(sys.argv[1])
        audio = io.BytesIO()
        with wave.open(audio, "wb") as wav:
            voice.synthesize_wav(text, wav)
        sys.stdout.buffer.write(audio.getbuffer())
        """;

    public static string[] ListModels(string region) => ListModels(region, new PetWslConfiguration());

    private static string[] ListModels(string region, PetWslConfiguration configuration)
    {
        if (!Regions.Contains(region))
            return [];

        var folder = Path.Combine(configuration.PiperWindowsModelsDirectory(), region);
        if (!Directory.Exists(folder))
            return [];

        return Directory.EnumerateFiles(folder, "*.onnx")
            .Where(path => File.Exists(path + ".json"))
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public static async Task<MemoryStream> SynthesizeAsync(
        string text, string region, string model, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        PetSpeechText.Validate(text);

        var configuration = new PetWslConfiguration();
        if (!ListModels(region, configuration).Contains(model))
            throw new InvalidOperationException("Selecione um modelo Piper disponível para a região.");

        var start = configuration.Piper(SynthesisCode, region, model);

        using var input = new MemoryStream(Encoding.UTF8.GetBytes(text), writable: false);
        var audio = new MemoryStream();
        try
        {
            await PetProcessRunner.RunAsync(start, input, audio, 64 * 1024 * 1024, "Piper no WSL",
                TimeSpan.FromMinutes(2), cancellationToken);
            if (audio.Length <= 44)
                throw new InvalidOperationException("O Piper não gerou áudio.");

            audio.Position = 0;
            return audio;
        }
        catch
        {
            audio.Dispose();
            throw;
        }
    }
}
