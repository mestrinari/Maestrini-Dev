using MaestriniDev.Services.MusicTutor.Rhythm;
using NAudio.Wave;

internal static class LoopPreviewChecks
{
    internal static void Run(Action<bool, string> check)
    {
        const int rate = 48000;
        var source = new SeekableStereoSignal(rate, rate);
        var (first, frames) = LoopSampleProvider.GetRange(0.125, 0.25, source.WaveFormat, rate);
        source.Seek(first);
        var overlay = new BeatOverlaySampleProvider(source, [new(0.1, true, null), new(0.19, false, null)], first);
        var rewinds = 0;
        var loop = new LoopSampleProvider(overlay, frames, () =>
        {
            rewinds++;
            source.Seek(first);
            overlay.RestartAt(first);
        });

        var samples = checked((int)frames * 2);
        var output = new float[2 + samples * 2 + 5];
        var read = loop.Read(output, 2, output.Length - 2);
        check(first == 6000 && frames == 6000 && rewinds == 2 && read == samples * 2 + 5
            && output[..2].All(value => value == 0)
            && output.AsSpan(2, samples).SequenceEqual(output.AsSpan(2 + samples, samples))
            && output.AsSpan(2, 5).SequenceEqual(output.AsSpan(2 + samples * 2, 5)),
            "An A/B loop repeats the audio and clicks sample-for-sample across read boundaries");
        check(output.AsSpan(2, 128).ToArray().Where((_, index) => index % 2 == 0)
                .Any(value => Math.Abs(value - 0.09f) > 0.004),
            "A click already sounding at the A marker retains its phase on every repeat");

        var shortSource = new SeekableStereoSignal(rate, 2);
        var stops = new LoopSampleProvider(shortSource, 5, () => throw new InvalidOperationException("Unexpected rewind."));
        check(stops.Read(new float[16], 0, 16) == 4 && stops.Read(new float[16], 0, 16) == 0,
            "Unexpected end of the audio stops the loop without spinning");

        check(LoopSampleProvider.GetRange(0.75, 1.25, source.WaveFormat, rate) == (36000, 12000),
            "The loop endpoint is clipped to the available duration");
        try
        {
            LoopSampleProvider.GetRange(0.9, 0.91, source.WaveFormat, rate);
            throw new InvalidOperationException("Expected rejection of a tiny loop.");
        }
        catch (ArgumentException)
        {
            check(true, "Loops shorter than the minimum preview duration are rejected");
        }
    }

    private sealed class SeekableStereoSignal(int rate, int frames) : ISampleProvider
    {
        private int _position;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);

        internal void Seek(long frame) => _position = checked((int)frame * 2);

        public int Read(float[] buffer, int offset, int count)
        {
            var length = Math.Min(count, frames * 2 - _position);
            for (var i = 0; i < length; i++)
                buffer[offset + i] = ((_position + i) / 2) / (float)rate;
            _position += length;
            return length;
        }
    }
}
