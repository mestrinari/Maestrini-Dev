using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class BeatOverlaySampleProvider(ISampleProvider source, BeatEvent[] beats) : ISampleProvider
{
    private readonly BeatClickSounds _sounds = new(source.WaveFormat.SampleRate);
    private readonly (long Frame, bool Downbeat)[] _events = beats
        .Select(beat => ((long)Math.Round(beat.Seconds * source.WaveFormat.SampleRate), beat.IsDownbeat)).ToArray();
    private long _samplesRead;
    private int _eventIndex;

    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        var read = source.Read(buffer, offset, count);
        var channels = WaveFormat.Channels;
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
            buffer[offset + i] = Math.Clamp(buffer[offset + i], -1f, 1f) * 0.72f + click * 0.28f;
        }

        _samplesRead += read;
        return read;
    }
}
