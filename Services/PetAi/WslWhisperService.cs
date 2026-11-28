using System.Diagnostics;
using System.IO;
using System.Text;

namespace MaestriniDev.Services.PetAi;

internal static class WslWhisperService
{
    private const string PythonCode = """
        import os, shutil, sys, tempfile
        from faster_whisper import WhisperModel

        cache = os.environ.get("HF_HUB_CACHE",
            "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/HuggingFace")
        with tempfile.TemporaryFile() as audio:
            shutil.copyfileobj(sys.stdin.buffer, audio)
            audio.seek(0)
            model = WhisperModel(sys.argv[1], device="cpu", compute_type="int8",
                cpu_threads=8, download_root=cache, local_files_only=True)
            segments, _ = model.transcribe(audio, language="pt", beam_size=5, vad_filter=True)
            print(" ".join(segment.text.strip() for segment in segments))
        """;

    public static async Task<string> TranscribeAsync(string wavPath, string model, CancellationToken cancellationToken)
    {
        if (model is not ("small" or "medium"))
            throw new ArgumentException("Selecione small ou medium.", nameof(model));

        using var wav = File.OpenRead(wavPath);
        var start = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in new[] { "-d", "Ubuntu", "-u", "mestrinari", "--exec",
            "/home/mestrinari/AI-LAB/venvs/ia-base/bin/python", "-X", "utf8", "-c", PythonCode, model })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Não foi possível abrir o Ubuntu.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            IOException? pipeError = null;
            try
            {
                await using var input = process.StandardInput.BaseStream;
                await wav.CopyToAsync(input, cancellationToken);
            }
            catch (IOException ex)
            {
                pipeError = ex;
            }

            await process.WaitForExitAsync(cancellationToken);
            var transcript = await output;
            var diagnostics = (await errors).Replace("\0", "").Trim();
            if (process.ExitCode != 0)
            {
                var detail = diagnostics.Length > 0 ? diagnostics.Split('\n')[^1].Trim() : $"Código {process.ExitCode}.";
                throw new InvalidOperationException($"O faster-whisper no Ubuntu falhou. {detail}");
            }

            if (pipeError is not null)
                throw new IOException("Não foi possível enviar o áudio completo ao Ubuntu.", pipeError);

            return transcript.Trim();
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) { }
        }
    }
}
