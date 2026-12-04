using System.Text.Json.Nodes;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;
using NAudio.Wave;

internal static class StemMixdownChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        var folder = Directory.CreateTempSubdirectory("panda-mixdown-");
        try
        {
            const int rate = 8000;
            var source = Path.Combine(folder.FullName, "mono.wav");
            var samples = Enumerable.Range(0, rate).Select(i => i < 3200 ? 0.2f : 0.8f).ToArray();
            using (var writer = new WaveFileWriter(source, WaveFormat.CreateIeeeFloatWaveFormat(rate, 1)))
                writer.WriteSamples(samples, 0, samples.Length);

            using var mixer = new StemMixer([new StemMixTrack("Guitarra", source, true) { Pan = -1 }]) { MasterDb = 6 };
            var loop = new StemLoopRegion(0.2, 0.6).Resolve(mixer);
            var start = loop.StartAt(mixer.FrameAt(0.5));
            mixer.SeekFrame(start);
            var player = new LoopSampleProvider(mixer, loop.Count, () => mixer.RewindTo(loop.First), loop.End - start);
            var firstRead = new float[2 * 1000];
            check(player.Read(firstRead, 0, firstRead.Length) == firstRead.Length
                && firstRead[0] == 1 && firstRead[1800] is > 0.39f and < 0.41f
                && loop.PositionAfter(start, 1000) == loop.First + 200
                && loop.StartAt(mixer.FrameAt(0.9)) == loop.First,
                "The loop starts at an internal seek point, wraps without gaps and keeps its playhead aligned");

            mixer.SetTiming(0, 0.1, 0.8, 0.15);
            var session = mixer.CaptureSession(0, true, 200, "default") with { Loop = new StemLoopRegion(0.2, 0.6) };
            var sessionPath = Path.Combine(folder.FullName, "session.pandamix");
            await session.SaveAsync(sessionPath);
            var opened = await StemMixerSession.LoadAsync(sessionPath);
            check(opened.Loop == session.Loop, "A mixer session restores the active loop markers");

            var older = JsonNode.Parse(await File.ReadAllTextAsync(sessionPath))!.AsObject();
            older.Remove("loop");
            await File.WriteAllTextAsync(sessionPath, older.ToJsonString());
            check((await StemMixerSession.LoadAsync(sessionPath)).Loop is null,
                "Sessions saved before the loop feature still load without repeat enabled");

            var target = Path.Combine(folder.FullName, "mix.wav");
            var measured = StemMixdown.Measure(session, default);
            var result = StemMixdown.Export(session, target, default);
            using (var rendered = new WaveFileReader(target))
            {
                var expected = new float[mixer.TotalFrames * 2];
                var actual = new float[expected.Length];
                mixer.Seek(0);
                check(mixer.Read(expected, 0, expected.Length) == expected.Length
                    && rendered.ToSampleProvider().Read(actual, 0, actual.Length) == actual.Length
                    && expected.SequenceEqual(actual)
                    && rendered.WaveFormat.Channels == 2 && rendered.WaveFormat.SampleRate == rate
                    && result == measured && result.Duration == 0.85 && result.Peak > 1 && actual.Max() == 1,
                    "Peak analysis reports clipping before the WAV limit and export matches the full stereo preview");
            }

            var before = await File.ReadAllBytesAsync(target);
            using var canceled = new CancellationTokenSource();
            try
            {
                StemMixdown.Export(session, target, canceled.Token, new CancelOnProgress(canceled));
                throw new InvalidOperationException("Expected export cancellation.");
            }
            catch (OperationCanceledException)
            {
                var after = await File.ReadAllBytesAsync(target);
                check(before.SequenceEqual(after) && !folder.EnumerateFiles("*.tmp").Any(),
                    "Canceling export during rendering preserves the previous WAV and removes the temporary file");
            }

            try
            {
                StemMixdown.Export(session, source, default);
                throw new InvalidOperationException("Expected original stem overwrites to be blocked.");
            }
            catch (InvalidDataException error)
            {
                check(error.Message.Contains("WAVs da sessão"), "WAV export protects the source stems");
            }
        }
        finally { folder.Delete(recursive: true); }
    }

    private sealed class CancelOnProgress(CancellationTokenSource source) : IProgress<int>
    {
        public void Report(int value) => source.Cancel();
    }
}
