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

        using var wav = PreparedWaveInput.OpenForTranscription(wavPath, cancellationToken);
        var start = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[] { "-d", "Ubuntu", "-u", "mestrinari", "--exec",
            "/home/mestrinari/AI-LAB/venvs/ia-base/bin/python", "-X", "utf8", "-c", PythonCode, model })
            start.ArgumentList.Add(argument);

        using var output = new MemoryStream();
        await PetProcessRunner.RunAsync(start, wav, output, 1024 * 1024, "faster-whisper no Ubuntu",
            TimeSpan.FromMinutes(10), cancellationToken);
        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length).TrimStart('\uFEFF').Trim();
    }
}
