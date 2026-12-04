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
            var samples = Enumerable.Range(0, rate).Select(i => (i < 3200 ? 0.2f : 0.8f) * (i % 2 == 0 ? 1 : -1)).ToArray();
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
            check(opened.Loop == session.Loop && opened.ShouldRepeat && opened.ExportSettings == StemExportSettings.Default,
                "Older sessions with loop markers retain repeat and the original WAV export defaults");

            var preferences = session with
            {
                RepeatLoop = false,
                LoopEndsAtMixEnd = true,
                Export = new StemExportSettings(true, StemMixdown.Encoding.Pcm24, -3)
            };
            await preferences.SaveAsync(sessionPath);
            var continued = await StemMixerSession.LoadAsync(sessionPath);
            check(continued.Loop == preferences.Loop && !continued.ShouldRepeat && continued.LoopEndsAtMixEnd
                && continued.ExportSettings == preferences.Export,
                "Sessions save loop markers and export preferences while repeat is switched off");

            await session.SaveAsync(sessionPath);

            var older = JsonNode.Parse(await File.ReadAllTextAsync(sessionPath))!.AsObject();
            older.Remove("loop");
            older.Remove("repeatLoop");
            older.Remove("loopEndsAtMixEnd");
            older.Remove("export");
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

            var excerpt = new StemLoopRegion(0.2, 0.6);
            var frames = excerpt.Resolve(mixer);
            mixer.SeekFrame(frames.First);
            var reference = new float[frames.Count * 2];
            mixer.Read(reference, 0, reference.Length);
            foreach (var (encoding, bits) in new[] { (StemMixdown.Encoding.Pcm16, 16), (StemMixdown.Encoding.Pcm24, 24) })
            {
                var file = Path.Combine(folder.FullName, $"excerpt-{bits}.wav");
                var excerptResult = StemMixdown.Export(session, file, default, encoding: encoding, region: excerpt);
                using var pcm = new WaveFileReader(file);
                var decoded = new float[reference.Length];
                var written = pcm.ToSampleProvider().Read(decoded, 0, decoded.Length);
                var maxError = decoded.Zip(reference, (actual, expected) => Math.Abs(actual - expected)).Max();
                check(pcm.WaveFormat is { Encoding: WaveFormatEncoding.Pcm, Channels: 2, SampleRate: rate }
                    && pcm.WaveFormat.BitsPerSample == bits && written == reference.Length
                    && pcm.Length == frames.Count * pcm.WaveFormat.BlockAlign
                    && excerptResult.Duration == (double)frames.Count / rate
                    && maxError <= 1 / Math.Pow(2, bits - 1),
                    $"The {bits}-bit PCM excerpt starts at zero and preserves the selected stereo frames within one quantization step");
            }
            var quiet = StemMixdown.Measure(session, default, region: new StemLoopRegion(0.15, 0.25));
            check(quiet.Duration == 0.1 && quiet.Peak is > 0.39f and < 0.41f && measured.Peak > 1,
                "Peak measurement follows the selected excerpt and skips louder audio outside it");

            var history = new StemTimingHistory(mixer);
            var timing = mixer.GetTiming(0) with { FadeIn = 4d / rate, FadeOut = 4d / rate };
            history.Apply(0, timing);
            float[] envelopeSamples = new float[10];
            mixer.Seek(0.15);
            mixer.Read(envelopeSamples, 0, envelopeSamples.Length);
            var reach = 0.2f * MathF.Pow(10, 6f / 20);
            check(envelopeSamples[0] == 0 && Math.Abs(envelopeSamples[2] + 0.25f * reach) < 1e-6
                && Math.Abs(envelopeSamples[8] - reach) < 1e-6,
                "Fade-in applies at the start of the edited clip rather than at timeline zero");

            mixer.SeekFrame(mixer.TotalFrames - 2);
            mixer.Read(envelopeSamples, 0, 4);
            check(envelopeSamples[0] is > 0.39f and < 0.41f && envelopeSamples[2] == 0,
                "Fade-out is applied when seeking to the end and ends at silence");

            history.Undo();
            var reverted = mixer.GetTiming(0);
            history.Redo();
            check(reverted.FadeIn == 0 && reverted.FadeOut == 0 && mixer.GetTiming(0) == timing,
                "Undo and redo restore both fades as part of the track edit");

            var faded = mixer.CaptureSession(0, true, 200, "default");
            await faded.SaveAsync(sessionPath);
            var restoredFades = await StemMixerSession.LoadAsync(sessionPath);
            var fadedPath = Path.Combine(folder.FullName, "faded.wav");
            StemMixdown.Export(restoredFades, fadedPath, default);
            using (var rendered = new WaveFileReader(fadedPath))
            {
                var expected = new float[mixer.TotalFrames * 2];
                var actual = new float[expected.Length];
                mixer.Seek(0);
                mixer.Read(expected, 0, expected.Length);
                check(restoredFades.Tracks[0].FadeIn == timing.FadeIn && restoredFades.Tracks[0].FadeOut == timing.FadeOut
                    && rendered.ToSampleProvider().Read(actual, 0, actual.Length) == actual.Length
                    && expected.SequenceEqual(actual), "Saved fades are reapplied exactly to the exported WAV");
            }

            var compatibility = JsonNode.Parse(await File.ReadAllTextAsync(sessionPath))!.AsObject();
            compatibility["tracks"]![0]!.AsObject().Remove("fadeIn");
            compatibility["tracks"]![0]!.AsObject().Remove("fadeOut");
            await File.WriteAllTextAsync(sessionPath, compatibility.ToJsonString());
            var legacy = await StemMixerSession.LoadAsync(sessionPath);
            check(legacy.Tracks[0] is { FadeIn: 0, FadeOut: 0 }, "Older sessions load with both fades disabled");

            try
            {
                history.Apply(0, timing with { FadeIn = 0.5, FadeOut = 0.5 });
                throw new InvalidOperationException("Expected overlapping fades to be rejected.");
            }
            catch (ArgumentOutOfRangeException)
            {
                check(mixer.GetTiming(0) == timing, "Overlapping fades do not change the applied track edit");
            }

            var normalizedPath = Path.Combine(folder.FullName, "normalizado.wav");
            var normalized = StemMixdown.Export(restoredFades, normalizedPath, default, normalizeDb: -3);
            var estimation = StemMixdown.Measure(restoredFades, default, normalizeDb: -3);
            using (var rendered = new WaveFileReader(normalizedPath))
            {
                var raw = new float[mixer.TotalFrames * 2];
                var actual = new float[raw.Length];
                mixer.Seek(0);
                mixer.ReadUnclipped(raw, 0, raw.Length);
                var factor = Math.Pow(10, -3d / 20) / raw.Select(Math.Abs).Max();
                rendered.ToSampleProvider().Read(actual, 0, actual.Length);
                var error = actual.Zip(raw, (output, input) => Math.Abs(output - input * factor)).Max();
                check(normalized == estimation && normalized.Peak > 1
                    && Math.Abs(actual.Select(Math.Abs).Max() - Math.Pow(10, -3d / 20)) < 1e-6 && error < 1e-6,
                    "Peak normalization is computed before clipping and keeps the same gain for the entire mix");
            }

            var silent = session with { Tracks = [session.Tracks[0] with { Muted = true }] };
            var silence = StemMixdown.Measure(silent, default, normalizeDb: -6);
            check(silence is { Peak: 0, NormalizedPeak: 0, GainDb: 0 },
                "A silent mix retains silence and does not divide by zero during normalization");

            var before = await File.ReadAllBytesAsync(target);
            using var canceled = new CancellationTokenSource();
            try
            {
                StemMixdown.Export(session, target, canceled.Token, new CancelOnProgress(canceled), normalizeDb: -1);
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
        public void Report(int value)
        {
            if (value > 50) source.Cancel();
        }
    }
}
