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
