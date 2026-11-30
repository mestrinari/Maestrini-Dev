using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class SectionSampleProvider(ISampleProvider source, long frameCount) : ISampleProvider
{
    private long _samplesRemaining = checked(frameCount * source.WaveFormat.Channels);

    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        var requested = (int)Math.Min(_samplesRemaining, count);
        if (requested <= 0) return 0;

        var read = source.Read(buffer, offset, requested);
        _samplesRemaining -= read;
        return read;
    }

    internal static (long First, long Count) FramesFor(StructuralSection section, int sampleRate, long totalFrames)
    {
        if (!double.IsFinite(section.StartSeconds) || !double.IsFinite(section.EndSeconds)
            || section.StartSeconds < 0 || section.EndSeconds <= section.StartSeconds)
            throw new ArgumentException("Intervalo de reprodução inválido.", nameof(section));

        var first = At(section.StartSeconds);
        var end = At(section.EndSeconds);
        if (end <= first)
            throw new ArgumentException("A seção fica fora da duração do áudio.", nameof(section));

        return (first, end - first);

        long At(double seconds) => (long)Math.Min(totalFrames, Math.Ceiling(seconds * sampleRate));
    }
}
