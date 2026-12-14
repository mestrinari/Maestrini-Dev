using System.Globalization;
using System.IO;
using System.Text.Json;
using MaestriniDev.Services.MusicTutor.Rhythm;
using NAudio.Wave;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor;

internal static class GuidedGuitarSeparation
{
    internal const string NamePrefix = "Guitarra · referência ";
    private static readonly string[] Files = ["guitarra-a.wav", "guitarra-b.wav"];

    internal readonly record struct Range(double Start, double End)
    {
        internal void Validate(double duration)
        {
            if (!double.IsFinite(Start) || !double.IsFinite(End) || Start < 0 || End > duration
                || End - Start is < 0.5 or > 8)
                throw new FormatException("Cada referência precisa ter entre 0,5 e 8 s dentro do WAV.");
        }
    }

    internal sealed record References(Range A, Range B)
    {
        internal void Validate(double duration)
        {
            A.Validate(duration);
            B.Validate(duration);
            if (Math.Max(A.Start, B.Start) < Math.Min(A.End, B.End))
                throw new FormatException("Escolha referências A e B sem sobreposição.");
        }
    }

    internal static async Task<References?> SuggestAsync(string source, CancellationToken token)
    {
        double duration;
        using (var wave = new WaveFileReader(source))
        {
            if (wave.BlockAlign <= 0 || wave.WaveFormat.SampleRate <= 0)
                throw new InvalidDataException("Arquivo WAV inválido para sugestão de referências.");
            duration = (wave.Length / wave.BlockAlign) / (double)wave.WaveFormat.SampleRate;
        }
        using var result = await RunAsync("suggest", source, [], token).ConfigureAwait(false);
        return ParseSuggestion(result.RootElement, duration);
    }

