using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class BeatOverlaySampleProvider(ISampleProvider source, BeatEvent[] beats, long startFrame = 0) : ISampleProvider
{
    private readonly BeatClickSounds _sounds = new(source.WaveFormat.SampleRate);
    private readonly (long Frame, bool Downbeat)[] _events = beats
        .Select(beat => ((long)Math.Round(beat.Seconds * source.WaveFormat.SampleRate), beat.IsDownbeat)).ToArray();
    private long _samplesRead = checked(startFrame * source.WaveFormat.Channels);
    private float _clickVolume = 0.8f;
    private int _eventIndex;

    public WaveFormat WaveFormat => source.WaveFormat;

    internal float ClickVolume
    {
        get => Volatile.Read(ref _clickVolume);
        set => Volatile.Write(ref _clickVolume, Math.Clamp(value, 0f, 1f));
    }

    internal static long StartFrame(double seconds, int sampleRate, long totalFrames) =>
        (long)Math.Clamp(Math.Ceiling(seconds * sampleRate), 0, Math.Max(0, totalFrames - 1));

    internal void RestartAt(long frame)
    {
        _samplesRead = checked(frame * WaveFormat.Channels);
        // Locate the preceding click, which can still be sounding at the loop start.
        var low = 0;
        var high = _events.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (_events[middle].Frame <= frame)
                low = middle + 1;
            else
                high = middle;
        }
        _eventIndex = Math.Max(0, low - 1);
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var read = source.Read(buffer, offset, count);
        var channels = WaveFormat.Channels;
        var clickGain = ClickVolume * 0.35f;
        for (var i = 0; i < read; i++)
        {
            var frame = (_samplesRead + i) / channels;
            while (_eventIndex + 1 < _events.Length && _events[_eventIndex + 1].Frame <= frame)
                _eventIndex++;

            var click = 0f;
            if (_eventIndex < _events.Length)
            {
                var beat = _events[_eventIndex];
                var at = frame - beat.Frame;
                var sound = _sounds.Get(beat.Downbeat);
                if (at >= 0 && at < sound.Length)
                    click = sound[at] / 32768f;
            }

            // Give the mix headroom and keep one click sample across every channel of a frame.
            buffer[offset + i] = Math.Clamp(buffer[offset + i], -1f, 1f) * 0.72f + click * clickGain;
        }

        _samplesRead += read;
        return read;
    }
}
