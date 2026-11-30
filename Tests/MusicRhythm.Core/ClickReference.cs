using System.Text;
using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class ClickReference
{
    private const int SampleRate = 22050;

    internal static (RhythmAnalysis Analysis, string AudioPath) Create(string directory, int numerator, int denominator)
    {
        const int bars = 4;
        var subdivisionsPerPulse = denominator == 8 ? 3 : 1;
        var beats = new List<BeatEvent>();
        var clicks = new List<(double Time, int Strength)>();
        var sections = new List<TempoSegment>();
        var time = 0d;

        foreach (var bpm in new[] { 100, 125 })
        {
            var start = time;
            var subdivisionSeconds = 60d / bpm / subdivisionsPerPulse;
            for (var bar = 0; bar < bars; bar++)
            {
                for (var index = 0; index < numerator; index++)
                {
                    var isBeat = index % subdivisionsPerPulse == 0;
                    if (isBeat)
                        beats.Add(new BeatEvent(time, index == 0, 1));
                    clicks.Add((time, index == 0 ? 3 : isBeat ? 2 : 1));
                    time += subdivisionSeconds;
                }
            }
            sections.Add(new TempoSegment(start, time, bpm, bpm, subdivisionsPerPulse, denominator,
                start == 0 ? TempoTrend.Stable : TempoTrend.AbruptChange));
        }

        var analysis = new RhythmAnalysis(RhythmAnalysis.CurrentVersion, time, [.. beats], [.. sections],
            [new MeterSection(0, time, numerator, denominator, 1)]);
        var basename = Path.Combine(directory, $"click-{numerator}-{denominator}");
        var path = basename + ".wav";
        WriteWave(path, time, clicks);
        using var reference = new StreamWriter(new FileStream(basename + ".json", FileMode.CreateNew));
        reference.Write(analysis.Serialize());
        return (analysis, path);
    }

    private static void WriteWave(string path, double duration, List<(double Time, int Strength)> clicks)
    {
        var samples = new short[(int)Math.Ceiling(duration * SampleRate)];
        foreach (var click in clicks)
        {
            var start = (int)Math.Round(click.Time * SampleRate);
            var width = Math.Min(SampleRate / 40, samples.Length - start);
            for (var index = 0; index < width; index++)
            {
                var envelope = 1d - index / (double)width;
                samples[start + index] = (short)(click.Strength * 8000 * envelope
                    * Math.Sin(index * 2 * Math.PI * 1000 / SampleRate));
            }
        }

        using var writer = new BinaryWriter(new FileStream(path, FileMode.CreateNew));
        var size = samples.Length * sizeof(short);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + size);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(SampleRate);
        writer.Write(SampleRate * sizeof(short));
        writer.Write((short)sizeof(short));
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(size);
        foreach (var sample in samples)
            writer.Write(sample);
    }
}