    internal static References? ParseSuggestion(JsonElement result, double duration)
    {
        var values = result.GetProperty("references");
        if (values.ValueKind == JsonValueKind.Null) return null;
        if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() != 4)
            throw new InvalidDataException("O worker retornou referências inválidas.");
        var references = new References(new Range(values[0].GetDouble(), values[1].GetDouble()),
            new Range(values[2].GetDouble(), values[3].GetDouble()));
        references.Validate(duration);
        return references;
    }

    internal sealed record MaskSettings(int Iterations = 18, double Smoothing = 0.25, double Power = 2)
    {
        internal void Validate()
        {
            if (Iterations is < 6 or > 48 || !double.IsFinite(Smoothing) || Smoothing is < 0 or > 0.9
                || !double.IsFinite(Power) || Power is < 1 or > 3)
                throw new FormatException("Máscara guiada: iterações de 6 a 48, suavização de 0 a 0,9 e potência de 1 a 3.");
        }
    }

    internal sealed record BanquetPreview(double Start, double Duration, int Threads = 2, double Hop = 3)
    {
        internal void Validate(double sourceDuration)
        {
            if (!double.IsFinite(Start) || !double.IsFinite(Duration) || Start < 0 || Start >= sourceDuration
                || Duration is < 1 or > 30)
                throw new FormatException("Informe um início dentro do WAV e uma duração de 1 a 30 s para o teste BANQUET.");
            if (Threads is < 1 or > 8 || Hop is not (1.5 or 3))
                throw new FormatException("BANQUET: selecione 1 a 8 threads e um salto de 1,5 ou 3 s.");
        }
    }

    internal static async Task<StemFileInfo[]> SeparateAsync(string source, References references, CancellationToken token,
        BanquetPreview? preview = null, MaskSettings? mask = null)
    {
        token.ThrowIfCancellationRequested();
        long frames;
        int sampleRate;
        int channels;
        using (var wave = new WaveFileReader(source))
        {
            if (wave.BlockAlign <= 0 || wave.WaveFormat.SampleRate <= 0)
                throw new InvalidDataException("Arquivo WAV inválido para separação guiada.");
            frames = wave.Length / wave.BlockAlign;
            sampleRate = wave.WaveFormat.SampleRate;
            channels = wave.WaveFormat.Channels;
        }
        var duration = frames / (double)sampleRate;
        references.Validate(duration);
        preview?.Validate(duration);
        if (preview is null) mask?.Validate();
        var output = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source))!, $"guitarras-guiadas-{Guid.NewGuid():N}");
        var staging = output + ".tmp";
        Directory.CreateDirectory(staging);
        try
        {
            string[] arguments = ["--output", WorkerPath(staging), "--references",
                Format(references.A.Start), Format(references.A.End), Format(references.B.Start), Format(references.B.End)];
            if (preview is not null)
                arguments = [.. arguments, "--preview", Format(preview.Start), Format(preview.Duration),
                    "--threads", preview.Threads.ToString(CultureInfo.InvariantCulture), "--hop", Format(preview.Hop)];
            else if (mask is not null)
                arguments = [.. arguments, "--iterations", mask.Iterations.ToString(CultureInfo.InvariantCulture),
                    "--smoothing", Format(mask.Smoothing), "--mask-power", Format(mask.Power)];
            using var result = await RunAsync("separate", source, arguments, token, preview is not null).ConfigureAwait(false);

            if (result.RootElement.GetProperty("frames").GetInt64() != frames)
                throw new InvalidDataException("O worker retornou uma duração diferente do stem original.");
            foreach (var file in Files)
            {
                using var candidate = new WaveFileReader(Path.Combine(staging, file));
                if (candidate.WaveFormat.SampleRate != sampleRate
                    || candidate.WaveFormat.Channels != channels
                    || candidate.Length / candidate.BlockAlign != frames)
                    throw new InvalidDataException("O WAV separado não está alinhado ao stem original.");
            }

            if (preview is not null)
                await File.WriteAllTextAsync(Path.Combine(staging, "banquet-diagnostico.json"),
                    result.RootElement.GetRawText(), token).ConfigureAwait(false);

            var candidates = Files.Select((file, index) =>
            {
                var range = index == 0 ? references.A : references.B;
                var name = FormattableString.Invariant($"{NamePrefix}{(index == 0 ? "A" : "B")} [{range.Start:G}–{range.End:G} s]");
                if (mask is not null && mask != new MaskSettings() && preview is null)
                    name += FormattableString.Invariant($" · máscara {mask.Iterations}/{mask.Smoothing:G}/{mask.Power:G}");
                if (preview is not null)
                    name += FormattableString.Invariant($" · BANQUET {preview.Start:G}–{Math.Min(duration, preview.Start + preview.Duration):G} s");
                var path = Path.Combine(output, file);
                return new StemFileInfo(name, WorkerPath(path), path);
            }).ToArray();
            token.ThrowIfCancellationRequested();
            Directory.Move(staging, output);
            return candidates;
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string WorkerPath(string path) => OperatingSystem.IsWindows()
        ? MusicWslConfiguration.ConvertWindowsPathToWsl(path) : path;

    private static async Task<JsonDocument> RunAsync(string mode, string source, string[] arguments, CancellationToken token, bool banquet = false)
    {
        var script = Path.Combine(AppContext.BaseDirectory, "Tools", "MusicAudio",
            banquet ? "separate_guitar_banquet.py" : "separate_guitar_timbres.py");
        if (!File.Exists(script)) throw new FileNotFoundException("Worker de separação guiada ausente.", script);
        var config = new MusicWslConfiguration();
        var start = banquet ? config.BuildBanquetWorkerStartInfo(script) : config.BuildBeatWorkerStartInfo(script);
        if (!banquet) start.ArgumentList.Add(mode);
        start.ArgumentList.Add(WorkerPath(source));
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var output = new MemoryStream();
        if (banquet)
        {
            try
            {
                await PetProcessRunner.RunInferenceAsync(start, Stream.Null, output, 16 * 1024, "BANQUET local",
                    TimeSpan.FromMinutes(30), token, includeErrorDetail: true, retainErrorTailOnly: true).ConfigureAwait(false);
            }
            catch (PetProcessExitException error) when (error.Message.Contains("execvpe(", StringComparison.Ordinal))
            {
                throw new IOException("Confira o Python do ambiente separado MAESTRINI_BANQUET_PYTHON no WSL.", error);
            }
        }
        else
        {
            await MusicPythonWorker.RunAsync(start, Stream.Null, output, 16 * 1024, "Separação guiada de guitarra",
                TimeSpan.FromMinutes(mode == "suggest" ? 2 : 10), token).ConfigureAwait(false);
        }
        output.Position = 0;
        var result = await JsonDocument.ParseAsync(output, cancellationToken: token).ConfigureAwait(false);
        if (result.RootElement.TryGetProperty("schemaVersion", out var version) && version.ValueKind == JsonValueKind.Number
            && version.TryGetInt32(out var schema) && schema == 1)
            return result;
        result.Dispose();
        throw new InvalidDataException("Versão inválida no resultado da separação guiada.");
    }
}
