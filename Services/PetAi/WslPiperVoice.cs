using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace MaestriniDev.Services.PetAi;

internal static class WslPiperVoice
{
    private const int MaximumWaveBytes = 64 * 1024 * 1024;
    private const int OutputLimitExitCode = 73;
    private const int MissingVoiceExitCode = 74;
    private const int InvalidReleaseExitCode = 77;

    internal static readonly string[] Regions =
        ["Brasil", "Norte", "Nordeste", "Centro-Oeste", "Sudeste", "Sul"];

    private const string SynthesisCode = """
        import hashlib, pathlib, shutil, sys, tempfile, wave
        from piper import PiperVoice

        maximum_wave_bytes = int(sys.argv[2])
        output_limit_exit_code = int(sys.argv[3])
        missing_voice_exit_code = int(sys.argv[4])
        memory_limit = 1024 * 1024

        class WaveLimitExceeded(Exception):
            pass

        class LimitedWaveFile(tempfile.SpooledTemporaryFile):
            def write(self, data):
                end = self.tell() + len(data)
                if end > maximum_wave_bytes:
                    raise WaveLimitExceeded()
                if end > memory_limit:
                    self.rollover()
                return super().write(data)

        model = pathlib.Path(sys.argv[1])
        config = pathlib.Path(str(model) + ".json")
        if not model.is_file() or not config.is_file():
            sys.exit(missing_voice_exit_code)
        if len(sys.argv) == 7:
            for path, expected in zip((model, config), sys.argv[5:], strict=True):
                with path.open("rb") as stream:
                    if hashlib.file_digest(stream, "sha256").hexdigest() != expected:
                        sys.exit(77)
        text = sys.stdin.buffer.read().decode("utf-8")
        voice = PiperVoice.load(str(model))
        try:
            with LimitedWaveFile() as audio:
                with wave.open(audio, "wb") as wav:
                    voice.synthesize_wav(text, wav)
                audio.seek(0)
                shutil.copyfileobj(audio, sys.stdout.buffer)
        except WaveLimitExceeded:
            sys.exit(output_limit_exit_code)
        """;

    public static string[] ListModels(string region) => ListModels(region, new PetWslConfiguration());

    private static string[] ListModels(string region, PetWslConfiguration configuration)
    {
        if (!Regions.Contains(region))
            return [];

        var folder = Path.Combine(configuration.PiperWindowsModelsDirectory(), region);
        return InferenceModelRegistry.PiperVoices(folder).ToArray();
    }

    public static async Task<Stream> SynthesizeAsync(
        string text, string region, string model, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        PetSpeechText.Validate(text);

        var configuration = new PetWslConfiguration();
        if (!Regions.Contains(region))
            throw new InvalidOperationException("Selecione um modelo Piper disponível para a região.");
        var folder = Path.Combine(configuration.PiperWindowsModelsDirectory(), region);
        var release = PiperRelease.Find(folder, model);
        if (release is null && !InferenceModelRegistry.LegacyPiperVoices(folder).Contains(model))
            throw new InvalidOperationException("Selecione um modelo Piper disponível para a região.");

        var start = configuration.Piper(SynthesisCode, region, model);
        start.ArgumentList.Add(MaximumWaveBytes.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add(OutputLimitExitCode.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add(MissingVoiceExitCode.ToString(CultureInfo.InvariantCulture));
        if (release is not null)
        {
            start.ArgumentList.Add(release.ModelSha256);
            start.ArgumentList.Add(release.ConfigSha256);
        }

        using var input = new MemoryStream(Encoding.UTF8.GetBytes(text), writable: false);
        return await new InferenceRun("piper", "speechSynthesis", model)
            .ExecuteAsync(_ => CaptureWaveAsync(start, input, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<FileStream> CaptureWaveAsync(
        ProcessStartInfo start, Stream input, CancellationToken cancellationToken)
    {
        try
        {
            return await WslWaveCapture.RunAsync(start, input, MaximumWaveBytes, "Piper no WSL",
                TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
        }
        catch (PetProcessExitException error) when (error.ExitCode == MissingVoiceExitCode)
        {
            throw new InvalidOperationException("Os arquivos ONNX e JSON da voz Piper precisam estar disponíveis no WSL.", error);
        }
        catch (PetProcessExitException error) when (error.ExitCode == InvalidReleaseExitCode)
        {
            throw new InvalidDataException("A voz Piper no WSL não corresponde à versão aprovada.", error);
        }
        catch (PetProcessExitException error) when (error.ExitCode == OutputLimitExitCode)
        {
            throw new InvalidDataException(
                $"O áudio gerado pelo Piper excedeu {MaximumWaveBytes / (1024 * 1024)} MiB. Selecione um trecho menor.", error);
        }
    }
}

internal static class WslWaveCapture
{
    internal static async Task<FileStream> RunAsync(ProcessStartInfo start, Stream input, int maximumBytes,
        string component, TimeSpan timeout, CancellationToken cancellationToken, bool includeErrorDetail = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = Path.Combine(Path.GetTempPath(), $"maestrini-voice-{Path.GetRandomFileName()}.wav");
        var audio = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            bufferSize: 8192, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        try
        {
            await PetProcessRunner.RunAsync(start, input, audio, maximumBytes, component,
                timeout, cancellationToken, includeErrorDetail: includeErrorDetail,
                retainErrorTailOnly: true).ConfigureAwait(false);
            if (audio.Length <= 44)
                throw new InvalidOperationException($"{component} retornou áudio vazio.");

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
