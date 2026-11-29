using System.Diagnostics;
using System.IO;
using System.Text;

namespace MaestriniDev.Services.PetAi;

internal static class WslWhisperService
{
    private const int MissingModelExitCode = 74;
    private const int MissingRuntimeExitCode = 75;
    private const int MissingTokenizerExitCode = 76;
    private const int TranscriptLimitExitCode = 77;
    private const int MaximumTranscriptBytes = 1024 * 1024;

    private static readonly string PythonCode = $$"""
        import os, shutil, stat, sys, tempfile

        os.environ["HF_HUB_OFFLINE"] = "1"

        try:
            from faster_whisper import WhisperModel, download_model
            from huggingface_hub.utils import LocalEntryNotFoundError
        except ImportError:
            sys.exit({{MissingRuntimeExitCode}})

        cache = sys.argv[2] if len(sys.argv) > 2 else os.environ.get("HF_HUB_CACHE",
            "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/HuggingFace")
        try:
            model_path = download_model(sys.argv[1], cache_dir=cache, local_files_only=True)
        except LocalEntryNotFoundError:
            sys.exit({{MissingModelExitCode}})

        # The engine can fetch a tokenizer separately when the local file is missing.
        try:
            tokenizer = os.stat(os.path.join(model_path, "tokenizer.json"))
        except OSError:
            sys.exit({{MissingTokenizerExitCode}})
        if not stat.S_ISREG(tokenizer.st_mode) or tokenizer.st_size == 0:
            sys.exit({{MissingTokenizerExitCode}})

        model = WhisperModel(model_path, device="cpu", compute_type="int8", cpu_threads=8, local_files_only=True)

        with tempfile.TemporaryFile() as audio:
            shutil.copyfileobj(sys.stdin.buffer, audio)
            audio.seek(0)
            segments, _ = model.transcribe(audio, language="pt", beam_size=5, vad_filter=True)
            remaining = {{MaximumTranscriptBytes}}
            separator = ""
            for segment in segments:
                text = segment.text.strip()
                if not text:
                    continue
                chunk = (separator + text).encode("utf-8")
                if len(chunk) > remaining:
                    sys.exit({{TranscriptLimitExitCode}})
                sys.stdout.buffer.write(chunk)
                remaining -= len(chunk)
                separator = " "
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
            await PetProcessRunner.RunAsync(start, wav, output, MaximumTranscriptBytes, "faster-whisper no WSL",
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
        catch (PetProcessExitException error) when (error.ExitCode == MissingTokenizerExitCode)
        {
            throw new InvalidOperationException(
                $"O tokenizer.json do modelo {model} está ausente, vazio ou inacessível. Confira o cache local do faster-whisper.", error);
        }
        catch (PetProcessExitException error) when (error.ExitCode == TranscriptLimitExitCode)
        {
            throw new InvalidDataException(
                $"A transcrição do faster-whisper excedeu {MaximumTranscriptBytes / (1024 * 1024)} MiB. Use um trecho de áudio menor.", error);
        }

        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length).TrimStart('\uFEFF').Trim();
    }
}
