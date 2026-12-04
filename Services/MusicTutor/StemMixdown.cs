using System.IO;
using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor;

internal static class StemMixdown
{
    internal sealed record Result(double Duration, float Peak);

    internal static Result Export(StemMixerSession session, string destination, CancellationToken token,
        IProgress<int>? progress = null)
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
        if (mixer.TotalFrames == 0)
            throw new InvalidDataException("A sessão não contém áudio para exportar.");
        if (mixer.TotalFrames > (uint.MaxValue - 1024L) / mixer.WaveFormat.BlockAlign)
            throw new InvalidDataException("A mixagem ultrapassa o limite do formato WAV.");
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".panda-mix-{Guid.NewGuid():N}.tmp");
        try
        {
            Result result;
            using (var writer = new WaveFileWriter(temporary, mixer.WaveFormat))
                result = Measure(mixer, token, progress, writer);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
            return result;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
    internal static Result Measure(StemMixerSession session, CancellationToken token, IProgress<int>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        using var mixer = new StemMixer(session);
        return Measure(mixer, token, progress, null);
    }

    private static Result Measure(StemMixer mixer, CancellationToken token, IProgress<int>? progress, WaveFileWriter? writer)
    {
        if (mixer.TotalFrames == 0)
            throw new InvalidDataException("A sessão não contém áudio.");
        var buffer = new float[8192];
        var frames = 0L;
        var peak = 0f;
        var previousPercent = -1;
        while (frames < mixer.TotalFrames)
        {
            token.ThrowIfCancellationRequested();
            var samples = mixer.Read(buffer, 0, buffer.Length);
            if (samples == 0) throw new EndOfStreamException("A mixagem terminou antes do esperado.");
            writer?.WriteSamples(buffer, 0, samples);
            peak = Math.Max(peak, mixer.TakePeak());
            frames += samples / mixer.WaveFormat.Channels;
            var percent = (int)(frames * 100 / mixer.TotalFrames);
            if (percent == previousPercent) continue;
            previousPercent = percent;
            progress?.Report(percent);
        }
        token.ThrowIfCancellationRequested();
        return new Result((double)frames / mixer.WaveFormat.SampleRate, peak);
    }
}
