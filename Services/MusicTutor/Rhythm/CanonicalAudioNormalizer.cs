using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class CanonicalAudioNormalizer(StageArtifactStore store)
{
    private const int SampleRate = 44100;
    private const int Channels = 2;
    private const int MaximumSeconds = 15 * 60;
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    internal async Task<StageArtifact> NormalizeAsync(string source, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        source = Path.GetFullPath(source);
        var ffmpeg = await GetFfmpegIdentityAsync(token).ConfigureAwait(false);
        var inputHash = await StageArtifactStore.HashFileAsync(source, token).ConfigureAwait(false);
        var key = StageArtifactStore.StageKey(inputHash, "canonical-audio", "1", ffmpeg,
            new Dictionary<string, string> { ["format"] = "pcm_s16le", ["sampleRate"] = "44100", ["channels"] = "2" });
        return await store.GetOrCreateAsync(key, async (output, cancellation) =>
        {
            // O FFmpeg abre uma cópia estável, inclusive quando a origem está sendo editada.
            var snapshot = Path.Combine(Path.GetDirectoryName(output)!, "source");
            try
            {
                await using (var input = File.OpenRead(source))
                await using (var copy = File.Create(snapshot))
                    await input.CopyToAsync(copy, cancellation).ConfigureAwait(false);
                if (inputHash != await StageArtifactStore.HashFileAsync(snapshot, cancellation).ConfigureAwait(false))
                    throw new IOException("O áudio mudou durante a normalização. Tente novamente.");

                await RunAsync([
                    "-nostdin", "-v", "error", "-n", "-protocol_whitelist", "file",
                    "-i", WorkerPath(snapshot), "-map", "0:a:0", "-map_metadata", "-1", "-map_chapters", "-1",
                    "-t", (MaximumSeconds + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "-ar", SampleRate.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "-ac", Channels.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "-c:a", "pcm_s16le", "-fflags", "+bitexact", "-f", "wav", WorkerPath(output)
                ], Stream.Null, 64 * 1024, cancellation).ConfigureAwait(false);

                // Calcula frames reais pelo cabeçalho WAV em vez de assumir 44 bytes fixos.
                long pcmBytes;
                using (var wavReader = new NAudio.Wave.WaveFileReader(output))
                    pcmBytes = wavReader.Length;
                if (pcmBytes <= 0 || pcmBytes > (long)SampleRate * Channels * sizeof(short) * MaximumSeconds)
                    throw new InvalidDataException("Áudio vazio ou com duração acima de 15 minutos.");
            }
            finally
            {
                try
                {
                    if (File.Exists(snapshot))
                        File.Delete(snapshot);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Debug.WriteLine($"Limpeza de snapshot temporário: {error.Message}");
                }
            }
        }, token).ConfigureAwait(false);
    }

    internal static async Task<string> GetFfmpegIdentityAsync(CancellationToken token)
    {
        await using var version = new MemoryStream();
        await RunAsync(["-version"], version, 64 * 1024, token).ConfigureAwait(false);
        return Convert.ToHexStringLower(SHA256.HashData(version.ToArray()));
    }

    internal static string WorkerPath(string path) =>
        OperatingSystem.IsWindows() ? MusicWslConfiguration.ConvertWindowsPathToWsl(path) : path;

    internal static async Task RunAsync(string[] arguments, Stream output, int outputLimit, CancellationToken token)
    {
        var windows = OperatingSystem.IsWindows();
        var start = new ProcessStartInfo(windows ? "wsl.exe" : "ffmpeg")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        if (windows)
        {
            start.Environment["WSL_UTF8"] = "1";
            var distro = ReadWslSetting("MAESTRINI_WSL_DISTRO", "Ubuntu");
            var user = ReadWslSetting("MAESTRINI_WSL_USER", "mestrinari");
            start.ArgumentList.Add("-d");
            start.ArgumentList.Add(distro);
            start.ArgumentList.Add("-u");
            start.ArgumentList.Add(user);
            start.ArgumentList.Add("--exec");
            start.ArgumentList.Add("ffmpeg");
        }
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        try
        {
            await PetProcessRunner.RunAsync(start, Stream.Null, output, outputLimit, "FFmpeg local",
                Timeout, token, includeErrorDetail: true, retainErrorTailOnly: true).ConfigureAwait(false);
        }
        catch (InvalidOperationException error) when (error.InnerException is Win32Exception { NativeErrorCode: 2 })
        {
            var location = windows ? "Verifique se o WSL está instalado e se wsl.exe pode ser iniciado."
                : "Verifique se o FFmpeg está instalado e se ffmpeg está no PATH.";
            throw new IOException(location, error);
        }
        catch (PetProcessExitException error) when (windows && IsMissingWslFfmpeg(error.Message))
        {
            throw new IOException("O WSL não encontrou o FFmpeg. Verifique se ffmpeg está instalado na distribuição "
                + "configurada em MAESTRINI_WSL_DISTRO e acessível ao usuário MAESTRINI_WSL_USER.", error);
        }
    }

    private static string ReadWslSetting(string name, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrEmpty(value)) return fallback;
        if (string.IsNullOrWhiteSpace(value) || value[0] == '-' || value != value.Trim() || value.Any(char.IsControl))
            throw new InvalidOperationException($"{name} contém um valor inválido.");
        return value;
    }

    internal static bool IsMissingWslFfmpeg(string message) =>
        message.Contains("WSL", StringComparison.Ordinal)
        && message.Contains("execvpe(ffmpeg)", StringComparison.Ordinal)
        && message.Contains("No such file or directory", StringComparison.Ordinal);
}
