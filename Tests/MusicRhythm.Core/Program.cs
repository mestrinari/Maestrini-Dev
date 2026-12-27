using System.Text.Json;
using MaestriniDev.Services.MusicTutor.Rhythm;

var passed = 0;

void Check(bool condition, string label)
{
    if (!condition) throw new InvalidOperationException(label);
    Console.WriteLine($"PASS: {label}");
    passed++;
}

static async Task Reject<T>(Func<Task> action) where T : Exception
{
    try { await action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}.");
}

if (args is ["--fixtures", var directory])
{
    Directory.CreateDirectory(directory);
    foreach (var (numerator, denominator) in new[] { (3, 4), (4, 4), (6, 8) })
        Console.WriteLine(ClickReference.Create(directory, numerator, denominator).AudioPath);
    return;
}

if (args is ["--check-environment", ..])
{
    using var cancellation = new CancellationTokenSource();
    ConsoleCancelEventHandler cancel = (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        cancellation.Cancel();
    };
    Console.CancelKeyPress += cancel;
    try
    {
        Environment.ExitCode = await MusicEnvironmentCommand.RunAsync(args, MusicEnvironmentCheck.RunAsync,
            Console.Out, cancellation.Token);
    }
    finally
    {
        Console.CancelKeyPress -= cancel;
    }
    return;
}

