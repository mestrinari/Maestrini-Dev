using MaestriniDev.Services.MusicTutor;
using NAudio.Wave;

internal static class StereoGuitarChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var folder = Directory.CreateTempSubdirectory("panda-guitars-");
        try
        {
            var source = WriteWave("guitar", 2, [0.4f, 0, 0, -0.5f, 0.2f, -0.3f]);
            var before = File.ReadAllBytes(source);
            var candidates = StereoGuitarSeparation.Separate(source, default);
            var left = Read(candidates[0].WindowsPath);
            var right = Read(candidates[1].WindowsPath);
            check(candidates[0].Name == StereoGuitarSeparation.LeftName && candidates[1].Name == StereoGuitarSeparation.RightName
                && left.SequenceEqual([0.4f, 0, 0.2f]) && right.SequenceEqual([0, -0.5f, -0.3f])
                && before.SequenceEqual(File.ReadAllBytes(source)),
                "Stereo guitar produces two time-aligned mono WAVs and preserves the source");

            var repeated = StereoGuitarSeparation.Separate(source, default);
            check(repeated[0].WindowsPath != candidates[0].WindowsPath && File.Exists(candidates[0].WindowsPath),
                "Another guitar separation preserves previously exported candidates");

            var bleed = WriteWave("bleed", 2, [0.6f, 0.15f, 0.6f, 0.12f, 0.6f, 0.18f]);
            var settings = StereoGuitarSeparation.Settings.Parse("3,0", "6", "120");
            var adjusted = StereoGuitarSeparation.Separate(bleed, settings, default);
            check(Read(adjusted[0].WindowsPath).All(sample => sample == 0.6f)
                && Read(adjusted[1].WindowsPath).All(sample => sample is > 0.059f and < 0.092f)
                && adjusted[0].Name.Contains("120 ms"),
                "Dominance mode attenuates only the weaker channel and labels its settings");

            var conservative = StereoGuitarSeparation.Separate(bleed, settings with { DominanceDb = 24 }, default);
            check(Read(conservative[1].WindowsPath).SequenceEqual([0.15f, 0.12f, 0.18f]),
                "A higher dominance threshold preserves the quieter channel");
            Reject<FormatException>(() => StereoGuitarSeparation.Settings.Parse("NaN", "6", "120"));
            Reject<FormatException>(() => StereoGuitarSeparation.Settings.Parse("3", "60", "120"));
            Reject<FormatException>(() => StereoGuitarSeparation.Settings.Parse("3", "6", "0"));
            check(true, "Guitar controls reject invalid threshold, attenuation and smoothing values");

            var shared = WriteWave("shared", 2, [0.4f, 0.4f, 0.6f, 0, 0, -0.6f]);
            var reduced = StereoGuitarSeparation.Separate(shared, settings with { ReduceCenter = true }, default);
            var reducedLeft = Read(reduced[0].WindowsPath);
            var reducedRight = Read(reduced[1].WindowsPath);
            check(reducedLeft[0] is > 0.19f and < 0.21f && reducedRight[0] == reducedLeft[0]
                && reducedLeft[1] == 0.6f && reducedRight[2] == -0.6f && reduced[0].Name.Contains("centro"),
                "Center reduction attenuates shared material and preserves the dominant transients on each side");

            var mono = WriteWave("mono", 1, [0.4f, -0.5f]);
            var identical = WriteWave("dual-mono", 2, [0.4f, 0.4f, -0.5f, -0.5f]);
            Reject<InvalidDataException>(() => StereoGuitarSeparation.Separate(mono, default));
            Reject<InvalidDataException>(() => StereoGuitarSeparation.Separate(identical, default));
            var pannedMono = WriteWave("panned-mono", 2, [0.4f, 0.1001f, -0.5f, -0.125f, 0.7f, 0.175f]);
            var invertedMono = WriteWave("inverted-mono", 2, [0.4f, -0.4f, -0.5f, 0.5f]);
            Reject<InvalidDataException>(() => StereoGuitarSeparation.Separate(pannedMono, default));
            Reject<InvalidDataException>(() => StereoGuitarSeparation.Separate(pannedMono, settings with { ReduceCenter = true }, default));
            Reject<InvalidDataException>(() => StereoGuitarSeparation.Separate(invertedMono, default));
            Reject<OperationCanceledException>(() => StereoGuitarSeparation.Separate(source, new CancellationToken(true)));
            check(folder.GetDirectories().Length == 5 && !folder.EnumerateDirectories("*.tmp").Any(),
                "Mono, gain-shifted or inverted copies and canceled operations publish no guitar candidates");

            var spatialSource = WriteWave("spatial", 2, [0.6f, 0.2f, 0.4f, -0.4f]);
            var spatial = StereoGuitarSeparation.SeparateMidSide(spatialSource, default);
            var mid = ReadFull(spatial[0].WindowsPath, 2);
            var side = ReadFull(spatial[1].WindowsPath, 2);
            check(Math.Abs(mid[0] - 0.4f) < 0.0001f && mid[0] == mid[1] && mid[2] == 0 && mid[3] == 0
                && Math.Abs(side[0] + side[1]) < 0.0001f && side[2] == 0.4f && side[3] == -0.4f,
                "Mid/side guitar preserves the common center and the stereo difference as aligned components");
            var quieter = StereoGuitarSeparation.SeparateMidSide(spatialSource, default, -6);
            var quietSide = ReadFull(quieter[1].WindowsPath, 2);
            check(Math.Abs(quietSide[2] - 0.4f * Math.Pow(10, -6d / 20)) < 1e-6
                && ReadFull(quieter[0].WindowsPath, 2).SequenceEqual(mid),
                "Mid/side gain changes the sides without changing the center");
            var centerSettings = StereoGuitarSeparation.Settings.Parse("unused", "6", "120", reduceCenter: true);
            check(centerSettings.ReduceCenter, "Center mode ignores the hidden dominance field");
            Reject<InvalidDataException>(() => StereoGuitarSeparation.SeparateMidSide(identical, default));

            const int length = 44100;
            var tones = Enumerable.Range(0, length).Select(i => Tone(i, 200) + Tone(i, 4000)).ToArray();
            var toneSource = WriteWave("tones", 1, tones);
            var timbre = StereoGuitarSeparation.SeparateByTimbre(toneSource, 1200, default);
            var low = ReadFull(timbre[0].WindowsPath, 1);
            var high = ReadFull(timbre[1].WindowsPath, 1);
            check(low.Length == length && high.Length == length
                && Amplitude(low, 200) > 8 * Amplitude(low, 4000)
                && Amplitude(high, 4000) > 8 * Amplitude(high, 200)
                && timbre.All(stem => StereoGuitarSeparation.IsCandidate(stem.Name)),
                "Timbre split creates aligned body and brightness bands even from a mono guitar stem");
            Reject<InvalidDataException>(() => StereoGuitarSeparation.SeparateByTimbre(toneSource, 1, default));

            var cutoffTones = Enumerable.Range(0, length).Select(i => Tone(i, 1200)).ToArray();
            var cutoffSource = WriteWave("cutoff", 1, cutoffTones);
            var cutoffTimbre = StereoGuitarSeparation.SeparateByTimbre(cutoffSource, 1200, default);
            var cutoffLow = ReadFull(cutoffTimbre[0].WindowsPath, 1);
            var cutoffHigh = ReadFull(cutoffTimbre[1].WindowsPath, 1);
            var cutoffSum = cutoffLow.Zip(cutoffHigh, (l, h) => l + h).ToArray();
            check(Amplitude(cutoffSum, 1200) >= Amplitude(cutoffTones, 1200) * 0.85,
                "Timbre split preserves amplitude across the crossover frequency without phase cancellation");
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        string WriteWave(string name, int channels, float[] data)
        {
            var path = Path.Combine(folder.FullName, name + ".wav");
            using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(44100, channels));
            writer.WriteSamples(data, 0, data.Length);
            return path;
        }

        static float Tone(int index, int frequency) =>
            0.3f * MathF.Sin(2 * MathF.PI * frequency * index / 44100);

        static double Amplitude(float[] samples, int frequency)
        {
            double sine = 0, cosine = 0;
            for (var i = 4410; i < samples.Length; i++)
            {
                var phase = 2 * Math.PI * frequency * i / 44100;
                sine += samples[i] * Math.Sin(phase);
                cosine += samples[i] * Math.Cos(phase);
            }
            return Math.Sqrt(sine * sine + cosine * cosine);
        }

        static float[] ReadFull(string path, int channels)
        {
            using var reader = new WaveFileReader(path);
            if (reader.WaveFormat.Channels != channels || reader.WaveFormat.SampleRate != 44100)
                throw new InvalidDataException("Unexpected component WAV format.");
            var samples = new float[reader.Length / sizeof(float)];
            if (reader.ToSampleProvider().Read(samples, 0, samples.Length) != samples.Length)
                throw new EndOfStreamException();
            return samples;
        }

        static float[] Read(string path)
        {
            using var reader = new WaveFileReader(path);
            if (reader.WaveFormat.Channels != 1 || reader.WaveFormat.SampleRate != 44100)
                throw new InvalidDataException("Unexpected output WAV format.");
            var values = new float[3];
            if (reader.ToSampleProvider().Read(values, 0, values.Length) != values.Length)
                throw new EndOfStreamException();
            return values;
        }
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
