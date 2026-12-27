using System.Text;
using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class LoudnessChecks
{
    internal static async Task RunAsync(string root, Action<bool, string> check, bool runWorker)
    {
        var silent = AudioLoudness.Parse(
            """{"schemaVersion":1,"durationSeconds":2,"integratedLufs":null,"samplePeakDbfs":null}""");
        check(silent.IntegratedLufs is null && silent.SamplePeakDbfs is null, "Silent loudness results support missing levels");
        foreach (var result in new[]
        {
            """{"schemaVersion":1,"durationSeconds":1,"integratedLufs":-10,"samplePeakDbfs":1}""",
            """{"schemaVersion":1,"durationSeconds":0.2,"integratedLufs":-12,"samplePeakDbfs":-6}""",
            """{"schemaVersion":1,"durationSeconds":1,"integratedLufs":-10,"samplePeakDbfs":null}"""
        })
        {
            try
            {
                AudioLoudness.Parse(result);
                throw new InvalidOperationException("Invalid loudness measurement was accepted.");
            }
            catch (InvalidDataException) { }
        }
        check(true, "Invalid loudness payloads are rejected");

        if (!runWorker) return;

        var store = new StageArtifactStore(Path.Combine(root, "loudness-cache"));
        var service = new LoudnessService(store);
        var normalizer = new CanonicalAudioNormalizer(store);

        async Task<(AudioLoudness Measurement, bool Cached)> Measure(string name, double amplitude, double seconds)
        {
            var path = Path.Combine(root, name + ".wav");
            WriteTone(path, amplitude, seconds);
            var audio = await normalizer.NormalizeAsync(path);
            return await service.MeasureAsync(audio, CancellationToken.None);
        }

        var (tone, firstCacheHit) = await Measure("reference-tone", 0.5, 2);
        var (quieter, _) = await Measure("quieter-tone", 0.25, 2);
        var (cached, hit) = await Measure("identical-tone", 0.5, 2);
        check(!firstCacheHit && hit && cached == tone, "Identical loudness input reuses the cached measurement");
        check(tone.IntegratedLufs is > -6.5 and < -5.5 && tone.SamplePeakDbfs is > -6.03 and < -6.01
            && tone.IntegratedLufs - quieter.IntegratedLufs is > 6.01 and < 6.03,
            "pyloudnorm measures a reference tone and the expected gain difference");
        var (silence, _) = await Measure("silent-tone", 0, 1);
        var (shortTone, _) = await Measure("short-tone", 0.5, 0.2);
        check(silence.IntegratedLufs is null && silence.SamplePeakDbfs is null
            && shortTone.IntegratedLufs is null && shortTone.SamplePeakDbfs is < -6,
            "Real worker distinguishes silence from audio too short to integrate");
    }

    private static void WriteTone(string path, double amplitude, double seconds) =>
        WriteStereoWave(path, seconds, time => amplitude * Math.Sin(time * 2 * Math.PI * 1000));

    internal static void WriteStereoWave(string path, double seconds, Func<double, double> sampleAt)
    {
        const int sampleRate = 44100;
        const int blockSize = 4;
        var samples = (int)(sampleRate * seconds);
        var size = samples * blockSize;
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + size);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(sampleRate);
        writer.Write(sampleRate * blockSize);
        writer.Write((short)blockSize);
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(size);
        for (var i = 0; i < samples; i++)
        {
            var sample = (short)Math.Round(short.MaxValue * sampleAt(i / (double)sampleRate));
            writer.Write(sample);
            writer.Write(sample);
        }
    }
}
