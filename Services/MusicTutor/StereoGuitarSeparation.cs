using System.Globalization;
using System.IO;
using NAudio.Wave;
using NAudio.Dsp;

namespace MaestriniDev.Services.MusicTutor;

internal static class StereoGuitarSeparation
{
    internal const string LeftName = "Guitarra · candidata esquerda";
    internal const string RightName = "Guitarra · candidata direita";

    private const string LowName = "Guitarra · corpo";
    private const string HighName = "Guitarra · brilho";
    private const string MidName = "Guitarra · centro estéreo";
    private const string SideName = "Guitarra · laterais estéreo";

    internal static bool IsCandidate(string name) =>
        name.StartsWith(LeftName, StringComparison.Ordinal) || name.StartsWith(RightName, StringComparison.Ordinal)
        || name.StartsWith(LowName, StringComparison.Ordinal) || name.StartsWith(HighName, StringComparison.Ordinal)
        || name == MidName || name.StartsWith(SideName, StringComparison.Ordinal) || name.StartsWith(GuidedGuitarSeparation.NamePrefix, StringComparison.Ordinal);

    internal sealed record Settings(double DominanceDb, double ReductionDb, double WindowMs, bool ReduceCenter = false)
    {
        internal static Settings Parse(string dominance, string reduction, string window, bool reduceCenter = false) => new(
            reduceCenter ? 0 : Read(dominance, "Dominância", 0, 24),
            Read(reduction, "Redução", 0, 36),
            Read(window, "Janela", 5, 500), reduceCenter);

        internal static double Read(string input, string name, double min, double max)
        {
            if (!double.TryParse(input.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                || !double.IsFinite(value) || value < min || value > max)
                throw new FormatException($"{name}: informe um número entre {min} e {max}.");
            return value;
        }

        internal string Label => FormattableString.Invariant($"[{(ReduceCenter ? "centro" : $"dom {DominanceDb:G} dB")}, red {ReductionDb:G} dB, {WindowMs:G} ms]");
    }

    internal static StemFileInfo[] Separate(string source, CancellationToken token)
        => Separate(source, null, token);

    internal static StemFileInfo[] Separate(string source, Settings? settings, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        source = Path.GetFullPath(source);
        using var wave = new WaveFileReader(source);
        if (wave.WaveFormat.Channels != 2)
            throw new InvalidDataException("O stem de guitarra precisa ser estéreo para separar por lado.");

        var suffix = settings is null ? "" : " " + settings.Label;
        return Publish(source, WaveFormat.CreateIeeeFloatWaveFormat(wave.WaveFormat.SampleRate, 1),
            LeftName + suffix, RightName + suffix, "guitarra-esquerda.wav", "guitarra-direita.wav",
            (left, right) => WriteChannels(wave.ToSampleProvider(), left, right, settings, token), token);
    }

    internal static StemFileInfo[] SeparateByTimbre(string source, double cutoff, CancellationToken token, double quality = 0.707107) =>
        SeparateComponents(source, cutoff, quality, 0, token);

    internal static StemFileInfo[] SeparateMidSide(string source, CancellationToken token, double sideGainDb = 0) =>
        SeparateComponents(source, null, 0, sideGainDb, token);

