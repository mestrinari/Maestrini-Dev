using System.Diagnostics;
using System.IO;
using System.Text;

namespace MaestriniDev.Services.PetAi;

internal static class WslWhisperService
{
    private const int MissingModelExitCode = 74;
    private const int MissingRuntimeExitCode = 75;

    private static readonly string PythonCode = $$"""
        import os, shutil, sys, tempfile

        try:
            from faster_whisper import WhisperModel
            from huggingface_hub.utils import LocalEntryNotFoundError
        except ImportError:
            sys.exit({{MissingRuntimeExitCode}})

        cache = sys.argv[2] if len(sys.argv) > 2 else os.environ.get("HF_HUB_CACHE",
            "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/HuggingFace")
        try:
            model = WhisperModel(sys.argv[1], device="cpu", compute_type="int8",
                cpu_threads=8, download_root=cache, local_files_only=True)
        except LocalEntryNotFoundError:
            sys.exit({{MissingModelExitCode}})

        with tempfile.TemporaryFile() as audio:
            shutil.copyfileobj(sys.stdin.buffer, audio)
            audio.seek(0)
            segments, _ = model.transcribe(audio, language="pt", beam_size=5, vad_filter=True)
            print(" ".join(segment.text.strip() for segment in segments))
        """;

    public static async Task<string> TranscribeAsync(string wavPath, string model, CancellationToken cancellationToken)
    {
        if (model is not ("small" or "medium"))
            throw new ArgumentException("Selecione small ou medium.", nameof(model));

        var start = new PetWslConfiguration().Whisper(PythonCode, model);
        using var wav = PreparedWaveInput.OpenForTranscription(wavPath, cancellationToken);
        return await RunTranscriptionAsync(start, wav, model, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<string> RunTranscriptionAsync(
        ProcessStartInfo start, Stream wav, string model, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        try
        {
            await PetProcessRunner.RunAsync(start, wav, output, 1024 * 1024, "faster-whisper no WSL",
                TimeSpan.FromMinutes(10), cancellationToken).ConfigureAwait(false);
        }
        catch (PetProcessExitException error) when (error.ExitCode == MissingModelExitCode)
        {
            throw new InvalidOperationException(
                $"O modelo {model} não foi encontrado no cache local do faster-whisper. Confira a pasta no WSL e MAESTRINI_WHISPER_CACHE.", error);
        }
        catch (PetProcessExitException error) when (error.ExitCode == MissingRuntimeExitCode)
        {
            throw new InvalidOperationException(
                "Não foi possível importar o faster-whisper ou suas dependências no WSL. Confira MAESTRINI_WHISPER_PYTHON.", error);
        }

        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length).TrimStart('\uFEFF').Trim();
    }
}
