using System.IO;
using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor;

internal static class StemMixdown
{
    internal enum Encoding { Float32, Pcm16, Pcm24 }

    internal sealed record Result(double Duration, float Peak);

    private static StemLoopFrames RenderRange(StemMixer mixer, StemLoopRegion? region)
    {
        if (mixer.TotalFrames == 0)
            throw new InvalidDataException("A sessão não contém áudio.");
        return region?.Resolve(mixer) ?? new StemLoopFrames(0, mixer.TotalFrames);
    }

    internal static Result Export(StemMixerSession session, string destination, CancellationToken token,
        IProgress<int>? progress = null, Encoding encoding = Encoding.Float32, StemLoopRegion? region = null)
    {
        token.ThrowIfCancellationRequested();
        session.Validate();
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
        if (range.Count > (uint.MaxValue - 1024L) / format.BlockAlign)
            throw new InvalidDataException("A mixagem ultrapassa o limite do formato WAV.");
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".panda-mix-{Guid.NewGuid():N}.tmp");
        try
        {
            Result result;
            using (var writer = new WaveFileWriter(temporary, format))
                result = Render(mixer, range, token, progress, writer);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
            return result;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
    internal static Result Measure(StemMixerSession session, CancellationToken token, IProgress<int>? progress = null,
        StemLoopRegion? region = null)
    {
        token.ThrowIfCancellationRequested();
        using var mixer = new StemMixer(session);
        return Render(mixer, RenderRange(mixer, region), token, progress, null);
    }

    private static Result Render(StemMixer mixer, StemLoopFrames range, CancellationToken token, IProgress<int>? progress,
        WaveFileWriter? writer)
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
            var samples = mixer.Read(buffer, 0, requested);
            if (samples == 0) throw new EndOfStreamException("A mixagem terminou antes do esperado.");
            if (writer is not null)
            {
                if (pcm is null) writer.WriteSamples(buffer, 0, samples);
                else WritePcm(writer, buffer, samples, pcm, bytesPerSample);
            }

            peak = Math.Max(peak, mixer.TakePeak());
            frames += samples / channels;
            var percent = (int)(frames * 100 / range.Count);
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
