using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MaestriniDev.Services.PetAi;

internal static class WslWhisperService
{
    private static readonly Lazy<(string Code, string Sha256)> Worker = new(() =>
    {
        using var reader = new StreamReader(AsrProfile.OpenBundled("asr.py"));
        var code = reader.ReadToEnd();
        return (code, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code))));
    });

    public static Task<string> TranscribeAsync(string wavPath, string model, CancellationToken cancellationToken,
        string? runsDirectory = null) =>
        new AsrRun("faster-whisper", model, runsDirectory).ExecuteAsync(async run =>
        {
            var definition = InferenceModelRegistry.Load().Resolve("faster-whisper", model);
            var profile = run.ResolveProfile();
            var worker = Worker.Value;
            var start = new PetWslConfiguration().Whisper(worker.Code, model, JsonSerializer.Serialize(profile, AsrProfile.JsonOptions));
            start.ArgumentList.Add("--worker-sha256=" + worker.Sha256);
            start.ArgumentList.Add("--model-repository=" + definition.Repository);
            using var prepared = PreparedWaveInput.PrepareForWhisper(wavPath, cancellationToken);
            using var wav = PreparedWaveInput.OpenForTranscription(prepared.Path, cancellationToken);
            run.AudioSha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(wav, cancellationToken).ConfigureAwait(false));
            wav.Position = 0;
            return await RunTranscriptionAsync(start, wav, model, cancellationToken, run).ConfigureAwait(false);
        }, cancellationToken);

    internal static async Task<string> RunTranscriptionAsync(
        ProcessStartInfo start, Stream wav, string model, CancellationToken cancellationToken, AsrRun? run = null)
    {
        // JSON may expand a single UTF-8 control byte to six escape characters.
        const int maxOutput = 6 * WhisperTranscript.MaximumBytes + 64 * 1024;
        using var output = new MemoryStream();
        try
        {
            await PetProcessRunner.RunAsync(start, wav, output, maxOutput, "faster-whisper no WSL",
                TimeSpan.FromMinutes(10), cancellationToken, retainErrorTailOnly: true).ConfigureAwait(false);
        }
        catch (PetProcessExitException error)
        {
            if (run is not null)
            {
                try { run.Observation = ReadResult(output); }
                catch (InvalidDataException) { }
            }
            switch (error.ExitCode)
            {
                case 74:
                    throw new InvalidOperationException(
                        $"O modelo {model} não foi encontrado no cache local do faster-whisper. Confira a pasta no WSL e MAESTRINI_WHISPER_CACHE.", error);
                case 75:
                    throw new InvalidOperationException(
                        "Não foi possível importar o faster-whisper ou suas dependências no WSL. Confira MAESTRINI_WHISPER_PYTHON.", error);
                case 76:
                    throw new InvalidOperationException(
                        $"O tokenizer.json do modelo {model} está ausente, vazio ou inacessível. Confira o cache local do faster-whisper.", error);
                case 77:
                    throw WhisperTranscript.LimitExceeded("faster-whisper", error);
                case 78:
                    throw new InvalidDataException("O faster-whisper rejeitou o WAV de entrada.", error);
                case 79:
                    throw new InvalidDataException("O modelo não é compatível com o idioma ou o runtime selecionado.", error);
                case 2 when run?.Observation?.ErrorCode == "invalidProfile":
                    throw new InvalidDataException("O faster-whisper rejeitou o perfil ASR.", error);
                default:
                    throw;
            }
        }

        if (InferenceRun.Current is { } current)
            current.Stage = "validation";
        var result = ReadResult(output);
        if (result.Transcript is null || result.ErrorCode is not null ||
            result.EffectiveConfiguration?.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("O faster-whisper retornou uma transcrição incompleta.");
        if (Encoding.UTF8.GetByteCount(result.Transcript) > WhisperTranscript.MaximumBytes)
            throw WhisperTranscript.LimitExceeded("faster-whisper");
        if (run is not null)
        {
            if (result.AudioSha256 != run.AudioSha256)
                throw new InvalidDataException("O faster-whisper recebeu bytes diferentes do WAV preparado.");
            run.Observation = result;
        }
        return result.Transcript.TrimStart('\uFEFF').Trim();
    }

    private static AsrWorkerResult ReadResult(MemoryStream output)
    {
        try
        {
            return JsonSerializer.Deserialize<AsrWorkerResult>(output.GetBuffer().AsSpan(0, (int)output.Length), AsrProfile.JsonOptions)
                ?? throw new JsonException();
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("O faster-whisper retornou um resultado ASR inválido.", error);
        }
    }
}
