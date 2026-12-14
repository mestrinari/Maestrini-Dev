using System.IO;
using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor;

internal sealed record StemWaveform(double Duration, StemWaveform.Peak[] Peaks)
{
    internal readonly record struct Peak(float Minimum, float Maximum);

    internal static StemWaveform Read(string path, int width, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, 2048);
        token.ThrowIfCancellationRequested();
        using var reader = new WaveFileReader(path);
        if (reader.WaveFormat.SampleRate <= 0 || reader.BlockAlign <= 0 || reader.WaveFormat.Channels <= 0)
            throw new InvalidDataException("Cabeçalho WAV inválido para leitura de forma de onda.");
        var channels = reader.WaveFormat.Channels;
        var frames = reader.Length / reader.BlockAlign;
        var peaks = new Peak[(int)Math.Min(width, frames)];
        if (frames == 0) return new StemWaveform(0, peaks);

        var samples = reader.ToSampleProvider();
        var block = new float[4096 * channels];
        var cursor = 0L;
        var bucket = 0;
        var boundary = (frames + peaks.Length - 1) / peaks.Length;
        var low = 0f;
        var high = 0f;
        while (cursor < frames)
        {
            token.ThrowIfCancellationRequested();
            var read = samples.Read(block, 0, (int)Math.Min(4096, frames - cursor) * channels);
            if (read == 0 || read % channels != 0)
                throw new InvalidDataException("O WAV terminou antes da duração declarada.");

            for (var sample = 0; sample < read;)
            {
                for (var channel = 0; channel < channels; channel++)
                {
                    var value = block[sample++];
                    if (float.IsFinite(value))
                    {
                        low = Math.Min(low, value);
                        high = Math.Max(high, value);
                    }
                }

                if (++cursor != boundary) continue;
                peaks[bucket++] = new Peak(Math.Max(-1, low), Math.Min(1, high));
                boundary = ((bucket + 1L) * frames + peaks.Length - 1) / peaks.Length;
                low = high = 0;
            }
        }
        return new StemWaveform((double)frames / reader.WaveFormat.SampleRate, peaks);
    }
}
