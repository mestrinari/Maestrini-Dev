using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MaestriniDev.Services.PetAi;

internal static class WslFishVoice
{
    private static readonly Regex ProfileName = new(@"\A[A-Za-z0-9][A-Za-z0-9 _-]{0,79}\z", RegexOptions.CultureInvariant);
    private static readonly Lazy<string> Worker = new(() =>
    {
        using var script = typeof(WslFishVoice).Assembly.GetManifestResourceStream("Panda.FishSpeech.synthesize.py")
            ?? throw new InvalidOperationException("O script local do Fish Speech não está disponível.");
        using var reader = new StreamReader(script, Encoding.UTF8);
        return reader.ReadToEnd();
    });

    internal static string WorkerCode => Worker.Value;

    private static bool IsProfileName(string name) => ProfileName.IsMatch(name) && name == name.TrimEnd();

    internal static async Task<Stream> SynthesizeVulkanAsync(string text, string voice, CancellationToken token)
    {
        var configuration = new PetWslConfiguration();
        if (!ListVoices(configuration).Contains(voice, StringComparer.Ordinal))
            throw new InvalidOperationException("Selecione uma voz Fish com referência e transcrição disponíveis.");
        const string root = @"D:\Laboratorio\03-Inteligencia-Artificial\Modelos\FishSpeech\gpu-s2";
        var reference = Path.Combine(configuration.FishWindowsReferencesDirectory(), voice);
        var start = new ProcessStartInfo(Path.Combine(root, "vulkan-build", "s2.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8
        };
        var temporary = Path.Combine(Path.GetTempPath(), $"panda-vulkan-{Guid.NewGuid():N}.wav");
        var hardware = FishVulkanHardware.Resolve(FishVulkanHardware.Default);
        hardware.Apply(start);
        foreach (var argument in new[]
        {
            "--model", Path.Combine(root, "s2-pro-q4_k_m.gguf"), "--tokenizer", Path.Combine(root, "tokenizer.json"),
            "--prompt-audio", Path.Combine(reference, "reference.wav"),
            "--prompt-text", File.ReadAllText(Path.Combine(reference, "reference.lab"), Encoding.UTF8),
            "--text", text, "--output", temporary
        })
            start.ArgumentList.Add(argument);

        try
        {
            return await new InferenceRun("fishSpeech", "speechSynthesis", voice).ExecuteAsync<Stream>(async run =>
            {
                run.Details["modelVersion"] = "S2 Pro Q4";
                run.Details["device"] = "Vulkan 0, 36 camadas, codec Vulkan solicitado";
                await PetProcessRunner.RunAsync(start, Stream.Null, Stream.Null, 4 * 1024 * 1024,
                    "Fish S2 Vulkan", TimeSpan.FromMinutes(50), token, includeErrorDetail: true,
                    retainErrorTailOnly: true, monitorStandardOutput: true);
                var file = new FileInfo(temporary);
                if (!file.Exists || file.Length is <= 44 or > 64 * 1024 * 1024)
                    throw new InvalidDataException("O Fish S2 Vulkan não gerou um WAV válido.");
                using var input = new WaveFileReader(temporary);
                var converted = new MemoryStream();
                try
                {
                    WaveFileWriter.WriteWavFileToStream(new NAudio.Utils.IgnoreDisposeStream(converted),
                        new SampleToWaveProvider16(input.ToSampleProvider()));
                    token.ThrowIfCancellationRequested();
                    converted.Position = 0;
                    return converted;
                }
                catch
                {
                    converted.Dispose();
                    throw;
                }
            }, token).ConfigureAwait(false);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    internal static string[] ListVoices(PetWslConfiguration? configuration = null)
    {
        var root = (configuration ?? new()).FishWindowsReferencesDirectory();
        if (!Directory.Exists(root))
            return [];

        return Directory.EnumerateDirectories(root)
            .Where(profile =>
            {
                var name = Path.GetFileName(profile);
                return IsProfileName(name) &&
                    File.Exists(Path.Combine(profile, "reference.wav")) &&
                    File.Exists(Path.Combine(profile, "reference.lab"));
            })
            .Select(Path.GetFileName)
            .OfType<string>()
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal static void SaveReference(string voice, string wavPath, string transcript, PetWslConfiguration? configuration = null)
    {
        if (!IsProfileName(voice))
            throw new ArgumentException("Use um nome de 1 a 80 caracteres com letras sem acento, números, espaços, hífens ou sublinhados.");
        transcript = transcript.Trim();
        if (transcript.Length is 0 or > 500)
            throw new ArgumentException("A transcrição da referência deve ter de 1 a 500 caracteres.");

        var root = (configuration ?? new()).FishWindowsReferencesDirectory();
        var destination = Path.Combine(root, voice);
        if (Directory.Exists(destination))
            throw new IOException("Já existe uma referência com esse nome.");
        using var input = File.OpenRead(wavPath);
        using (var wav = new WaveFileReader(new NAudio.Utils.IgnoreDisposeStream(input)))
        {
            if (wav.WaveFormat.Encoding != WaveFormatEncoding.Pcm || wav.TotalTime.TotalSeconds is < 1 or > 30 ||
                input.Length > 32 * 1024 * 1024)
                throw new InvalidDataException("Selecione um WAV PCM de 1 a 30 segundos, com até 32 MiB.");
        }

        var pending = Directory.CreateDirectory(Path.Combine(root, "." + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            input.Position = 0;
            using (var output = File.Create(Path.Combine(pending, "reference.wav")))
                input.CopyTo(output);
            File.WriteAllText(Path.Combine(pending, "reference.lab"), transcript, Encoding.UTF8);
            Directory.Move(pending, destination);
        }
        finally
        {
            if (Directory.Exists(pending))
                Directory.Delete(pending, recursive: true);
        }
    }

    internal static async Task<(Stream Audio, string Prompt)> SynthesizeWithPromptAsync(string text, string voice, CancellationToken token)
    {
        var audio = await CaptureAsync(text, voice, token, reportPrompt: true).ConfigureAwait(false);
        try
        {
            var footer = new byte[sizeof(int)];
            audio.Position = audio.Length - footer.Length;
            await audio.ReadExactlyAsync(footer, token).ConfigureAwait(false);
            var size = BinaryPrimitives.ReadInt32LittleEndian(footer);
            if (size is <= 0 or > MaximumPromptBytes || size > audio.Length - footer.Length - 44)
                throw new InvalidDataException("Fish 1.5 retornou um prompt inválido.");
            var bytes = new byte[size];
            var waveLength = audio.Length - footer.Length - size;
            if (waveLength > MaximumWaveBytes)
                throw new InvalidDataException("O WAV do Fish 1.5 excede 64 MiB.");
            audio.Position = waveLength;
            await audio.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            audio.SetLength(waveLength);
            audio.Position = 0;
            return (audio, new UTF8Encoding(false, true).GetString(bytes));
        }
        catch { audio.Dispose(); throw; }
    }

    private const int MaximumPromptBytes = 6000 * 4;
    private const int MaximumWaveBytes = 64 * 1024 * 1024;

    internal static async Task<Stream> SynthesizeAsync(string text, string voice, CancellationToken token,
        bool s2 = false, bool gpuCodec = false) =>
        await CaptureAsync(text, voice, token, s2, gpuCodec).ConfigureAwait(false);

    private static async Task<FileStream> CaptureAsync(string text, string voice, CancellationToken token,
        bool s2 = false, bool gpuCodec = false, bool reportPrompt = false)
    {
        token.ThrowIfCancellationRequested();
        var configuration = new PetWslConfiguration();
        if (!ListVoices(configuration).Contains(voice, StringComparer.Ordinal))
            throw new InvalidOperationException("Selecione uma voz Fish com referência e transcrição disponíveis.");

        var start = s2 ? configuration.FishS2(WorkerCode, voice, gpuCodec) : configuration.Fish(WorkerCode, voice);
        if (reportPrompt) start.ArgumentList.Add("--report-prompt");
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(text), writable: false);
        return await new InferenceRun("fishSpeech", "speechSynthesis", voice)
            .ExecuteAsync(run =>
            {
                run.Details["modelVersion"] = s2 ? "S2 Pro" : "1.5";
                run.Details["device"] = "cpu";
                if (s2)
                    run.Details["gpuCodecRequested"] = gpuCodec;
                return WslWaveCapture.RunAsync(start, input, MaximumWaveBytes + (reportPrompt ? MaximumPromptBytes + sizeof(int) : 0), "Fish Speech no WSL",
                    TimeSpan.FromMinutes(50), token, includeErrorDetail: true);
            }, token).ConfigureAwait(false);
    }
}
