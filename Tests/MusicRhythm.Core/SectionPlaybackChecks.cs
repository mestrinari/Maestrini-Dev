using MaestriniDev.Services.MusicTutor.Rhythm;
using NAudio.Wave;

internal static class SectionPlaybackChecks
{
    internal static void Run(string root, Action<bool, string> check)
    {
        const int rate = 44100;
        var path = Path.Combine(root, "preview-stereo.wav");
        LoudnessChecks.WriteStereoWave(path, 1, time => time / 2);
        using var reader = new WaveFileReader(path);
        var format = reader.WaveFormat;

        var (first, frames) = SectionSampleProvider.FramesFor(new(0.25, 0.5), rate, reader.SampleCount);
        reader.Position = first * format.BlockAlign;
        var preview = new SectionSampleProvider(reader.ToSampleProvider(), frames);
        var buffer = new float[1024];
        var total = 0;
        var firstValue = 0f;
        var lastValue = 0f;
        int read;
        while ((read = preview.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (total == 0) firstValue = buffer[0];
            lastValue = buffer[read - 1];
            total += read;
        }

        check(first == 11025 && frames == 11025 && total == frames * 2 && reader.Position == 22050 * format.BlockAlign
            && firstValue is > 0.124f and < 0.126f && lastValue is > 0.249f and < 0.251f,
            "A stereo WAV preview seeks to the selected frame and stops at the exclusive section end");
        check(SectionSampleProvider.FramesFor(new(0.9, 1.1), rate, rate) == (39690, 4410),
            "Preview clips a section endpoint to the real WAV length");
        check(SectionSampleProvider.FramesFor(new(0.001, 0.01), rate, rate) == (45, 396),
            "Fractional endpoints are rounded to the first frame inside the section");
        try
        {
            SectionSampleProvider.FramesFor(new(1, 2), rate, rate);
            throw new InvalidOperationException("Out-of-bounds section unexpectedly enabled playback.");
        }
        catch (ArgumentException)
        {
            check(true, "Sections beyond the WAV length are rejected");
        }
    }
}
