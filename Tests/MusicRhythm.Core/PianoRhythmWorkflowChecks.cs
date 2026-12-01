using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class PianoRhythmWorkflowChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        const string source = "piano stem.wav";
        const string checkpoint = "beat-model.ckpt";
        var music = new MusicAnalysisResult("1.0", 44100, 4, null, null, [],
            new TranscriptionResult(TranscriptionResult.PianoEngine, 10, [new(0.31, 0.7, 60, "C4", 0.8)]));
        var rhythm = new RhythmAnalysis(2, 4, [new(0, true, null), new(1, false, null)],
            [new(0, 4, 60, 60, 1, 4, TempoTrend.Stable)], [new(0, 4, 3, 4, 0.8)]);
        var order = new List<string>();
        var result = await PianoRhythmWorkflow.RunAsync(source, checkpoint, BeatSource.Hpss, (path, weights, mode, _) =>
            {
                if (path != source || weights != checkpoint || mode != BeatSource.Hpss)
                    throw new InvalidOperationException("Invalid rhythm worker inputs.");
                order.Add("rhythm");
                return Task.FromResult<(RhythmAnalysis, bool, string?)>((rhythm, true, "Aviso do ritmo"));
            },
            (path, _) =>
            {
                if (path != source) throw new InvalidOperationException("The transcription selected a different WAV.");
                order.Add("piano");
                return Task.FromResult(music);
            },
            () => order.Add("ready"), default, null, true, default);

        check(order.SequenceEqual(["rhythm", "ready", "piano"]) && ReferenceEquals(result.Rhythm, rhythm)
            && result.Cached && result.Music.Warnings.Contains("Aviso do ritmo"),
            "Piano analyzes the same WAV with the selected beat source before starting pitch inference");
        check(result.Music.Transcription is { Quantization: 16, Notes: [{ StartSeconds: 0.25, EndSeconds: 0.75 }] },
            "Automatic piano quantization uses the freshly detected tempo instead of the default BPM");

        var shifted = rhythm with { Beats = [new(0.14, true, null), new(1.14, false, null)] };
        var phaseAware = await PianoRhythmWorkflow.RunAsync(source, checkpoint, BeatSource.Direct,
            (_, _, _, _) => Task.FromResult<(RhythmAnalysis, bool, string?)>((shifted, false, null)),
            (_, _) => Task.FromResult(music), () => { }, default, null, true, default);
        var note = phaseAware.Music.Transcription!.Notes.Single();
        check(Math.Abs(note.StartSeconds - 0.39) < 1e-8 && Math.Abs(note.EndSeconds - 0.64) < 1e-8,
            "The piano grid uses the first downbeat as its phase reference");
        var score = System.Xml.Linq.XDocument.Parse(MusicXmlExporter.ExportWithRhythm(
            phaseAware.Music.Transcription, "Piano", null, shifted));
        check(score.Descendants("measure").First().Attribute("implicit")?.Value == "yes",
            "A first downbeat inside the opening measure creates a pickup measure");

        var disabled = await PianoRhythmWorkflow.RunAsync(source, checkpoint, BeatSource.Direct,
            (_, _, _, _) => Task.FromResult<(RhythmAnalysis, bool, string?)>((rhythm, false, null)),
            (_, _) => Task.FromResult(music), () => { }, default, null, false, default);
        check(ReferenceEquals(disabled.Music.Transcription, music.Transcription) && disabled.Rhythm.Meter[0].Numerator == 3,
            "Disabling quantization retains original onsets and still returns the meter map");

        var noTempo = rhythm with { Tempo = [], Meter = [], Beats = [] };
        var unmeasured = await PianoRhythmWorkflow.RunAsync(source, checkpoint, BeatSource.Direct,
            (_, _, _, _) => Task.FromResult<(RhythmAnalysis, bool, string?)>((noTempo, false, null)),
            (_, _) => Task.FromResult(music), () => { }, default, null, true, default);
        check(ReferenceEquals(unmeasured.Music.Transcription, music.Transcription) && unmeasured.RhythmWarning is not null,
            "Automatic quantization preserves model timing when there is no usable rhythmic estimate");

        var pianoStarted = false;
        Task<MusicAnalysisResult> TrackStart(string _, CancellationToken __)
        {
            pianoStarted = true;
            return Task.FromResult(music);
        }
        await RejectAsync<IOException>(() => PianoRhythmWorkflow.RunAsync(source, checkpoint, BeatSource.Direct,
            (_, _, _, _) => Task.FromException<(RhythmAnalysis, bool, string?)>(new IOException("Invalid checkpoint")),
            TrackStart, () => throw new InvalidOperationException("Unexpected stage switch."), default, null, true, default));
        using var canceled = new CancellationTokenSource();
        await RejectAsync<OperationCanceledException>(() => PianoRhythmWorkflow.RunAsync(source, checkpoint, BeatSource.Direct,
            (_, _, _, _) => Task.FromResult<(RhythmAnalysis, bool, string?)>((rhythm, false, null)),
            TrackStart, canceled.Cancel, default, null, true, canceled.Token));
        check(!pianoStarted, "Cancellation or a rhythm failure stops the piano worker from starting");
    }

    private static async Task RejectAsync<T>(Func<Task> run) where T : Exception
    {
        try { await run(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
