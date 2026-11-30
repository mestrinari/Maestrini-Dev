using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class BeatPreviewPositionChecks
{
    internal static void Run(Action<bool, string> check)
    {
        const int rate = 44100;
        const int frameBytes = 8;
        const long bytesPerSecond = rate * frameBytes;
        var normal = new BeatPreviewPosition(rate, frameBytes, 2L * rate, 0, 1, 12);
        check(normal.OriginalSecondsAt(0) == 2 && normal.OriginalSecondsAt(3 * bytesPerSecond) == 5,
            "Preview position starts at the selected source time and follows played frames");

        var slow = new BeatPreviewPosition(rate, frameBytes, 4L * rate, 0, 0.75, 12);
        check(slow.OriginalSecondsAt(0) == 3 && slow.OriginalSecondsAt(2 * bytesPerSecond) == 4.5,
            "A slower preview reports position in the original recording");

        var loop = new BeatPreviewPosition(rate, frameBytes, 4L * rate, 2L * rate, 0.75, 12);
        check(loop.OriginalSecondsAt(2 * bytesPerSecond) == 3
            && loop.OriginalSecondsAt(5 * bytesPerSecond) == 3.75
            && loop.OriginalSecondsAt(6 * bytesPerSecond) == 3,
            "The original-time indicator wraps at each A/B loop boundary");

        check(normal.OriginalSecondsAt(-10) == 2 && normal.OriginalSecondsAt(100 * bytesPerSecond) == 12
            && normal.OriginalSecondsAt(frameBytes - 1) == 2,
            "Position clamps to the recording and ignores partial output frames");
    }
}
