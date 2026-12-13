using System.Buffers.Binary;
using System.IO;
using NAudio.Wave;

namespace MaestriniDev.Services.PetAi;

internal sealed class PiperPlaybackAudio : IWaveProvider, IDisposable
{
    public const int FrameMilliseconds = 32;
    private readonly Stream _stream;
    private readonly WaveFileReader _reader;
    private readonly long _samplesPerFrame;
    private readonly object _meterLock = new();
    private readonly List<double> _levels = [];
    private long _frameSampleCount;
    private double _frameEnergy;

    private PiperPlaybackAudio(Stream stream, WaveFileReader reader)
    {
        _stream = stream;
        _reader = reader;
        _samplesPerFrame = Math.Max(1, (long)WaveFormat.SampleRate * FrameMilliseconds / 1000) * WaveFormat.Channels;
    }

    public WaveFormat WaveFormat => _reader.WaveFormat;

    public static PiperPlaybackAudio Prepare(Stream audio, CancellationToken cancellationToken)
    {
        WaveFileReader? reader = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            reader = new WaveFileReader(audio);
            var format = reader.WaveFormat;
            if (format.Encoding != WaveFormatEncoding.Pcm || format.BitsPerSample != 16 ||
                format.SampleRate <= 0 || format.Channels <= 0 || format.BlockAlign != format.Channels * sizeof(short))
                throw new InvalidDataException("O Piper retornou um WAV fora do formato PCM de 16 bits.");

            cancellationToken.ThrowIfCancellationRequested();
            return new PiperPlaybackAudio(audio, reader);
        }
        catch
        {
            try { reader?.Dispose(); }
            finally { audio.Dispose(); }
            throw;
        }
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        var read = _reader.Read(buffer, offset, count);
        lock (_meterLock)
        {
            var samples = buffer.AsSpan(offset, read);
            for (var index = 0; index + sizeof(short) <= samples.Length; index += sizeof(short))
            {
                var sample = BinaryPrimitives.ReadInt16LittleEndian(samples[index..]) / 32768.0;
                _frameEnergy += sample * sample;
                if (++_frameSampleCount == _samplesPerFrame)
                {
                    _levels.Add(CurrentLevel());
                    _frameSampleCount = 0;
                    _frameEnergy = 0;
                }
            }
        }
        return read;
    }

    internal async Task<byte[]> CopyWaveBeforePlaybackAsync(CancellationToken cancellationToken)
    {
        var position = _stream.Position;
        try
        {
            _stream.Position = 0;
            var wav = new byte[checked((int)_stream.Length)];
            await _stream.ReadExactlyAsync(wav, cancellationToken).ConfigureAwait(false);
            return wav;
        }
        finally
        {
            _stream.Position = position;
        }
    }

    public double GetLevel(long bytePosition)
    {
        if (bytePosition < 0)
            return 0;

        var frame = bytePosition / sizeof(short) / _samplesPerFrame;
        lock (_meterLock)
        {
            if (frame < _levels.Count)
                return _levels[(int)frame];

            return frame == _levels.Count && _frameSampleCount > 0 ? CurrentLevel() : 0;
        }
    }

    private double CurrentLevel() => Math.Clamp((Math.Sqrt(_frameEnergy / _frameSampleCount) - 0.015) * 5, 0, 1);

    public void Dispose()
    {
        try { _reader.Dispose(); }
        finally { _stream.Dispose(); }
    }
}
