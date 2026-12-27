using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class BeatPreviewMarkerChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var initial = new BeatPreviewMarkers(0, 10, false);
        var start = initial.MarkStart(3, 9.99);
        check(start == new BeatPreviewMarkers(3, 10, false) && initial.Start == 0,
            "Marking a start preserves the previous end and leaves repeat off");
        var loop = start!.Value.MarkEnd(5, 10);
        check(loop == new BeatPreviewMarkers(3, 5, true), "Marking a valid end enables repeat");

        check(loop!.Value.MarkStart(5, 9.99) is null && loop.Value.MarkEnd(3.05, 10) is null,
            "Markers reject reversed and shorter-than-minimum intervals");
        check(initial.MarkStart(10, 9.99) is null && initial.MarkEnd(11, 10) is null
            && initial.MarkStart(double.NaN, 9.99) is null,
            "Markers reject unavailable or out-of-recording positions");
        check(start.Value.MarkEnd(3.1, 10) is { Repeat: true }, "A loop exactly at the minimum duration can be marked");

        var playback = new BeatPreviewPosition(48000, 8, 4 * 48000, 2 * 48000, 0.75, 10);
        var afterWrap = playback.OriginalSecondsAt(3L * 48000 * 8);
        check(start.Value.MarkEnd(afterWrap, 10) == new BeatPreviewMarkers(3, 3.75, true),
            "A marker made after a slow loop wrap uses the original recording time");
    }
}
