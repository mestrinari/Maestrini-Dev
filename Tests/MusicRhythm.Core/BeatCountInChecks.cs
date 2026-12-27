using MaestriniDev.Services.MusicTutor.Rhythm;
using NAudio.Wave;

internal static class BeatCountInChecks
{
    internal static void Run(Action<bool, string> check)
    {
        const int rate = 8000;
        const int pulseFrames = 4000;
        const int prefixFrames = pulseFrames * 4;
        var source = new ShortSignal(rate);
        var rewinds = 0;
        var loop = new LoopSampleProvider(source, 4, () =>
        {
            rewinds++;
            source.Reset();
        });
        var gain = 0.8f;
        var preview = new BeatCountInSampleProvider(loop, pulseFrames, () => gain);
        var output = new float[prefixFrames * 2 + 16];
        var prefixRead = preview.Read(output, 0, 9001);
        check(prefixRead == 9001 && source.SamplesRead == 0 && rewinds == 0,
            "The count-in does not advance the audio or the loop");

        var remainder = preview.Read(output, prefixRead, output.Length - prefixRead);
        var heardPulses = Enumerable.Range(0, 4).Select(pulse => output
            .AsSpan(pulse * pulseFrames * 2, 100).ToArray().Max(Math.Abs)).ToArray();
        check(remainder == output.Length - prefixRead && heardPulses[0] > heardPulses[1] * 1.7
            && heardPulses.Skip(1).All(amplitude => amplitude > 0.02),
            "The count-in plays four pulses and accents the first");
        check(rewinds == 1 && output.AsSpan(prefixFrames * 2, 8).SequenceEqual(output.AsSpan(prefixFrames * 2 + 8, 8))
            && output[prefixFrames * 2] == 0.2f,
            "A loop repeats the source without starting another count-in");

        gain = 0;
        var muted = new BeatCountInSampleProvider(new ShortSignal(rate), pulseFrames, () => gain);
        var buffer = new float[512];
        check(muted.Read(buffer, 0, buffer.Length) == buffer.Length && buffer.All(value => value == 0),
            "Count-in respects the click volume");

        var slowBeats = new[] { new BeatEvent(0, true, null), new BeatEvent(0.8, false, null),
            new BeatEvent(1.6, false, null), new BeatEvent(2.4, false, null) };
        check(BeatCountInSampleProvider.EstimatePulseFrames(slowBeats, 1.6, rate, 0.75) == 6400
            && BeatCountInSampleProvider.EstimatePulseFrames([new(0, true, null)], 0, rate, 0.75) == 5333,
            "The count-in follows the preview pulse and scales the fallback with playback speed");

        var clock = new BeatPreviewPosition(rate, 8, 16000, pulseFrames * 2, 0.75, 10, pulseFrames);
        check(clock.CountInPulseAt(0) == 1 && clock.CountInPulseAt(3L * pulseFrames * 8) == 4
            && clock.CountInPulseAt(prefixFrames * 8L) == 0
            && clock.OriginalSecondsAt(prefixFrames * 8L - 8) == 1.5
            && clock.OriginalSecondsAt((prefixFrames + pulseFrames) * 8L) == 1.875
            && clock.OriginalSecondsAt((prefixFrames + 2 * pulseFrames) * 8L) == 1.5,
            "The position stays at the start during count-in and wraps at loop boundaries afterward");
    }

    private sealed class ShortSignal(int sampleRate) : ISampleProvider
    {
        private int _position;
        internal int SamplesRead { get; private set; }
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);

        internal void Reset() => _position = 0;

        public int Read(float[] buffer, int offset, int count)
        {
            for (var i = 0; i < count; i++) buffer[offset + i] = 0.2f + _position++ * 0.01f;
            SamplesRead += count;
            return count;
        }
    }
}
