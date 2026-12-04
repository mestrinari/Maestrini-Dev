using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Services.MusicTutor;

internal sealed record StemLoopRegion(double Start, double End)
{
    internal StemLoopFrames Resolve(StemMixer mixer)
    {
        var duration = (double)mixer.TotalFrames / mixer.WaveFormat.SampleRate;
        if (!double.IsFinite(Start) || !double.IsFinite(End) || Start < 0 || End > duration || Start >= End)
            throw new ArgumentException("Escolha início e fim do loop dentro da mixagem.");
        var (first, count) = LoopSampleProvider.GetRange(Start, End, mixer.WaveFormat, mixer.TotalFrames);
        return new StemLoopFrames(first, count);
    }
}

internal readonly record struct StemLoopFrames(long First, long Count)
{
    internal long End => First + Count;
    internal long StartAt(long requested) => requested >= First && requested < End ? requested : First;
    internal long PositionAfter(long start, long played) => First + ((start - First + played) % Count);
}
