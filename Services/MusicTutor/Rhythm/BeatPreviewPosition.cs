namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal readonly record struct BeatPreviewPosition(int SampleRate, int BytesPerFrame, long StartFrame,
    long LoopFrames, double PlaybackRate, double OriginalDuration)
{
    internal double OriginalSecondsAt(long playedBytes)
    {
        var framesPlayed = Math.Max(0, playedBytes) / BytesPerFrame;
        if (LoopFrames > 0) framesPlayed %= LoopFrames;
        var originalTime = (StartFrame + framesPlayed) / (double)SampleRate * PlaybackRate;
        return Math.Min(originalTime, OriginalDuration);
    }
}
