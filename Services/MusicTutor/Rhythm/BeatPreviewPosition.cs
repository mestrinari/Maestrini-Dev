namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal readonly record struct BeatPreviewPosition(int SampleRate, int BytesPerFrame, long StartFrame,
    long LoopFrames, double PlaybackRate, double OriginalDuration, int CountInFramesPerPulse = 0)
{
    internal int CountInPulseAt(long playedBytes)
    {
        if (CountInFramesPerPulse <= 0) return 0;
        var pulse = Math.Max(0, playedBytes) / BytesPerFrame / CountInFramesPerPulse + 1;
        return pulse <= BeatCountInSampleProvider.Pulses ? (int)pulse : 0;
    }

    internal double OriginalSecondsAt(long playedBytes)
    {
        var prefixFrames = (long)CountInFramesPerPulse * BeatCountInSampleProvider.Pulses;
        var framesPlayed = Math.Max(0, Math.Max(0, playedBytes) / BytesPerFrame - prefixFrames);
        if (LoopFrames > 0) framesPlayed %= LoopFrames;
        var originalTime = (StartFrame + framesPlayed) / (double)SampleRate * PlaybackRate;
        return Math.Min(originalTime, OriginalDuration);
    }
}
