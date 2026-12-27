using System.IO;
using MaestriniDev.Services.MusicTutor;

internal static class KaraokeVocalPitchChecks
{
    public static async Task RunAsync(Action<bool, string> assert)
    {
        var analysis = new MusicAnalysisResult(
            "1.0",
            16000,
            2.0,
            new TunerComparisonResult(new Dictionary<string, PitchEngineResult>
            {
                ["swiftf0"] = new PitchEngineResult("swiftf0", 220.0, 0.9, 12.0,
                [
                    new PitchFrame(0.01, 220.0, 0.92),
                    new PitchFrame(0.02, 221.0, 0.94),
                    new PitchFrame(0.03, 440.0, 0.91), // outlier na janela -> mediana fica ~221
                    new PitchFrame(0.05, 30.0, 0.99),  // abaixo de MinVocalHz -> filtrado
                    new PitchFrame(0.06, 246.94, 0.30), // confiança baixa -> filtrado
                    new PitchFrame(0.50, 261.63, 0.95)
                ])
            }),
            null,
            []);

        var reference = VocalPitchAnalyzer.BuildFromAnalysis(analysis, stepSeconds: 0.04, minConfidence: 0.50);
        assert(reference.Engine == "swiftf0", "VocalPitchAnalyzer selects swiftf0");
        assert(reference.Points.Count == 2, "VocalPitchAnalyzer filters invalid Hz/confidence and aggregates by window");
        assert(Math.Abs(reference.Points[0].Hz - 221.0) < 0.01, "Window uses median Hz to ignore spikes");
        var octaveAnalysis = analysis with
        {
            Tuner = new(new Dictionary<string, PitchEngineResult>
            {
                ["pesto"] = new("pesto", 220, 0.9, 0,
                [
                    new(0.005, 220, 0.9), new(0.045, 440, 0.8), new(0.085, 220, 0.9),
                    new(0.405, 440, 0.9), new(0.445, 440, 0.9), new(0.485, 440, 0.9)
                ]),
                ["swiftf0"] = new("swiftf0", 220, 0.95, 0, [new(0.005, 440, 0.99), new(0.125, 220, 0.9)])
            })
        };
        var corrected = VocalPitchAnalyzer.BuildFromAnalysis(octaveAnalysis,
            preferredEngine: "pesto", fillGaps: true, correctOctaves: true);
        assert(corrected.Engine == "pesto + swiftf0" && corrected.Points.Count == 7 &&
            corrected.Points.Take(4).All(p => p.Hz == 220) && corrected.Points.Skip(4).All(p => p.Hz == 440),
            "Primary pitch wins, backup fills only a missing window and a brief octave error is corrected without shifting a sustained register");
        MusicAnalysisResult ConsecutiveOctave(double confidence) => analysis with
        {
            Tuner = new(new Dictionary<string, PitchEngineResult>
            {
                ["swiftf0"] = new("swiftf0", 220, 0.9, 0, Enumerable.Range(0, 12)
                    .Select(i => new PitchFrame(i * 0.04 + 0.005, i is >= 3 and <= 8 ? 440 : 220,
                        i is >= 3 and <= 8 ? confidence : 0.95)).ToArray())
            })
        };
        assert(VocalPitchAnalyzer.BuildFromAnalysis(ConsecutiveOctave(0.7), correctOctaves: true).Points.All(p => p.Hz == 220)
            && VocalPitchAnalyzer.BuildFromAnalysis(ConsecutiveOctave(0.95), correctOctaves: true).Points.Count(p => p.Hz == 440) == 6,
            "Consecutive weak octave frames are corrected while a supported change of register is kept");
        var mixedBucket = octaveAnalysis with { Tuner = new(new Dictionary<string, PitchEngineResult>
        {
            ["pesto"] = new("pesto", 220, 0.9, 0, [new(0.005, 220, 0.95), new(0.015, 440, 0.8)])
        }) };
        assert(VocalPitchAnalyzer.BuildFromAnalysis(mixedBucket).Points.Single().Hz == 220,
            "A pitch window with competing octaves keeps a measured pitch rather than averaging the octaves");
        assert(KaraokeDetectionSettings.Presets.All(p => p.Settings.Validate() is not null)
            && KaraokeDetectionSettings.Presets.Any(p => p.Settings.VocalMinHz == 50)
            && KaraokeDetectionSettings.Presets.Any(p => p.Settings.VocalMinHz == 140),
            "The analysis presets validate and provide different low and high vocal ranges");

        var hit = VocalPitchAnalyzer.FindTargetAt(reference, 0.51);
        assert(hit is not null && Math.Abs(hit.Hz - 261.63) < 0.01, "FindTargetAt locates nearest vocal pitch point");
        var gap = VocalPitchAnalyzer.FindTargetAt(reference, 0.30);
        assert(gap is null, "FindTargetAt returns null during instrumental/silence gaps");

        // Janela temporal para transição de nota / latência acústica
        var transitionRef = new VocalPitchReference("1.0", "swiftf0", 2.0, 0.04,
        [
            new VocalPitchPoint(1.00, 440.0, 69.0, 0.95),  // A4
            new VocalPitchPoint(1.15, 523.25, 72.0, 0.95)  // C5
        ]);
        var windowHit = VocalPitchAnalyzer.FindBestTargetInWindow(transitionRef, 1.15, 0.22, 440.0, allowOctaveEquivalence: true);
        assert(windowHit is not null && Math.Abs(windowHit.Hz - 440.0) < 0.01,
            "FindBestTargetInWindow picks matching note inside latency tolerance window");
        var windowEval = VocalPitchEvaluator.Evaluate(windowHit, 440.0, 65.0, allowOctaveEquivalence: true);
        assert(windowEval.Status == VocalTuningStatus.Perfect,
            "Matched note in window evaluates as Perfect");
        var windowMiss = VocalPitchAnalyzer.FindBestTargetInWindow(transitionRef, 0.40, 0.22, 440.0, allowOctaveEquivalence: true);
        assert(windowMiss is null, "FindBestTargetInWindow returns null outside vocal regions");

        // Presets: Conservatório (±20¢) vs Churrasco de FDS (±115¢)
        var target = new VocalPitchPoint(1.0, 440.0, 69.0, 0.95);
        var slightlySharpHz = 440.0 * Math.Pow(2.0, 35.0 / 1200.0); // +35 cents
        var strictEval = VocalPitchEvaluator.Evaluate(target, slightlySharpHz, 20.0, allowOctaveEquivalence: false);
        assert(strictEval.Status == VocalTuningStatus.SlightlySharp, "Conservatory (±20¢) flags +35¢ as SlightlySharp");

        var bbqEval = VocalPitchEvaluator.Evaluate(target, slightlySharpHz, 115.0, allowOctaveEquivalence: true);
        assert(bbqEval.Status == VocalTuningStatus.Perfect, "BBQ (±115¢) accepts +35¢ as Perfect");

        // Equivalência de oitava (220 Hz = A3 para alvo 440 Hz = A4)
        var octaveAllowed = VocalPitchEvaluator.Evaluate(target, 220.0, 40.0, allowOctaveEquivalence: true);
        assert(octaveAllowed.Status == VocalTuningStatus.Perfect, "Octave equivalence accepts 220 Hz for 440 Hz target");
        var octaveStrict = VocalPitchEvaluator.Evaluate(target, 220.0, 40.0, allowOctaveEquivalence: false);
        assert(octaveStrict.Status == VocalTuningStatus.OffPitch, "Without octave equivalence, 220 Hz for 440 Hz is OffPitch");

        // Scoring session ignora frames instrumentais
        var session = new VocalScoringSession();
        session.Record(VocalPitchEvaluator.Evaluate(null, 440.0, 65.0, true));
        assert(session.ScoredFrames == 0, "Scoring ignores instrumental frames");
        session.Record(bbqEval);
        session.Record(octaveStrict);
        assert(session.ScoredFrames == 2 && session.InTuneFrames == 1 && Math.Abs(session.ScorePercent - 50.0) < 0.1,
            "Scoring accumulates frames and computes percentage");

        // RecordSample pontua apenas uma vez por amostra acústica e ignora sequência 0
        var sampleSession = new VocalScoringSession();
        assert(!sampleSession.RecordSample(bbqEval, 0), "RecordSample ignores interrupted capture sequence 0");
        assert(sampleSession.RecordSample(bbqEval, 1) && !sampleSession.RecordSample(bbqEval, 1) && sampleSession.ScoredFrames == 1,
            "RecordSample scores each acoustic sample sequence once across repeated UI ticks");
        assert(sampleSession.RecordSample(octaveStrict, 2) && sampleSession.ScoredFrames == 2,
            "RecordSample advances score when a new acoustic sample arrives");

        // LiveVocalMonitor limpa leitura imediatamente no silêncio
        using (var monitor = new LiveVocalMonitor())
        {
            monitor.StartForTesting();
            var tone = new byte[LiveVocalMonitor.WindowSamples * 2];
            for (var i = 0; i < LiveVocalMonitor.WindowSamples; i++)
            {
                var s = (short)(Math.Sin(2 * Math.PI * 440.0 * i / LiveVocalMonitor.SampleRate) * 16000);
                tone[i * 2] = (byte)(s & 0xFF);
                tone[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
            }
            monitor.FeedPcm16(tone, tone.Length);
            var activeSample = monitor.GetFreshSample();
            assert(activeSample.Reading is { Hz: > 430 and < 450 } && activeSample.SampleSequence > 0,
                "LiveVocalMonitor detects 440 Hz vocal tone and advances sample sequence");
            var silence = new byte[LiveVocalMonitor.WindowSamples * 2];
            monitor.FeedPcm16(silence, silence.Length);
            monitor.FeedPcm16(silence, silence.Length); // drena smoother (capacity 2)
            var silentSample = monitor.GetFreshSample();
            assert(silentSample.Reading is null && silentSample.SampleSequence > activeSample.SampleSequence,
                "LiveVocalMonitor clears stale reading immediately when silence arrives");
        }

        // StemMixTrack PropertyChanged
        var track = new StemMixTrack("vocals", "vocals.wav", true);
        var changed = new List<string>();
        track.PropertyChanged += (_, args) => { if (args.PropertyName is not null) changed.Add(args.PropertyName); };
        track.Muted = true;
        track.VolumeDb = -12f;
        assert(changed.Contains("Muted") && changed.Contains("VolumeDb"), "StemMixTrack raises PropertyChanged on Muted and VolumeDb");

        // Round-trip JSON de vocals.pitch.json
        var tempDir = Path.Combine(Path.GetTempPath(), $"panda-pitch-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var sidecar = VocalPitchAnalyzer.DefaultSidecarPath(Path.Combine(tempDir, "vocals.wav"));
            await VocalPitchAnalyzer.SaveAsync(sidecar, reference);
            var loaded = await VocalPitchAnalyzer.TryLoadAsync(sidecar);
            assert(loaded is not null && loaded.Points.Count == 2 && loaded.Engine == "swiftf0",
                "VocalPitchReference JSON round-trip succeeds");

            // F01/F08: SHA-256 no sidecar de afinação e migração de legado
            var shaDir = Path.Combine(tempDir, "pitch-sha");
            Directory.CreateDirectory(shaDir);
            var wavFile = Path.Combine(shaDir, "voz.wav");
            await File.WriteAllBytesAsync(wavFile, [10, 20, 30, 40]);
            var wavHash = await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(wavFile, CancellationToken.None);
            var legacyPitch = Path.Combine(shaDir, VocalPitchAnalyzer.SidecarFileName);
            await VocalPitchAnalyzer.SaveAsync(legacyPitch, reference with { SourceSha256 = wavHash });
            var migratedPitch = await VocalPitchAnalyzer.TryLoadForSourceAsync(wavFile, packaged: false);
            assert(migratedPitch is not null && migratedPitch.SourceSha256 == wavHash && File.Exists(VocalPitchAnalyzer.DefaultSidecarPath(wavFile)),
                "VocalPitchAnalyzer.TryLoadForSourceAsync validates SHA-256 and migrates unambiguous legacy pitch sidecar");
            await File.WriteAllBytesAsync(wavFile, [99, 88, 77, 66]);
            assert(await VocalPitchAnalyzer.TryLoadForSourceAsync(wavFile, packaged: false) is null,
                "VocalPitchAnalyzer.TryLoadForSourceAsync rejects sidecar when WAV content changes");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}

