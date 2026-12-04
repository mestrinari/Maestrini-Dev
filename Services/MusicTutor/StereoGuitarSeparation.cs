using System.Globalization;
using System.IO;
using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor;

internal static class StereoGuitarSeparation
{
    internal const string LeftName = "Guitarra · candidata esquerda";
    internal const string RightName = "Guitarra · candidata direita";

    internal sealed record Settings(double DominanceDb, double ReductionDb, double WindowMs, bool ReduceCenter = false)
    {
        internal static Settings Parse(string dominance, string reduction, string window, bool reduceCenter = false) => new(
            Read(dominance, "Dominância", 0, 24),
            Read(reduction, "Redução", 0, 36),
            Read(window, "Janela", 5, 500), reduceCenter);

        private static double Read(string input, string name, double min, double max)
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

        var output = Path.Combine(Path.GetDirectoryName(source)!, $"guitarras-{Guid.NewGuid():N}");
        var staging = output + ".tmp";
        Directory.CreateDirectory(staging);
        try
        {
            var format = WaveFormat.CreateIeeeFloatWaveFormat(wave.WaveFormat.SampleRate, 1);
            const string leftFile = "guitarra-esquerda.wav";
            const string rightFile = "guitarra-direita.wav";
            using (var left = new WaveFileWriter(Path.Combine(staging, leftFile), format))
            using (var right = new WaveFileWriter(Path.Combine(staging, rightFile), format))
                WriteChannels(wave.ToSampleProvider(), left, right, settings, token);

            var suffix = settings is null ? "" : " " + settings.Label;
            var stems = new[] { CreateStem(output, leftFile, LeftName + suffix), CreateStem(output, rightFile, RightName + suffix) };
            token.ThrowIfCancellationRequested();
            Directory.Move(staging, output);
            return stems;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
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
