using System.IO;
using System.Text;

namespace MaestriniDev.Services.PetAi;

internal static class WslWhisperService
{
    private const string PythonCode = """
        import os, shutil, sys, tempfile
        from faster_whisper import WhisperModel

        cache = sys.argv[2] if len(sys.argv) > 2 else os.environ.get("HF_HUB_CACHE",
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

        var start = new PetWslConfiguration().Whisper(PythonCode, model);
        using var wav = PreparedWaveInput.OpenForTranscription(wavPath, cancellationToken);

        using var output = new MemoryStream();
        await PetProcessRunner.RunAsync(start, wav, output, 1024 * 1024, "faster-whisper no WSL",
            TimeSpan.FromMinutes(10), cancellationToken);
        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length).TrimStart('\uFEFF').Trim();
    }
}
