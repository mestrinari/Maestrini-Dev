using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class BeatCountInSampleProvider(ISampleProvider source, int framesPerPulse, Func<float> clickVolume) : ISampleProvider
{
    internal const int Pulses = 4;
    private readonly BeatClickSounds _sounds = new(source.WaveFormat.SampleRate);
    private readonly long _prefixSamples = checked((long)framesPerPulse * Pulses * source.WaveFormat.Channels);
    private long _position;

    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        var prefix = (int)Math.Min(count, _prefixSamples - _position);
        if (prefix == 0) return source.Read(buffer, offset, count);

        var channels = WaveFormat.Channels;
        var gain = clickVolume() * 0.35f;
        for (var i = 0; i < prefix; i++)
        {
            var frame = (_position + i) / channels;
            var pulse = frame / framesPerPulse;
            var index = frame % framesPerPulse;
            var sound = _sounds.Get(pulse == 0);
            buffer[offset + i] = index < sound.Length ? sound[index] / 32768f * gain : 0;
        }
        _position += prefix;

        return prefix == count ? prefix : prefix + source.Read(buffer, offset + prefix, count - prefix);
    }

    internal static int EstimatePulseFrames(BeatEvent[] beats, double previewStart, int sampleRate, double playbackRate)
    {
        // Inputs are in preview time. Compare plausible intervals in the original timeline.
        var nearby = beats.Zip(beats.Skip(1), (left, right) =>
            (Length: right.Seconds - left.Seconds, Midpoint: (right.Seconds + left.Seconds) / 2))
            .Where(interval => interval.Length * playbackRate is >= 0.2 and <= 2.0)
            .OrderBy(interval => Math.Abs(interval.Midpoint - previewStart))
            .Take(5).Select(interval => interval.Length).Order().ToArray();
        var seconds = nearby.Length switch
        {
            0 => 0.5 / playbackRate,
            _ => (nearby[(nearby.Length - 1) / 2] + nearby[nearby.Length / 2]) / 2
        };
        return Math.Max(1, (int)Math.Round(seconds * sampleRate));
    }
}
