using MaestriniDev.Services.MusicTutor.Rhythm;
using NAudio.Wave;

internal static class BeatOverlayChecks
{
    internal static void Run(Action<bool, string> check)
    {
        const int rate = 48000;
        const int length = rate;
        var source = new StereoSignal(rate, length);
        var overlay = new BeatOverlaySampleProvider(source,
            [new(0.1, false, null), new(0.3, true, null), new(2, true, null)]);
        var output = new float[length * 2 + 8];
        var offset = 2;
        int read;
        while ((read = overlay.Read(output, offset, Math.Min(113, output.Length - offset))) > 0) offset += read;

        check(offset == length * 2 + 2 && output[0] == 0 && output[1] == 0
            && output[offset..].All(sample => sample == 0) && overlay.WaveFormat.Channels == 2,
            "The live click mix preserves source length, stereo and buffer offsets");

        float ChannelAt(int frame, int channel) => output[2 + frame * 2 + channel];
        float LeftPeak(int start, int frames) => Enumerable.Range(start, frames)
            .Max(frame => Math.Abs(ChannelAt(frame, 0) - 0.36f));

        check(LeftPeak(0, 4800) < 1e-6 && LeftPeak(4800, 2400) > 0.05f
            && LeftPeak(7200, 7200) < 1e-6 && LeftPeak(14400, 2400) > 0.1f,
            "The live mix starts each click at the detected frame using the source sample rate");
        check(Enumerable.Range(4790, 2450).All(frame =>
            Math.Abs(ChannelAt(frame, 0) - ChannelAt(frame, 1) - 0.54f) < 1e-6),
            "Both channels receive the same click even when a read splits a stereo frame");

        check(LeftPeak(14400, 2400) > LeftPeak(4800, 2400) * 1.7
            && output.All(sample => Math.Abs(sample) < 1),
            "The downbeat is stronger and the blend leaves headroom");

        var start = BeatOverlaySampleProvider.StartFrame(0.105, rate, length);
        var resumed = new BeatOverlaySampleProvider(new StereoSignal(rate, length - (int)start),
            [new(0.1, false, null), new(0.3, true, null)], start);
        var preview = new float[512];
        var first = resumed.Read(preview, 0, 128);
        check(start == 5040 && first == 128
            && preview[..first].SequenceEqual(output[(2 + (int)start * 2)..(2 + (int)start * 2 + first)]),
            "Starting mid-click keeps the original phase and timeline");

        resumed.ClickVolume = 0;
        var muted = resumed.Read(preview, 0, 128);
        check(muted == 128 && Enumerable.Range(0, muted).All(index =>
            Math.Abs(preview[index] - (index % 2 == 0 ? 0.36f : -0.18f)) < 1e-6),
            "Muting the click during playback leaves the source level intact");
        resumed.ClickVolume = 1;
        var unmuted = resumed.Read(preview, 0, 128);
        check(unmuted == 128 && preview[..unmuted].Any(sample => Math.Abs(sample - 0.36f) > 0.02f
            && Math.Abs(sample + 0.18f) > 0.02f) && preview[..unmuted].All(sample => Math.Abs(sample) < 1),
            "Restoring the click volume takes effect on the next audio buffer");

        check(BeatOverlaySampleProvider.StartFrame(2, rate, length) == length - 1
            && BeatOverlaySampleProvider.StartFrame(-1, rate, length) == 0,
            "Preview start is clamped to the available source frames");
    }

    private sealed class StereoSignal(int sampleRate, int frames) : ISampleProvider
    {
        private int _position;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);

        public int Read(float[] buffer, int offset, int count)
        {
            var length = Math.Min(count, frames * 2 - _position);
            for (var i = 0; i < length; i++)
                buffer[offset + i] = (_position + i) % 2 == 0 ? 0.5f : -0.25f;
            _position += length;
            return length;
        }
    }
}
