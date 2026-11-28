using System.Diagnostics;
using System.IO;
using System.Text;

namespace MaestriniDev.Services.PetAi;

internal static class WslPiperVoice
{
    private const string ModelRoot = @"D:\Laboratorio\03-Inteligencia-Artificial\Modelos\Piper";
    private const string LinuxModelRoot = "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/Piper";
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

    public static string[] ListModels(string region)
    {
        var folder = Path.Combine(ModelRoot, region);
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
        if (!Regions.Contains(region) || !ListModels(region).Contains(model))
            throw new InvalidOperationException("Selecione um modelo Piper disponível para a região.");

        var start = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in new[] { "-d", "Ubuntu", "-u", "mestrinari", "--exec",
            "/home/mestrinari/AI-LAB/venvs/tts-piper/bin/python", "-X", "utf8", "-c", SynthesisCode,
            $"{LinuxModelRoot}/{region}/{model}.onnx" })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Não foi possível abrir o Ubuntu.");
        var audio = new MemoryStream();
        var output = process.StandardOutput.BaseStream.CopyToAsync(audio, cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            IOException? pipeError = null;
            try
            {
                await using var input = process.StandardInput.BaseStream;
                await input.WriteAsync(Encoding.UTF8.GetBytes(text), cancellationToken);
            }
            catch (IOException ex) { pipeError = ex; }

            await process.WaitForExitAsync(cancellationToken);
            await output;
            var diagnostics = (await errors).Replace("\0", "").Trim();
            if (process.ExitCode != 0)
                throw new InvalidOperationException(diagnostics.Length == 0
                    ? $"Piper encerrou com código {process.ExitCode}."
                    : diagnostics.Split('\n')[^1].Trim());
            if (pipeError is not null)
                throw new IOException("Não foi possível enviar o texto ao Piper.", pipeError);
            if (audio.Length <= 44)
                throw new InvalidOperationException("O Piper não gerou áudio.");

            audio.Position = 0;
            return audio;
        }
        catch
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            }
            try { await output; }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            audio.Dispose();
            throw;
        }
    }
}
