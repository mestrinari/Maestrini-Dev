using System.IO;
using MaestriniDev.Services.MusicTutor;

internal static class KaraokeLyricsChecks
{
    public static async Task RunAsync(Action<bool, string> assert)
    {
        var doc = new KaraokeLyricsDocument(
            "1.0",
            "pt",
            "large-v3",
            "wav2vec2-ctc",
            12.0,
            [
                new KaraokeLine(2.0, 4.0, "Quando a noite", [
                    new KaraokeWord("Quando", 2.0, 2.6, 0.92),
                    new KaraokeWord("a", 2.6, 2.8, 0.88),
                    new KaraokeWord("noite", 2.8, 4.0, 0.95)
                ]),
                new KaraokeLine(6.0, 8.0, "chega devagar", [
                    new KaraokeWord("chega", 6.0, 6.8, 0.91),
                    new KaraokeWord("devagar", 6.8, 8.0, 0.94)
                ])
            ],
            []);

        var before = KaraokeSynchronizer.FindState(doc, 1.0);
        assert(before.LineIndex == -1 && before.WordIndex == -1, "Karaoke before first line is empty");

        var startWord = KaraokeSynchronizer.FindState(doc, 2.0);
        assert(startWord.LineIndex == 0 && startWord.WordIndex == 0 && Math.Abs(startWord.WordProgress) < 1e-6,
            "Karaoke at start of first word has progress 0");

        var midWord = KaraokeSynchronizer.FindState(doc, 2.3);
        assert(midWord.LineIndex == 0 && midWord.WordIndex == 0 && Math.Abs(midWord.WordProgress - 0.5) < 1e-6,
            "Karaoke at midpoint of first word has progress 0.5");

        var lastWord = KaraokeSynchronizer.FindState(doc, 3.4);
        assert(lastWord.LineIndex == 0 && lastWord.WordIndex == 2 && Math.Abs(lastWord.WordProgress - 0.5) < 1e-6,
            "Karaoke highlights third word at 3.4s");

        var gapShort = KaraokeSynchronizer.FindState(doc, 5.0);
        assert(gapShort.LineIndex == 0, "Karaoke keeps previous line in short inter-line gap");

        var after = KaraokeSynchronizer.FindState(doc, 10.5);
        assert(after.LineIndex == -1, "Karaoke after last line is empty");

        var lrc = KaraokeSynchronizer.ExportEnhancedLrc(doc);
        assert(lrc.Contains("[00:02.00] <00:02.00> Quando <00:02.60> a <00:02.80> noite", StringComparison.Ordinal),
            "Enhanced LRC exports line and word timestamps");

        var tempDir = Path.Combine(Path.GetTempPath(), $"panda-karaoke-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var vocalsPath = Path.Combine(tempDir, "vocals.wav");
            var sidecar = KaraokeSynchronizer.DefaultSidecarPath(vocalsPath);
            await KaraokeSynchronizer.SaveAsync(sidecar, doc);
            var loaded = await KaraokeSynchronizer.TryLoadAsync(sidecar);
            assert(loaded is not null && loaded.Lines.Count == 2 && loaded.Lines[1].Words[1].Text == "devagar",
                "Karaoke JSON round-trip preserves lines and words");

            var secondSource = Path.Combine(tempDir, "other.wav");
            var secondSidecar = KaraokeSynchronizer.DefaultSidecarPath(secondSource);
            await KaraokeSynchronizer.SaveAsync(secondSidecar, doc with { Lines = [] });
            assert(sidecar != secondSidecar && (await KaraokeSynchronizer.TryLoadAsync(sidecar))?.Lines.Count == 2 &&
                VocalPitchAnalyzer.DefaultSidecarPath(vocalsPath) != VocalPitchAnalyzer.DefaultSidecarPath(secondSource),
                "WAVs in the same folder retain independent lyrics and pitch paths");
            await File.WriteAllTextAsync(secondSidecar, """{"schema_version":"1.0","lines":[{"words":null}],"warnings":null}""");
            assert(await KaraokeSynchronizer.TryLoadAsync(secondSidecar) is null, "Malformed lyrics are rejected at the file boundary");
            var line = doc.Lines[0];
            var withSyllables = line.Words[0] with { Syllables = [new("Quando", 2, 2.6, 0, 6)] };
            var original = doc with { Lines = [line with { Words = [withSyllables, .. line.Words.Skip(1)] }, doc.Lines[1]] };
            assert(KaraokeSyllableAlignment.PrepareAugmentation(original, doc).Lines[0].Words[0].Syllables?.Count == 1,
                "A missing proposal retains existing syllables");

            // F09: contagem explícita de sílabas preservadas por ausência de proposta vs. rejeitadas
            var wordA = new KaraokeWord("Quando", 2.0, 2.6, 0.92, Syllables: [new("Quan", 2.0, 2.3, 0, 4), new("do", 2.3, 2.6, 4, 2)]);
            var wordB = new KaraokeWord("a", 2.6, 2.8, 0.88, Syllables: [new("a", 2.6, 2.8, 0, 1)]);
            var wordC = new KaraokeWord("noite", 2.8, 4.0, 0.95, Syllables: [new("noi", 2.8, 3.3, 0, 3), new("te", 3.3, 4.0, 3, 2)]);
            var origMulti = doc with { Lines = [new KaraokeLine(2.0, 4.0, "Quando a noite", [wordA, wordB, wordC])] };
            var propMulti = doc with
            {
                Lines =
                [
                    new KaraokeLine(2.0, 4.0, "Quando a noite", [
                        wordA with { Syllables = [new("Quan", 2.0, 2.25, 0, 4), new("do", 2.25, 2.6, 4, 2)] }, // válida
                        wordB with { Syllables = [new("a", 2.6, 2.6, 0, 1)] }, // inválida (duração zero)
                        wordC with { Syllables = null } // ausente
                    ])
                ]
            };
            var augMulti = KaraokeSyllableAlignment.PrepareAugmentation(origMulti, propMulti);
            assert(augMulti.Lines[0].Words[0].Syllables![0].End == 2.25
                && augMulti.Lines[0].Words[1].Syllables!.SequenceEqual(wordB.Syllables!)
                && augMulti.Lines[0].Words[2].Syllables!.SequenceEqual(wordC.Syllables!)
                && augMulti.Warnings.Any(w => w.Contains("1 palavra(s) sem nova proposta silábica mantiveram a divisão anterior."))
                && augMulti.Warnings.Any(w => w.Contains("1 palavra(s) com limites silábicos inválidos foram ignoradas")),
                "PrepareAugmentation preserves prior syllables and reports both rejected and missing counts");

            // F03: validação estrita de sílabas ao carregar JSON
            var invalidSylPath = Path.Combine(tempDir, "invalid-syl.json");
            var badSylDoc = origMulti with
            {
                Lines = [new KaraokeLine(2.0, 4.0, "Quando a noite", [
                    wordA with { Syllables = [new("Quan", 2.0, 2.3, 0, 99)] }, // character_length incorreto
                    wordB with { Syllables = null },
                    wordC with { Syllables = null }
                ])]
            };
            await File.WriteAllTextAsync(invalidSylPath, System.Text.Json.JsonSerializer.Serialize(badSylDoc));
            assert(await KaraokeSynchronizer.TryLoadAsync(invalidSylPath) is null,
                "Invalid syllable character range is rejected when loading lyrics JSON");
            var badConfDoc = origMulti with
            {
                Lines = [new KaraokeLine(2.0, 4.0, "Quando a noite", [
                    wordA with { Syllables = [new("Quan", 2.0, 2.3, 0, 4, 1.5), new("do", 2.3, 2.6, 4, 2, 0.9)] },
                    wordB with { Syllables = null },
                    wordC with { Syllables = null }
                ])]
            };
            var badConfRejected = false;
            try { KaraokeSynchronizer.Validate(badConfDoc); } catch (InvalidDataException) { badConfRejected = true; }
            assert(badConfRejected, "Validate rejects out-of-range syllable confidence");

            // F01: SHA-256 no sidecar e migração inequívoca de legado
            var hashDir = Path.Combine(tempDir, "sha-check");
            Directory.CreateDirectory(hashDir);
            var wavA = Path.Combine(hashDir, "voz.wav");
            await File.WriteAllBytesAsync(wavA, [1, 2, 3, 4]);
            var hashA = await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(wavA, CancellationToken.None);
            var legacyPath = Path.Combine(hashDir, KaraokeSynchronizer.SidecarFileName);
            await KaraokeSynchronizer.SaveAsync(legacyPath, doc with { SourceSha256 = hashA });
            var migrated = await KaraokeSynchronizer.TryLoadForSourceAsync(wavA, packaged: false);
            assert(migrated is not null && migrated.SourceSha256 == hashA && File.Exists(KaraokeSynchronizer.DefaultSidecarPath(wavA)),
                "TryLoadForSourceAsync loads matching SHA-256 and migrates unambiguous legacy lyrics sidecar");
            await File.WriteAllBytesAsync(wavA, [9, 8, 7, 6]); // conteúdo alterado mantendo o mesmo nome
            assert(await KaraokeSynchronizer.TryLoadForSourceAsync(wavA, packaged: false) is null,
                "TryLoadForSourceAsync rejects sidecar when WAV content hash no longer matches");

            // LyricsRevision semântico vs. metadados de execução
            var baseRev = MusicEventReview.LyricsRevision(origMulti);
            var metadataChanged = origMulti with
            {
                Model = "medium",
                AlignmentEngine = "faster-whisper",
                LatencyMs = 999.5,
                SourceSha256 = new string('a', 64),
                Warnings = ["Aviso qualquer"],
                Lines =
                [
                    origMulti.Lines[0] with
                    {
                        Words =
                        [
                            origMulti.Lines[0].Words[0] with { Confidence = 0.12 },
                            .. origMulti.Lines[0].Words.Skip(1)
                        ]
                    }
                ]
            };
            assert(MusicEventReview.LyricsRevision(metadataChanged) == baseRev,
                "LyricsRevision ignores warnings, latency, model, source_sha256 and confidence metadata");
            var textChanged = origMulti with
            {
                Lines = [origMulti.Lines[0] with { Text = "Quando a madrugada", Words = [origMulti.Lines[0].Words[0] with { Text = "Quando" }, .. origMulti.Lines[0].Words.Skip(1)] }]
            };
            assert(MusicEventReview.LyricsRevision(textChanged) != baseRev,
                "LyricsRevision changes when lyric text changes");
            var legacyRev = MusicEventReview.LegacyLyricsRevision(origMulti);
            assert(MusicEventReview.MatchesLyricsRevision(legacyRev, origMulti with { SourceSha256 = new string('b', 64) }),
                "MatchesLyricsRevision accepts legacy revisions saved before source_sha256");

            var scriptPath = Path.Combine(tempDir, "transcribe_lyrics.py");
            await File.WriteAllTextAsync(scriptPath, "# dummy");
            var wslConfig = new MusicWslConfiguration(name => name switch
            {
                "MAESTRINI_LYRICS_SCRIPT_WSL" => "/tmp/transcribe_lyrics.py",
                _ => null
            });

            var health = wslConfig.BuildLyricsHealthStartInfo();
            assert(health.ArgumentList.Contains("--mode") && health.ArgumentList.Contains("health"),
                "BuildLyricsHealthStartInfo configures health mode");

            var transcribe = wslConfig.BuildLyricsTranscribeStartInfo(vocalsPath, "large-v3", "pt", useCtcAlignment: true, allowDownload: false);
            assert(transcribe.ArgumentList.Contains("transcribe") && transcribe.ArgumentList.Contains("large-v3")
                && transcribe.ArgumentList.Contains("pt") && !transcribe.ArgumentList.Contains("--no-ctc-align"),
                "BuildLyricsTranscribeStartInfo passes model, language, and CTC alignment");

            var lyricsTxt = Path.Combine(tempDir, "lyrics.txt");
            var align = wslConfig.BuildLyricsAlignStartInfo(vocalsPath, lyricsTxt, "pt", allowDownload: false);
            assert(align.ArgumentList.Contains("align") && align.ArgumentList.Contains("--lyrics-file"),
                "BuildLyricsAlignStartInfo passes align mode and lyrics file");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}

