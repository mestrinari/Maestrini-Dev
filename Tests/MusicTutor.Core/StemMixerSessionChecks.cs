using System.Text.Json.Nodes;
using MaestriniDev.Services.MusicTutor;
using NAudio.Wave;

internal static class StemMixerSessionChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        var root = Directory.CreateTempSubdirectory("panda-mixer-session-");
        try
        {
            var project = Directory.CreateDirectory(Path.Combine(root.FullName, "project")).FullName;
            var audio = Directory.CreateDirectory(Path.Combine(project, "wav")).FullName;
            var wav = Path.Combine(audio, "guitar.wav");
            using (var writer = new WaveFileWriter(wav, WaveFormat.CreateIeeeFloatWaveFormat(48000, 1)))
                writer.WriteSamples([0.2f, 0.4f, 0.6f], 0, 3);

            var path = Path.Combine(project, "working.pandamix");
            using (var mixer = new StemMixer([new StemMixTrack("Guitarra", wav, true) { VolumeDb = -6, Pan = -1, Solo = true }]))
            {
                mixer.SetTiming(0, 1d / 48000, 2d / 48000, 2d / 48000);
                mixer.MasterDb = -3;
                var session = mixer.CaptureSession(2d / 48000, false, 400, "stable");
                await session.SaveAsync(path);
                var before = await File.ReadAllBytesAsync(path);
                try
                {
                    await session.SaveAsync(wav);
                    throw new InvalidOperationException("Expected a WAV destination to be rejected.");
                }
                catch (InvalidDataException)
                {
                    check(File.Exists(wav) && new FileInfo(wav).Length > 12, "Saving a session requires its own extension and leaves WAV paths intact");
                }
                using var canceled = new CancellationTokenSource();
                canceled.Cancel();
                try
                {
                    await (session with { MasterDb = -9 }).SaveAsync(path, canceled.Token);
                    throw new InvalidOperationException("Expected canceled session save.");
                }
                catch (OperationCanceledException)
                {
                    var after = await File.ReadAllBytesAsync(path);
                    check(before.SequenceEqual(after)
                        && !Directory.EnumerateFiles(project, "*.tmp").Any(),
                        "A canceled mixer save preserves the previous session and leaves no temporary file");
                }
            }

            var moved = Path.Combine(root.FullName, "moved");
            Directory.Move(project, moved);
            var loadedPath = Path.Combine(moved, Path.GetFileName(path));
            var restored = await StemMixerSession.LoadAsync(loadedPath);
            check(restored.Tracks[0].Path == Path.Combine(moved, "wav", "guitar.wav")
                && restored is { Wasapi: false, BufferMs: 400, DriverLatency: "stable", MasterDb: -3 }
                && restored.Playhead == 2d / 48000,
                "Relative WAV paths survive a project folder move, preserving transport settings and position");
            using (var mixer = new StemMixer(restored))
            {
                var track = mixer.TrackAt(0);
                mixer.Seek(restored.Playhead);
                var samples = new float[2];
                check(track.Enabled && track.Solo && track.VolumeDb == -6 && track.Pan == -1
                    && mixer.Read(samples, 0, samples.Length) == 2
                    && Math.Abs(samples[0] - 0.4 * Math.Pow(10, -9d / 20)) < 0.00001 && samples[1] == 0,
                    "Reopening a mixer session reproduces the applied cut, offset, track gain and master gain");
            }

            File.Move(restored.Tracks[0].Path, restored.Tracks[0].Path + ".moved");
            try
            {
                await StemMixerSession.LoadAsync(loadedPath);
                throw new InvalidOperationException("Expected missing WAV.");
            }
            catch (FileNotFoundException error)
            {
                check(error.Message.Contains("Guitarra") && error.FileName == restored.Tracks[0].Path,
                    "A missing session WAV is identified by track and expected filename");
            }
            var original = await File.ReadAllBytesAsync(loadedPath);
            var unresolved = await StemMixerSession.LoadAsync(loadedPath, allowMissing: true);
            var replacement = Path.Combine(moved, "guitarra-renomeada.wav");
            File.Move(restored.Tracks[0].Path + ".moved", replacement);
            var wrong = Path.Combine(moved, "errado.wav");
            using (var writer = new WaveFileWriter(wrong, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
                writer.WriteSamples([0, 0, 0, 0, 0, 0], 0, 6);

            var canceledRelink = await unresolved.RelinkAsync((_, _) => null);
            var afterCancel = await File.ReadAllBytesAsync(loadedPath);
            check(canceledRelink is null && original.SequenceEqual(afterCancel),
                "Canceling session recovery leaves the original file intact");

            var legacyPath = Path.Combine(moved, "legacy.pandamix");
            var legacyDocument = JsonNode.Parse(original)!.AsObject();
            legacyDocument["tracks"]![0]!.AsObject().Remove("source");
            await File.WriteAllTextAsync(legacyPath, legacyDocument.ToJsonString());
            var legacy = await StemMixerSession.LoadAsync(legacyPath, allowMissing: true);
            var legacyRecovered = await legacy.RelinkAsync((_, _) => replacement);
            check(legacyRecovered?.Tracks[0].Path == replacement, "Sessions without saved WAV metadata can still be recovered");

            var shared = unresolved with { Tracks = [unresolved.Tracks[0], unresolved.Tracks[0] with { Name = "Tomada B", TrackId = Guid.NewGuid().ToString("N") }] };
            var prompts = 0;
            var recovered = await shared.RelinkAsync((source, failure) =>
            {
                if (++prompts == 1)
                {
                    if (source.Tracks.Length != 2 || failure is not null)
                        throw new InvalidOperationException("Shared paths should be asked once before validation.");
                    return wrong;
                }
                if (prompts != 2 || failure is null || !failure.Contains("48000 Hz"))
                    throw new InvalidOperationException("Expected replacement format requirements on retry.");
                return replacement;
            });
            check(prompts == 2 && recovered is not null && recovered.Tracks.All(track => track.Path == replacement)
                && recovered.Tracks[0] == (shared.Tracks[0] with { Path = replacement })
                && recovered.Tracks[1].Name == "Tomada B" && recovered.MasterDb == shared.MasterDb,
                "The recovery rejects mismatched WAV headers and updates all tracks sharing the moved source");

            var recoveredPath = Path.Combine(moved, "recuperada.pandamix");
            await recovered!.SaveAsync(recoveredPath);
            var reloaded = await StemMixerSession.LoadAsync(recoveredPath);
            using var recoveredMixer = new StemMixer(reloaded);
            var afterRecovery = await File.ReadAllBytesAsync(loadedPath);
            check(recoveredMixer.GetTiming(0) == new StemTrackTiming(1d / 48000, 2d / 48000, 2d / 48000)
                && reloaded.Tracks[0].Path == replacement && original.SequenceEqual(afterRecovery),
                "Saving recovered links preserves timing and can leave the original session untouched");

            // CompactHistoryForLimit preserva primeiro, último e referências ativas de voz
            var refPitch0 = new VocalPitchReference("1.0", "swiftf0", 1.0, 0.1, [new(0.1, 220, 57, 0.9)]);
            var refPitch1 = new VocalPitchReference("1.0", "swiftf0", 1.0, 0.1, [new(0.2, 246.94, 59, 0.9)]);
            var refPitch2 = new VocalPitchReference("1.0", "swiftf0", 1.0, 0.1, [new(0.3, 261.63, 60, 0.9)]);
            var refPitch3 = new VocalPitchReference("1.0", "swiftf0", 1.0, 0.1, [new(0.4, 293.66, 62, 0.9)]);
            var bloatedReview = new MusicReviewState
            {
                OriginalVoiceRuns = [refPitch0, refPitch1, refPitch2, refPitch3],
                VoiceReferenceIds = new() { ["active-voice"] = 1 },
                OriginalHarmonyRuns = Enumerable.Range(0, 5).Select(i => System.Text.Json.JsonSerializer.SerializeToElement(new { run = i })).ToList()
            };
            var bloatedSession = reloaded with
            {
                InstrumentHistory = new() { ["g1"] = Enumerable.Range(0, 5).Select(i => System.Text.Json.JsonSerializer.SerializeToElement(new { run = i })).ToList() },
                Review = bloatedReview
            };
            var compacted = bloatedSession.CompactHistoryForLimit(targetBytes: 1);
            compacted.Validate();
            var mappedIdx = compacted.Review.VoiceReferenceIds["active-voice"];
            check(compacted.InstrumentHistory["g1"].Count == 2
                && compacted.Review.OriginalHarmonyRuns.Count == 2
                && compacted.Review.OriginalVoiceRuns.Count == 3
                && mappedIdx >= 0 && compacted.Review.OriginalVoiceRuns[mappedIdx].Points[0].Midi == 59,
                "CompactHistoryForLimit trims intermediate history while preserving active VoiceReferenceIds");

        }
        finally { root.Delete(recursive: true); }
    }
}
