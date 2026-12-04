using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class LoopSampleProvider : ISampleProvider
{
    internal const double MinimumDurationSeconds = 0.1;
    private readonly ISampleProvider _source;
    private readonly Action _rewind;
    private readonly long _samplesPerLoop;
    private long _remaining;
    private bool _sourceEnded;

    internal LoopSampleProvider(ISampleProvider source, long frames, Action rewind, long? initialFrames = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);
        _source = source;
        _rewind = rewind;
        if (initialFrames is long initial && (initial < 1 || initial > frames))
            throw new ArgumentOutOfRangeException(nameof(initialFrames));
        _samplesPerLoop = checked(frames * source.WaveFormat.Channels);
        _remaining = checked((initialFrames ?? frames) * source.WaveFormat.Channels);
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        var written = 0;
        while (written < count && !_sourceEnded)
        {
            if (_remaining == 0)
            {
                _rewind();
                _remaining = _samplesPerLoop;
            }

            var read = _source.Read(buffer, offset + written, (int)Math.Min(_remaining, count - written));
            if (read == 0)
            {
                _sourceEnded = true;
                break;
            }

            written += read;
            _remaining -= read;
        }
        return written;
    }

    internal static (long First, long Count) GetRange(double start, double end, WaveFormat format, long totalFrames)
    {
        var range = SectionSampleProvider.FramesFor(new StructuralSection(start, end), format.SampleRate, totalFrames);
        if (range.Count < (long)Math.Ceiling(format.SampleRate * MinimumDurationSeconds))
            throw new ArgumentException("Escolha um trecho de pelo menos 0,1 s para repetir.");
        return range;
    }
}
