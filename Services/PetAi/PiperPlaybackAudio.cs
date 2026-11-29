using System.IO;
using NAudio.Wave;

namespace MaestriniDev.Services.PetAi;

internal sealed class PiperPlaybackAudio : IDisposable
{
    public const int FrameMilliseconds = 32;
    private readonly Stream _stream;
    public WaveFileReader Reader { get; }
    public double[] Levels { get; }

    private PiperPlaybackAudio(Stream stream, WaveFileReader reader, double[] levels)
    {
        _stream = stream;
        Reader = reader;
        Levels = levels;
    }

    public static PiperPlaybackAudio Prepare(Stream audio, CancellationToken cancellationToken)
    {
        WaveFileReader? reader = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            reader = new WaveFileReader(audio);
            var samples = reader.ToSampleProvider();
            var size = Math.Max(1, samples.WaveFormat.SampleRate * FrameMilliseconds / 1000)
                * samples.WaveFormat.Channels;
            var buffer = new float[size];
            var levels = new List<double>();
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var count = samples.Read(buffer, 0, buffer.Length);
                if (count == 0)
                    break;

                double energy = 0;
                for (var index = 0; index < count; index++)
                    energy += buffer[index] * buffer[index];
                var rms = Math.Sqrt(energy / count);
                levels.Add(Math.Clamp((rms - 0.015) * 5, 0, 1));
            }

            cancellationToken.ThrowIfCancellationRequested();
            reader.Position = 0;
            return new PiperPlaybackAudio(audio, reader, levels.ToArray());
        }
        catch
        {
            try { reader?.Dispose(); }
            finally { audio.Dispose(); }
            throw;
        }
    }

    public void Dispose()
    {
        try { Reader.Dispose(); }
        finally { _stream.Dispose(); }
    }
}