    private static StemFileInfo[] SeparateComponents(string source, double? cutoff, double quality, double sideGainDb, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        source = Path.GetFullPath(source);
        using var wave = new WaveFileReader(source);
        var channels = wave.WaveFormat.Channels;
        var rate = wave.WaveFormat.SampleRate;
        if (channels is not (1 or 2) || (cutoff is null && channels != 2))
            throw new InvalidDataException("Centro e laterais exigem um WAV estéreo. Timbre aceita WAV mono ou estéreo.");
        if (cutoff is double frequency && (!double.IsFinite(frequency) || frequency < 100 || frequency > 6000 || frequency >= rate / 2d))
            throw new InvalidDataException("Informe uma divisão entre 100 e 6000 Hz, abaixo da metade da taxa do WAV.");

        if (cutoff.HasValue && (!double.IsFinite(quality) || quality is < 0.4 or > 1.4))
            throw new FormatException("O fator Q deve estar entre 0,4 e 1,4.");
        if (!double.IsFinite(sideGainDb) || sideGainDb is < -24 or > 6)
            throw new FormatException("O ganho lateral deve estar entre -24 e +6 dB.");

        var format = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels);
        var suffix = cutoff.HasValue ? FormattableString.Invariant($" [{cutoff:G} Hz, Q {quality:G}]") : "";
        var firstName = cutoff.HasValue ? LowName + suffix : MidName;
        var secondName = cutoff.HasValue ? HighName + suffix : sideGainDb == 0 ? SideName : FormattableString.Invariant($"{SideName} [{sideGainDb:G} dB]");
        return Publish(source, format, firstName, secondName,
            cutoff.HasValue ? "guitarra-corpo.wav" : "guitarra-centro.wav",
            cutoff.HasValue ? "guitarra-brilho.wav" : "guitarra-laterais.wav",
            (first, second) => WriteComponents(wave.ToSampleProvider(), first, second, cutoff, quality, sideGainDb, token), token);
    }

