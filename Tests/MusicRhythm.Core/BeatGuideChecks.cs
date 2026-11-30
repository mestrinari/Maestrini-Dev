using MaestriniDev.Services.MusicTutor.Rhythm;
using NAudio.Wave;

internal static class BeatGuideChecks
{
    internal static void Run(string root, Action<bool, string> check)
    {
        var source = Path.Combine(root, "original.wav");
        var output = Path.Combine(root, "original-cliques.wav");
        File.WriteAllText(source, "original");
        var analysis = new RhythmAnalysis(2, 2, [new(0.25, false, null), new(1, true, null)], [], []);
        BeatGuideWave.Export(output, source, analysis, CancellationToken.None);
        using (var wave = new WaveFileReader(output))
        {
            check(wave.WaveFormat is { SampleRate: 44100, Channels: 1, BitsPerSample: 16 } && wave.SampleCount == 88200,
                "The click guide is a mono PCM WAV with the same duration as the analysis");
            var samples = wave.ToSampleProvider();
            var buffer = new float[wave.SampleCount];
            var offset = 0;
            int count;
            while ((count = samples.Read(buffer, offset, buffer.Length - offset)) > 0) offset += count;
            check(offset == 88200 && buffer[..11025].All(sample => sample == 0)
                && buffer[11025..11100].Any(sample => sample != 0)
                && buffer[13230..44100].All(sample => sample == 0)
                && buffer[44100..44175].Any(sample => sample != 0)
                && buffer[46305..].All(sample => sample == 0),
                "The guide inserts clicks at the detected times and leaves the other frames silent");
            var beat = buffer[11025..13230].Max(Math.Abs);
            var downbeat = buffer[44100..46305].Max(Math.Abs);
            check(downbeat > beat * 1.7 && downbeat < 1, "Downbeats have a stronger click without clipping");
        }

        var published = File.ReadAllBytes(output);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        try
        {
            BeatGuideWave.Export(output, source, analysis, cancellation.Token);
            throw new InvalidOperationException("Expected a canceled guide export.");
        }
        catch (OperationCanceledException)
        {
            check(published.SequenceEqual(File.ReadAllBytes(output)) && !Directory.EnumerateFiles(root, "*.tmp").Any(),
                "Canceled guide export preserves an existing WAV");
        }

        try
        {
            BeatGuideWave.Export(source, source, analysis, CancellationToken.None);
            throw new InvalidOperationException("Expected refusal to overwrite the source WAV.");
        }
        catch (IOException)
        {
            check(File.ReadAllText(source) == "original", "The guide cannot overwrite the source audio");
        }

        try
        {
            BeatGuideWave.Export(output, source, analysis with { Beats = [] }, CancellationToken.None);
            throw new InvalidOperationException("Expected refusal to export an empty guide.");
        }
        catch (InvalidDataException)
        {
            check(published.SequenceEqual(File.ReadAllBytes(output)), "A missing beat result does not replace an existing guide");
        }
    }
}
