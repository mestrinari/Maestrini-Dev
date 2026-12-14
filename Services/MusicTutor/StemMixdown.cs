using System.IO;
using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor;

internal static class StemMixdown
{
    internal enum Encoding { Float32, Pcm16, Pcm24 }

    internal sealed record Result(double Duration, float Peak, double? NormalizedPeak = null, double? GainDb = null);

    internal static bool ValidTarget(int? target) => target is null or -1 or -3 or -6;

    private static double NormalizationGain(float peak, int target)
    {
        if (!float.IsFinite(peak)) throw new InvalidDataException("A mixagem contém amostras inválidas.");
        return peak == 0 ? 1 : Math.Pow(10, target / 20d) / peak;
    }

    private static Result WithNormalization(Result original, double gain) => original with
    {
        NormalizedPeak = original.Peak * gain,
        GainDb = 20 * Math.Log10(gain)
    };

    private static StemLoopFrames RenderRange(StemMixer mixer, StemLoopRegion? region)
    {
        if (mixer.TotalFrames == 0)
            throw new InvalidDataException("A sessão não contém áudio.");
        return region?.Resolve(mixer) ?? new StemLoopFrames(0, mixer.TotalFrames);
    }

    internal static Result Export(StemMixerSession session, string destination, CancellationToken token,
        IProgress<int>? progress = null, Encoding encoding = Encoding.Float32, StemLoopRegion? region = null, int? normalizeDb = null)
    {
        token.ThrowIfCancellationRequested();
        session.Validate();
        if (!ValidTarget(normalizeDb)) throw new ArgumentOutOfRangeException(nameof(normalizeDb));
        destination = Path.GetFullPath(destination);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(Path.GetExtension(destination), ".wav", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Use a extensão .wav para a mixagem.");
        if (session.Tracks.Any(track => string.Equals(Path.GetFullPath(track.Path), destination, comparison)))
            throw new InvalidDataException("Escolha um arquivo diferente dos WAVs da sessão.");

        using var mixer = new StemMixer(session);
        var range = RenderRange(mixer, region);
        var format = encoding switch
        {
            Encoding.Float32 => mixer.WaveFormat,
            Encoding.Pcm16 => new WaveFormat(mixer.WaveFormat.SampleRate, 16, 2),
            Encoding.Pcm24 => new WaveFormat(mixer.WaveFormat.SampleRate, 24, 2),
            _ => throw new ArgumentOutOfRangeException(nameof(encoding))
        };
        if (range.Count > (int.MaxValue - 1024L) / format.BlockAlign)
            throw new InvalidDataException("A mixagem ultrapassa o limite de 2 GiB do formato WAV.");
        Result? analysis = null;
        double? gain = null;
        if (normalizeDb is int target)
        {
            analysis = Render(mixer, range, token, progress, null, progressEnd: 50);
            gain = NormalizationGain(analysis.Peak, target);
        }

        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".panda-mix-{Guid.NewGuid():N}.tmp");
        try
        {
            Result result;
            using (var writer = new WaveFileWriter(temporary, format))
                result = Render(mixer, range, token, progress, writer, gain, progressStart: gain.HasValue ? 50 : 0);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
            return analysis is not null && gain is double factor ? WithNormalization(analysis, factor) : result;
        }
        finally
        {
            try
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
    internal static Result Measure(StemMixerSession session, CancellationToken token, IProgress<int>? progress = null,
        StemLoopRegion? region = null, int? normalizeDb = null)
    {
        token.ThrowIfCancellationRequested();
        if (!ValidTarget(normalizeDb)) throw new ArgumentOutOfRangeException(nameof(normalizeDb));
        using var mixer = new StemMixer(session);
        var result = Render(mixer, RenderRange(mixer, region), token, progress, null);
        return normalizeDb is int target ? WithNormalization(result, NormalizationGain(result.Peak, target)) : result;
    }

    private static Result Render(StemMixer mixer, StemLoopFrames range, CancellationToken token, IProgress<int>? progress,
        WaveFileWriter? writer, double? gain = null, int progressStart = 0, int progressEnd = 100)
    {
        mixer.SeekFrame(range.First);
        var buffer = new float[8192];
        var bytesPerSample = writer?.WaveFormat.Encoding == WaveFormatEncoding.Pcm ? writer.WaveFormat.BitsPerSample / 8 : 0;
        var pcm = bytesPerSample > 0 ? new byte[buffer.Length * bytesPerSample] : null;
        var channels = mixer.WaveFormat.Channels;
        var frames = 0L;
        var peak = 0f;
        var previousPercent = -1;
        while (frames < range.Count)
        {
            token.ThrowIfCancellationRequested();
            var requested = (int)Math.Min(buffer.Length / channels, range.Count - frames) * channels;
            var samples = gain.HasValue ? mixer.ReadUnclipped(buffer, 0, requested) : mixer.Read(buffer, 0, requested);
            if (samples == 0) throw new EndOfStreamException("A mixagem terminou antes do esperado.");
            if (writer is not null)
            {
                if (gain is double factor)
                {
                    for (var sample = 0; sample < samples; sample++)
                    {
                        var value = buffer[sample] * factor;
                        if (!double.IsFinite(value)) throw new InvalidDataException("A mixagem contém amostras inválidas.");
                        buffer[sample] = (float)Math.Clamp(value, -1, 1);
                    }
                }
                if (pcm is null) writer.WriteSamples(buffer, 0, samples);
                else WritePcm(writer, buffer, samples, pcm, bytesPerSample);
            }

            peak = Math.Max(peak, mixer.TakePeak());
            frames += samples / channels;
            var percent = progressStart + (int)(frames * (progressEnd - progressStart) / range.Count);
            if (percent == previousPercent) continue;
            previousPercent = percent;
            progress?.Report(percent);
        }
        token.ThrowIfCancellationRequested();
        return new Result((double)frames / mixer.WaveFormat.SampleRate, peak);
    }

    private static void WritePcm(WaveFileWriter writer, float[] samples, int count, byte[] bytes, int bytesPerSample)
    {
        var scale = 1 << (bytesPerSample * 8 - 1);
        for (var sample = 0; sample < count; sample++)
        {
            var offset = sample * bytesPerSample;
            var value = float.IsFinite(samples[sample]) ? (int)MathF.Round(samples[sample] * scale) : 0;
            value = Math.Clamp(value, -scale, scale - 1);
            bytes[offset] = (byte)value;
            bytes[offset + 1] = (byte)(value >> 8);
            if (bytesPerSample == 3) bytes[offset + 2] = (byte)(value >> 16);
        }
        writer.Write(bytes, 0, count * bytesPerSample);
    }
}