    private static StemFileInfo[] Publish(string source, WaveFormat format, string firstName, string secondName,
        string firstFile, string secondFile, Action<WaveFileWriter, WaveFileWriter> write, CancellationToken token)
    {
        var output = Path.Combine(Path.GetDirectoryName(source)!, $"guitarras-{Guid.NewGuid():N}");
        var staging = output + ".tmp";
        Directory.CreateDirectory(staging);
        try
        {
            using (var first = new WaveFileWriter(Path.Combine(staging, firstFile), format))
            using (var second = new WaveFileWriter(Path.Combine(staging, secondFile), format))
                write(first, second);

            var stems = new[] { CreateStem(output, firstFile, firstName), CreateStem(output, secondFile, secondName) };
            token.ThrowIfCancellationRequested();
            Directory.Move(staging, output);
            return stems;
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

    private static void WriteComponents(ISampleProvider source, WaveFileWriter first, WaveFileWriter second,
        double? cutoff, double quality, double sideGainDb, CancellationToken token)
    {
        var channels = source.WaveFormat.Channels;
        var samples = new float[8192];
        var component = new float[samples.Length];
        var filters = cutoff is double frequency
            ? Enumerable.Range(0, channels).Select(_ =>
                BiQuadFilter.LowPassFilter(source.WaveFormat.SampleRate, (float)frequency, (float)quality)).ToArray()
            : null;
        var highFilters = cutoff is double highFrequency
            ? Enumerable.Range(0, channels).Select(_ =>
                BiQuadFilter.HighPassFilter(source.WaveFormat.SampleRate, (float)highFrequency, (float)quality)).ToArray()
            : null;
        var sideGain = (float)Math.Pow(10, sideGainDb / 20);
        double firstEnergy = 0, secondEnergy = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var read = source.Read(samples, 0, samples.Length);
            if (read == 0) break;
            if (read % channels != 0) throw new InvalidDataException("O WAV contém um quadro incompleto.");
            if (filters is null)
            {
                for (var i = 0; i < read; i += 2)
                    component[i + 1] = component[i] = samples[i] * 0.5f + samples[i + 1] * 0.5f;
            }
            else
            {
                for (var i = 0; i < read; i++)
                    component[i] = filters[i % channels].Transform(samples[i]);
            }

            for (var i = 0; i < read; i++)
            {
                samples[i] = highFilters is null
                    ? samples[i] - component[i]
                    : -highFilters[i % channels].Transform(samples[i]);
                if (!float.IsFinite(samples[i]) || !float.IsFinite(component[i]))
                    throw new InvalidDataException("O WAV possui amostras inválidas.");
                firstEnergy += (double)component[i] * component[i];
                secondEnergy += (double)samples[i] * samples[i];
                if (highFilters is null) samples[i] *= sideGain;
            }

            first.WriteSamples(component, 0, read);
            second.WriteSamples(samples, 0, read);
        }

        if (Math.Min(firstEnergy, secondEnergy) <= (firstEnergy + secondEnergy) * 0.0001)
            throw new InvalidDataException("O stem tem pouca energia em um dos componentes. Experimente outra divisão ou outro modo.");
    }

    private static void WriteChannels(ISampleProvider samples, WaveFileWriter left, WaveFileWriter right, Settings? settings, CancellationToken token)
    {
        var interleaved = new float[8192];
        var l = new float[4096];
        var r = new float[4096];
        double leftEnergy = 0, rightEnergy = 0, crossEnergy = 0;
        double leftEnvelope = 0, rightEnvelope = 0, crossEnvelope = 0;
        var smoothing = settings is null ? 0 : Math.Exp(-1000 / (samples.WaveFormat.SampleRate * settings.WindowMs));
        var threshold = settings is null ? 1 : Math.Pow(10, settings.DominanceDb / 10);
        var minimumGain = settings is null ? 1 : Math.Pow(10, -settings.ReductionDb / 20);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var read = samples.Read(interleaved, 0, interleaved.Length);
            if (read == 0) break;
            if (read % 2 != 0) throw new InvalidDataException("O stem contém um quadro estéreo incompleto.");

            var frames = read / 2;
            for (var i = 0; i < frames; i++)
            {
                var a = l[i] = interleaved[i * 2];
                var b = r[i] = interleaved[i * 2 + 1];
                if (!float.IsFinite(a) || !float.IsFinite(b))
                    throw new InvalidDataException("O stem possui amostras inválidas.");

                var powerL = (double)a * a;
                var powerR = (double)b * b;
                leftEnergy += powerL;
                rightEnergy += powerR;
                var crossPower = (double)a * b;
                crossEnergy += crossPower;
                if (minimumGain < 1)
                {
                    leftEnvelope = smoothing * leftEnvelope + (1 - smoothing) * powerL;
                    rightEnvelope = smoothing * rightEnvelope + (1 - smoothing) * powerR;
                    const double floor = 1e-12;
                    if (settings!.ReduceCenter)
                    {
                        crossEnvelope = smoothing * crossEnvelope + (1 - smoothing) * crossPower;
                        // Subtract only positively correlated material and limit the subtraction on both sides.
                        var common = Math.Max(0, crossEnvelope) * (1 - minimumGain);
                        l[i] -= (float)(Math.Min(1, common / (rightEnvelope + floor)) * b);
                        r[i] -= (float)(Math.Min(1, common / (leftEnvelope + floor)) * a);
                        continue;
                    }

                    var ratio = (Math.Max(leftEnvelope, rightEnvelope) + floor)
                        / (Math.Min(leftEnvelope, rightEnvelope) + floor);
                    var strength = Math.Clamp((ratio / threshold - 1) / 3, 0, 1);
                    var gain = (float)(1 - (1 - minimumGain) * strength);
                    if (leftEnvelope > rightEnvelope) r[i] *= gain;
                    else l[i] *= gain;
                }
            }

            left.WriteSamples(l, 0, frames);
            right.WriteSamples(r, 0, frames);
        }

        var energy = leftEnergy + rightEnergy;
        if (energy == 0 || Math.Min(leftEnergy, rightEnergy) <= energy * 0.0001)
            throw new InvalidDataException("Um dos lados do stem de guitarra está silencioso ou muito fraco.");

        // Compare after gain matching. A panned mono guitar can have very different L/R levels.
        var independentFraction = 1 - crossEnergy * crossEnergy / (leftEnergy * rightEnergy);
        if (independentFraction <= 0.01)
            throw new InvalidDataException("Os lados do stem têm quase o mesmo sinal, mesmo compensando o volume. "
                + "Use o stem de guitarra inteiro. Separar duas guitarras nesse caso exige informação além do panorama estéreo.");
    }

    private static StemFileInfo CreateStem(string output, string filename, string name)
    {
        var path = Path.Combine(output, filename);
        return new StemFileInfo(name, OperatingSystem.IsWindows() ? MusicWslConfiguration.ConvertWindowsPathToWsl(path) : path, path);
    }
}