var root = Path.Combine(Path.GetTempPath(), $"panda-rhythm-{Guid.NewGuid():N}");
Directory.CreateDirectory(root);
try
{
    if (args is ["--smoke-study", ..])
    {
        try
        {
            if (args is not ["--smoke-study", var studyAudio, var studyCheckpoint])
                throw new ArgumentException("Uso: --smoke-study <WAV> <checkpoint>");
            await MusicStudySmokeChecks.RunWorkersAsync(root, studyAudio, studyCheckpoint, Check);
        }
        catch (Exception error)
        {
            Console.WriteLine($"FAIL: {error.Message}");
            Environment.ExitCode = 1;
        }
        Console.WriteLine($"Total de testes aprovados  {passed}");
        return;
    }

    if (args is ["--analyze-rhythm", var source, var weights])
    {
        var rhythmCache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaestriniDev", "MusicTutor", "RhythmArtifacts");
        var rhythmStore = new StageArtifactStore(rhythmCache);
        var (analysis, _, warning) = await new RhythmPipeline(rhythmStore)
            .AnalyzeAsync(source, weights, BeatSource.Direct, CancellationToken.None);
        if (warning is not null) Console.Error.WriteLine(warning);
        Console.WriteLine(analysis.Serialize());
        return;
    }

    if (args is ["--check-checkpoint", var checkpointPath])
    {
        var report = await new BeatThisWorker().CheckCheckpointAsync(Path.GetFullPath(checkpointPath), CancellationToken.None);
        Console.WriteLine($"Checkpoint carregado em {report.Device.ToUpperInvariant()} · "
            + $"Beat This! {report.BeatThisVersion} · PyTorch {report.TorchVersion}");
        return;
    }

    if (args is ["--benchmark-beats", var checkpoint])
    {
        await BeatTrackingChecks.BenchmarkAsync(root, checkpoint);
        return;
    }

    await BeatTrackingChecks.RunAsync(root, Check);
    BeatCheckpointChecks.Run(root, Check);
    BeatWorkerDiagnosticChecks.Run(Check);
    await MusicEnvironmentChecks.RunAsync(Check);
    await MusicEnvironmentCommandChecks.RunAsync(Check);
    BeatGuideChecks.Run(root, Check);
    BeatOverlayChecks.Run(Check);
    LoopPreviewChecks.Run(Check);
    BeatPreviewPositionChecks.Run(Check);
    BeatPreviewMarkerChecks.Run(Check);
    BeatCountInChecks.Run(Check);
    await PracticeTempoChecks.RunAsync(root, Check, args.Contains("--ffmpeg", StringComparer.Ordinal));
    await PracticePresetChecks.RunAsync(root, Check);
    await PracticeBackupChecks.RunAsync(root, Check);
    RhythmAnalyzerChecks.Run(root, Check);
    await TempoChangeChecks.RunAsync(Check, args.Contains("--tempo-changes", StringComparer.Ordinal));
    MusicXmlRhythmChecks.Run(Check);
    PdfRhythmChecks.Run(root, Check);
    ScoreTimingOverrideChecks.Run(Check);
    await SubdivisionChecks.RunAsync(root, Check, args.Contains("--onsets", StringComparer.Ordinal));
    await LoudnessChecks.RunAsync(root, Check, args.Contains("--loudness", StringComparer.Ordinal));
    await StructureChecks.RunAsync(root, Check, args.Contains("--structure", StringComparer.Ordinal));
    await MusicAnalysisReportChecks.RunAsync(root, Check);
    await AudacitySectionLabelsChecks.RunAsync(root, Check);
    SectionPlaybackChecks.Run(root, Check);
    await PianoRhythmWorkflowChecks.RunAsync(Check);
    await MusicStudySmokeChecks.RunFixtureAsync(root, Check);
    foreach (var meter in new[] { (3, 4), (4, 4), (6, 8) })
    {
        var (fixture, wav) = ClickReference.Create(root, meter.Item1, meter.Item2);
        var roundTrip = RhythmAnalysis.Parse(fixture.Serialize());
        Check(roundTrip.Beats.SequenceEqual(fixture.Beats) && roundTrip.Meter.SequenceEqual(fixture.Meter)
            && roundTrip.Tempo.SequenceEqual(fixture.Tempo) && File.Exists(wav),
            $"WAV and timed reference in {meter.Item1}/{meter.Item2}");

        if (args.Contains("--ffmpeg", StringComparer.Ordinal))
        {
            var normalizer = new CanonicalAudioNormalizer(new StageArtifactStore(Path.Combine(root, "normalized")));
            var normalized = await normalizer.NormalizeAsync(wav);
            var copy = Path.ChangeExtension(wav, ".copy.wav");
            File.Copy(wav, copy);
            var identical = await normalizer.NormalizeAsync(copy);
            var header = File.ReadAllBytes(normalized.Path);
            Check(!normalized.CacheHit && identical.CacheHit && normalized.Sha256 == identical.Sha256
                && BitConverter.ToUInt16(header, 22) == 2 && BitConverter.ToInt32(header, 24) == 44100
                && BitConverter.ToUInt16(header, 34) == 16, "FFmpeg produces cached stereo PCM 44.1 kHz/16-bit");
        }
    }

    var silent = new RhythmAnalysis(1, 2, [], [], [new(0, 2, null, null, 0)]);
    Check(RhythmAnalysis.Parse(silent.Serialize()).Meter[0].Numerator is null,
        "silence and indeterminate meter are representable");
    await Reject<InvalidDataException>(() => Task.FromResult((silent with { SchemaVersion = 99 }).Serialize()));
    await Reject<InvalidDataException>(() => Task.FromResult((silent with { Beats = [new(1, false, 1), new(1, true, 1)] }).Serialize()));
    await Reject<InvalidDataException>(() => Task.FromResult((silent with { Beats = [new(3, true, 1)] }).Serialize()));
    await Reject<JsonException>(() => Task.FromResult(RhythmAnalysis.Parse("""{"schemaVersion":1,"durationSeconds":2}""")));
    Console.WriteLine("PASS: invalid versions, timestamps and incomplete JSON are rejected");

    var cache = Path.Combine(root, "artifacts");
    var store = new StageArtifactStore(cache);
    var parameters = new Dictionary<string, string> { ["threshold"] = "0.5", ["mode"] = "cpu" };
    string Key(string weights, IReadOnlyDictionary<string, string> options) =>
        StageArtifactStore.StageKey(new string('a', 64), "beat-tracker", "1", weights, options);
    var key = Key("weights-a", parameters);
    Check(key == Key("weights-a", parameters.Reverse().ToDictionary())
        && key != Key("weights-b", parameters)
        && key != Key("weights-a", new Dictionary<string, string>(parameters) { ["threshold"] = "0.6" }),
        "cache identity ignores parameter order and changes with weights or settings");

    var calls = 0;
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    async Task Produce(string file, CancellationToken token)
    {
        Interlocked.Increment(ref calls);
        entered.TrySetResult();
        await release.Task.WaitAsync(token);
        await File.WriteAllTextAsync(file, "beats", token);
    }

    var first = store.GetOrCreateAsync(key, Produce);
    await entered.Task;
    var second = new StageArtifactStore(cache).GetOrCreateAsync(key, Produce);
    using var waiting = new CancellationTokenSource();
    var waitingTask = store.GetOrCreateAsync(key, Produce, waiting.Token);
    waiting.Cancel();
    release.TrySetResult();
    await Reject<OperationCanceledException>(() => waitingTask);
    var publications = await Task.WhenAll(first, second);
    Check(calls == 1 && publications[1].CacheHit && publications[0].Path == publications[1].Path,
        "concurrent callers share a single published artifact");

    await File.WriteAllTextAsync(publications[0].Path, "corrupt");
    var repaired = await store.GetOrCreateAsync(key, Produce);
    Check(calls == 2 && !repaired.CacheHit && repaired.Sha256 == publications[0].Sha256,
        "a corrupted artifact is recomputed and republished");

    var failedKey = Key("failed", parameters);
    await Reject<IOException>(() => store.GetOrCreateAsync(failedKey, async (file, token) =>
    {
        await File.WriteAllTextAsync(file, "partial", token);
        throw new IOException("simulated producer failure");
    }));
    Check(!Directory.Exists(Path.Combine(cache, failedKey)) && !(await store.GetOrCreateAsync(failedKey, Produce)).CacheHit,
        "a failed producer exposes no partial result and can be retried");

    var canceledKey = Key("cancelled", parameters);
    using var cancellation = new CancellationTokenSource();
    await Reject<OperationCanceledException>(() => store.GetOrCreateAsync(canceledKey, async (file, token) =>
    {
        await File.WriteAllTextAsync(file, "partial", token);
        cancellation.Cancel();
    }, cancellation.Token));
    Check(!Directory.Exists(Path.Combine(cache, canceledKey)) && !Directory.GetDirectories(cache, "*.tmp").Any(),
        "canceled producers publish no artifact and remove staging");
    Check(!(await store.GetOrCreateAsync(canceledKey, Produce)).CacheHit, "canceled stages can be retried");
}
finally
{
    Directory.Delete(root, recursive: true);
}
