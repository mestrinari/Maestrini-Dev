using MaestriniDev.Services.MusicTutor;
using NAudio.Wave;

internal static class KaraokeChordChecks
{
    internal static async Task RunAsync(Action<bool, string> assert, bool live)
    {
        assert(InstrumentViewPreset.MatchName("03_Violão.wav")?.Id == "builtin:guitar" && InstrumentViewPreset.MatchName("lead_vocals")?.Id == "builtin:vocals"
            && InstrumentViewPreset.MatchName("bass drum")?.Id == "builtin:drums" && InstrumentViewPreset.MatchName("unknown") is null,
            "Instrument names match presets with accents, separators and drum precedence without guessing unknown tracks");
        var wordForSplit = new MusicReviewEvent { Kind = "word", SourceWordId = "lyric:0:0", Label = "cantar", Start = 0, End = 1 };
        var wordAfter = MusicEventReview.SplitWord(wordForSplit, 0.5, 3);
        assert(wordForSplit.Label == "can" && wordAfter.Label == "tar" && wordAfter.JoinWithPrevious && wordAfter.SourceWordId == wordForSplit.SourceWordId,
            "Word splits retain timing provenance and join syllables without inserting spaces");
        ReviewedLeadSheetChecks.Run(assert);
        var settings = new KaraokeDetectionSettings("btc", 0.4, false, "pesto", 0.75, 0.02, 60, 1500).Validate();
        assert(settings.ChordOptions.Engines![0] == "btc" && settings.ChordOptions.Harmony!.MinChordDurationSeconds == 0.4
            && settings.VocalOptions.Pitch!.PestoStepSizeMs == 20 && settings.VocalOptions.Pitch.MinPitchHz == 60,
            "Analysis precision settings reach the real chord and voice engine options");
        var raw = new MusicAnalysisResult("1", 44100, 1,
            new(new Dictionary<string, PitchEngineResult> { ["pesto"] = new("pesto", 100, 0.9, 0,
                [new(0.02, 65, 0.9), new(0.12, 100, 0.6), new(0.22, 1400, 0.9)]) }),
            new(new Dictionary<string, ChordEngineResult> { ["chordino"] = new("chordino", 0,
                [new("C", 0, 0.4), new("C", 0.4, 1)]) }), []);
        var voice = VocalPitchAnalyzer.BuildFromAnalysis(raw, 0.02, 0.75, 60, 1500);
        assert(voice.Points.Count == 2 && voice.Points[0].Hz == 65 && voice.Points[1].Hz == 1400,
            "Voice detection honors the confidence threshold and expanded vocal frequency range");
        var corrected = KaraokeAnalysisEditing.CorrectNote(voice, 0, 0.1, "Bb3");
        assert(corrected.ManuallyEdited && corrected.Points[0].Midi == 58 && corrected.Points[1] == voice.Points[1]
            && voice.Points[0].Hz == 65, "Manual note correction changes only the chosen interval and retains the original reference");
        assert(KaraokeAnalysisEditing.ParseNote("F#4") == 66, "Note editor accepts sharps and flats with octave");
        var invalid = false;
        try { KaraokeAnalysisEditing.ValidateChords([new("C", null, 0, 1), new("G", null, 0.5, 2)]); }
        catch (FormatException) { invalid = true; }
        assert(invalid, "Chord editor rejects overlapping intervals");
        assert(MusicSessionSummarizer.BuildPayload(raw, mergeConsecutiveChords: false).Harmony!.Chords.Count == 2
            && MusicSessionSummarizer.BuildPayload(raw).Harmony!.Chords.Count == 1,
            "Chord precision setting controls whether consecutive equal chords merge");
        var contour = new VocalPitchReference("1.0", "test", 0.6, 0.2,
            [new(0.1, 261.63, 60, 0.9), new(0.3, 329.63, 64, 0.8), new(0.5, 392, 67, 0.9)]);
        var reviewed = MusicEventReview.FromVoice("voice-track", contour);
        assert(reviewed.Events.Select(e => e.Label).SequenceEqual(new[] { "C4", "E4", "G4" }),
            "A single word can retain multiple pitch changes as independent review events");
        var lyrics = new KaraokeLyricsDocument("1", "pt", "test", "test", 0.6,
            [new(0, 0.6, "cantar", [new("cantar", 0, 0.6)])], []);
        MusicEventReview.Bind(reviewed.Events[1], lyrics, 0, 0, "syllable", 3, 3);
        assert(reviewed.Events[1].LyricText == "tar" && reviewed.Events[1].WordText == "cantar"
            && reviewed.Events[1].LyricsRevision == MusicEventReview.LyricsRevision(lyrics) && !reviewed.Events[1].Reviewed,
            "Manual syllable binding preserves the full word, source indices and lyric revision");
        var firstId = reviewed.Events[1].Id;
        var splitNote = MusicEventReview.Split(reviewed.Events[1], 0.3);
        assert(reviewed.Events[1].End == 0.3 && splitNote.Start == 0.3 && splitNote.Id != firstId
            && splitNote.SourceAnalysisId == reviewed.Events[1].SourceAnalysisId && splitNote.LyricText == "tar",
            "Splitting a sustained note creates an independently editable event with preserved provenance");
        var joined = MusicEventReview.Merge([reviewed.Events[1], splitNote]);
        assert(joined.Start == reviewed.Events[1].Start && joined.End == splitNote.End && joined.LyricText == "tar" && joined.MergedFrom.Contains(firstId) && !joined.Reviewed,
            "Joining split notes restores their full interval and keeps matching syllable links and provenance");
        var different = MusicEventReview.Merge([reviewed.Events[0], reviewed.Events[1]], "F#4");
        assert(different.Midi == 66 && different.LyricsRevision is null && reviewed.Events[0].Label == "C4", "Joining different notes requires an explicit result and clears incompatible lyric anchors without changing originals");
        var mergedChord = MusicEventReview.Merge([new() { Id = "c1", Kind = "chord", Label = "C", Start = 0, End = 1 }, new() { Id = "c2", Kind = "chord", Label = "C", Start = 1, End = 2 }]);
        assert(mergedChord.Label == "C" && mergedChord.End == 2 && mergedChord.MergedFrom.Length == 2, "Joining equal chords preserves their span and source event IDs");
        invalid = false; try { MusicEventReview.Merge([reviewed.Events[0], mergedChord]); } catch (FormatException) { invalid = true; }
        assert(invalid, "Joining mixed event types is rejected");
        invalid = false; try { MusicEventReview.Merge([reviewed.Events[0], reviewed.Events[1]]); } catch (FormatException) { invalid = true; }
        assert(invalid, "Different notes cannot be silently flattened without an explicit target");
        var state = new MusicReviewState { OriginalVoiceRuns = [contour], Tracks = new() { ["voice-track"] = reviewed } };
        var cloned = state.Clone(); cloned.Tracks["voice-track"].Events[0].Label = "D4";
        assert(state.Tracks["voice-track"].Events[0].Label == "C4" && state.OriginalVoiceRuns[0].Points[0].Midi == 60,
            "Draft edits are isolated from applied revisions and original voice data");
        assert(new KaraokeDetectionSettings(InstrumentNoteEngine: "piano_transcription").InstrumentNoteOptions.Mode == MusicAnalysisMode.PianoTranscribe
            && new KaraokeDetectionSettings(NoteParameters: new(OnsetThreshold: 0.8)).InstrumentNoteOptions.BasicPitch!.OnsetThreshold == 0.8,
            "Instrument note engines and onset settings reach their respective analysis options");
        var timeline = new KaraokeChordTimeline([new("C", "IV", 2, 3), new("G", "I", 0, 1), new("N", null, 3, 4)]);
        assert(timeline.Find(null) == -1 && timeline.Find(-1) == -1 && timeline.Find(double.NaN) == -1,
            "Chord clock clears the active event for missing or invalid times");
        assert(timeline.Find(0) == 0 && timeline.Find(0.999) == 0 && timeline.Find(1) == -1 && timeline.Find(2) == 1 && timeline.Find(4) == -1,
            "Chord clock handles exact starts, exclusive ends and gaps");
        assert(timeline.Find(3.5) == 2 && timeline.Find(0.2) == 0, "Chord clock supports rests and backward seek or loop");
        var overlap = new KaraokeChordTimeline([new("G", "I", 0, 10), new("C", "IV", 1, 2)]);
        assert(overlap.Find(1.5) == 1 && overlap.Find(3) == 0, "Overlapping chord events select the latest active start");
        var root = Path.Combine(Path.GetTempPath(), "panda-chord-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "silence.wav");
            using (var writer = new WaveFileWriter(path, new WaveFormat(44100, 16, 1))) writer.Write(new byte[44100 * 2 * 3], 0, 44100 * 2 * 3);
            var session = new StemMixerSession(1, [new("vocals", path, true, false, false, 0, 0, 0, 3, 0)], 0, 0, false, 200, "default");
            string? temporary = null;
            var result = await KaraokeChordAnalyzer.AnalyzeAsync(session, CancellationToken.None, (wav, token) =>
            {
                temporary = wav;
                using var reader = new WaveFileReader(wav);
                assert(reader.WaveFormat.BitsPerSample == 16 && Math.Abs(reader.TotalTime.TotalSeconds - 3) < 0.01,
                    "Chord analyzer prepares the entire current mix as a compatible WAV");
                return Task.FromResult(new MusicAnalysisResult("1", 44100, 3, null,
                    new(new Dictionary<string, ChordEngineResult> { ["test"] = new("test", 0, [new("G", 0, 1), new("C", 1, 3)]) }), []));
            });
            assert(result.Harmony?.Chords.Count == 2 && temporary is not null && !File.Exists(temporary),
                "Chord analyzer returns structured harmony and removes its temporary mix");
            var (offsetPayload, offsetMix) = await KaraokeChordAnalyzer.AnalyzeDetailedAsync(session, CancellationToken.None,
                (_, _) => Task.FromResult(raw with { DurationSeconds = 1 }), settings: new(ChordOffsetMs: -100));
            assert(offsetPayload.Harmony?.Chords.Single() is { StartSeconds: 0 } chord &&
                Math.Abs(chord.EndSeconds - 0.9) < 1e-6 && offsetMix.GetProperty("chordOffsetMs").GetDouble() == -100,
                "Mix chord synchronization shifts and clips durations, and records the requested offset");

            // F13: política explícita de mixagem e identidade determinística
            var bassPath = Path.Combine(root, "bass.wav");
            using (var writer = new WaveFileWriter(bassPath, new WaveFormat(44100, 16, 1))) writer.Write(new byte[44100 * 2 * 3], 0, 44100 * 2 * 3);
            var multiSession = new StemMixerSession(1, [
                new("vocals", path, true, true, false, 0, 0, 0, 3, 0, TrackId: "v1"),
                new("bass", bassPath, true, false, true, -3, 0, 0, 3, 0, TrackId: "b1")
            ], 0, 0, false, 200, "default");
            var mixAudible = KaraokeChordAnalyzer.DescribeEffectiveMix(multiSession, "audible");
            var mixAudibleRepeat = KaraokeChordAnalyzer.DescribeEffectiveMix(multiSession, "audible");
            var mixAllEnabled = KaraokeChordAnalyzer.DescribeEffectiveMix(multiSession, "all_enabled");
            assert(mixAudible.GetProperty("policy").GetString() == "audible"
                && mixAudible.GetProperty("activeTrackCount").GetInt32() == 1
                && mixAudible.GetProperty("tracks")[1].GetProperty("activeInMix").GetBoolean()
                && !mixAudible.GetProperty("tracks")[0].GetProperty("activeInMix").GetBoolean()
                && mixAudible.GetProperty("mixIdentitySha256").GetString() == mixAudibleRepeat.GetProperty("mixIdentitySha256").GetString(),
                "Audible mix policy respects Mute/Solo and produces a deterministic mix identity");
            assert(mixAllEnabled.GetProperty("policy").GetString() == "all_enabled"
                && mixAllEnabled.GetProperty("activeTrackCount").GetInt32() == 2
                && mixAllEnabled.GetProperty("mixIdentitySha256").GetString() != mixAudible.GetProperty("mixIdentitySha256").GetString(),
                "All-enabled mix policy ignores Mute/Solo and records a distinct mix identity");

            // Melodia vocal única sem sobreposição + encaixe na letra
            var overlappingNotes = new[]
            {
                new MusicReviewEvent { Id = "lead1", Kind = "note", Label = "C4", Midi = 60, Start = 0.0, End = 1.0, Confidence = 0.92 },
                new MusicReviewEvent { Id = "harm1", Kind = "note", Label = "E4", Midi = 64, Start = 0.0, End = 1.02, Confidence = 0.55 },
                new MusicReviewEvent { Id = "lead2", Kind = "note", Label = "D4", Midi = 62, Start = 0.90, End = 1.60, Confidence = 0.90 }
            };
            var mono = MusicEventReview.SeparateMonophonicNotes(overlappingNotes);
            assert(mono.Count == 2 && mono[0].Label == "C4" && Math.Abs(mono[0].End - 0.90) < 1e-6
                && mono[1].Label == "D4" && Math.Abs(mono[1].Start - 0.90) < 1e-6 && Math.Abs(mono[1].End - 1.60) < 1e-6,
                "SeparateMonophonicNotes drops simultaneous vocal harmonies/tails and trims legato at next attack");

            var fitLyrics = new KaraokeLyricsDocument("1.0", "pt", "test", "ctc", 4.0,
            [
                new KaraokeLine(0.0, 2.5, "cantar sol luz",
                [
                    new KaraokeWord("cantar", 0.0, 1.0, 0.95, Syllables:
                    [
                        new KaraokeSyllable("can", 0.0, 0.45, 0, 3),
                        new KaraokeSyllable("tar", 0.45, 1.0, 3, 3)
                    ]),
                    new KaraokeWord("sol", 1.05, 1.55, 0.95),
                    new KaraokeWord("luz", 2.00, 2.40, 0.95)
                ])
            ], []);
            var fitSource = new[]
            {
                new MusicReviewEvent { Id = "sustained", Kind = "note", Label = "C4", Midi = 60, Start = 0.0, End = 1.0, Confidence = 0.90 },
                new MusicReviewEvent { Id = "mel1", Kind = "note", Label = "E4", Midi = 64, Start = 1.05, End = 1.30, Confidence = 0.90 },
                new MusicReviewEvent { Id = "mel2", Kind = "note", Label = "D4", Midi = 62, Start = 1.30, End = 1.55, Confidence = 0.90 },
                new MusicReviewEvent { Id = "late", Kind = "note", Label = "G4", Midi = 67, Start = 2.12, End = 2.45, Confidence = 0.90 },
                new MusicReviewEvent { Id = "noise", Kind = "note", Label = "A4", Midi = 69, Start = 3.20, End = 3.70, Confidence = 0.60 }
            };
            var fitted = MusicEventReview.FitVocalNotesToLyrics(fitSource, fitLyrics);
            assert(fitted.Count == 5
                && fitted[0].LyricScope == "syllable" && fitted[0].LyricText == "can" && Math.Abs(fitted[0].Start - 0.0) < 1e-6 && Math.Abs(fitted[0].End - 0.45) < 1e-6
                && fitted[1].LyricScope == "syllable" && fitted[1].LyricText == "tar" && Math.Abs(fitted[1].Start - 0.45) < 1e-6 && Math.Abs(fitted[1].End - 1.0) < 1e-6
                && fitted[2].LyricText == "sol" && fitted[3].LyricText == "sol" && Math.Abs(fitted[2].Start - 1.05) < 1e-6 && Math.Abs(fitted[3].End - 1.55) < 1e-6
                && fitted[4].LyricText == "luz" && Math.Abs(fitted[4].Start - 2.00) < 1e-6 && Math.Abs(fitted[4].End - 2.40) < 1e-6
                && fitted.Zip(fitted.Skip(1)).All(p => p.First.End <= p.Second.Start + 1e-6),
                "FitVocalNotesToLyrics splits held notes across syllables, preserves melismas, snaps late attacks and drops lyricless noise");
            assert(MusicEventReview.CountUnlinkedWords(fitLyrics, fitted) == 0 &&
                MusicEventReview.CountUnlinkedWords(fitLyrics,
                    MusicEventReview.FitVocalNotesToLyrics(fitSource.Take(3), fitLyrics, maxSnapSeconds: 0)) == 1,
                "Vocal coverage distinguishes a fully linked lyric from a word with no pitch evidence");
            var shifted = new MusicReviewEvent { Kind = "note", Label = "C4", Start = 10.1, End = 10.3 };
            MusicEventReview.SuggestVocalLinks([shifted], fitLyrics, sourceTime => sourceTime + 10);
            assert(shifted.LyricText == "can", "Vocal suggestions match syllables using the review's projected time base");

            var leadSource = new ReviewedLeadSheetSource(
            [
                new MusicReviewEvent { Id = "ln1", Kind = "note", Label = "C4", Midi = 60, Start = 0.0, End = 0.8, Confidence = 0.95, Reviewed = true },
                new MusicReviewEvent { Id = "ln2", Kind = "note", Label = "E4", Midi = 64, Start = 0.0, End = 0.8, Confidence = 0.50, Reviewed = true },
                new MusicReviewEvent { Id = "ln3", Kind = "note", Label = "D4", Midi = 62, Start = 0.48, End = 1.0, Confidence = 0.90, Reviewed = true },
                new MusicReviewEvent { Id = "lw1", Kind = "word", SourceWordId = "lw1", Label = "can", Start = 0.0, End = 0.5, Reviewed = true },
                new MusicReviewEvent { Id = "lw2", Kind = "word", SourceWordId = "lw2", Label = "tar", Start = 0.5, End = 1.0, Reviewed = true }
            ], []);
            var simplifiedMono = LeadSheetSimplifier.Simplify(leadSource, new(), new(Subdivision: 8, MonophonicFitLyrics: true));
            var monoNotes = simplifiedMono.SimplifiedEvents.Where(e => e.Kind == "note").ToArray();
            assert(simplifiedMono.Stats.GridCollisions == 0 && monoNotes.Length == 2
                && monoNotes.Zip(monoNotes.Skip(1)).All(p => p.First.End <= p.Second.Start + 1e-6)
                && SheetMusicPdfExporter.ExportReviewedLeadSheet(ReviewedLeadSheetBuilder.Build(new(simplifiedMono.SimplifiedEvents, []), simplifiedMono.Options with { SimplifiedNotation = false, DetailedTiming = false })).Length > 500,
                "LeadSheetSimplifier MonophonicFitLyrics eliminates grid collisions/overlaps and builds a valid score PDF");
            using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            var canceled = false;
            try { await KaraokeChordAnalyzer.AnalyzeAsync(session, cancellation.Token); } catch (OperationCanceledException) { canceled = true; }
            assert(canceled, "Chord analysis honors cancellation before running the detector");
            if (live)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                var actual = await KaraokeChordAnalyzer.AnalyzeAsync(session, timeout.Token);
                assert(actual.Harmony?.PrimaryEngine == "chordino", "Actual WSL Chordino analyzes the local test audio without downloading music");
            }
        }
        finally { Directory.Delete(root, true); }
    }
}
