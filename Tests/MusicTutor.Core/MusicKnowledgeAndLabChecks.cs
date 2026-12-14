using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Knowledge;
using MaestriniDev.Services.MusicTutor.Rhythm;
using MaestriniDev.Services.PetAi;

internal static class MusicKnowledgeAndLabChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        CheckParametersAndProfiles(check);
        await CheckStoreChunkingAndRagAsync(check);
        await CheckRepeatedPackageImportAsync(check);
        await CheckRegressionFixesAsync(check);
    }

    private static void CheckParametersAndProfiles(Action<bool, string> check)
    {
        var wsl = new MusicWslConfiguration(name => name switch
        {
            "MAESTRINI_MUSIC_ANALYZER_SCRIPT_WSL" => "/home/dev/analyze_music.py",
            "MAESTRINI_MUSIC_ANALYZER_Piano_WSL" => "/home/dev/analyze_piano.py",
            _ => null
        });
        var defaultStart = wsl.BuildAnalysisStartInfo(MusicAiParameterProfile.Default.ToAnalysisOptions(MusicAnalysisMode.Full));
        check(!defaultStart.ArgumentList.Contains("--config-json"),
            "Default AI profile omits --config-json to preserve CLI compatibility and cache keys");

        var custom = MusicAiParameterProfile.Default with
        {
            Name = "Teste Custom",
            BasicPitch = new BasicPitchParameters(OnsetThreshold: 0.45, MelodiaTrick: true),
            Piano = new PianoParameters(OnsetThreshold: 0.22)
        };
        var customMusic = wsl.BuildAnalysisStartInfo(custom.ToAnalysisOptions(MusicAnalysisMode.Transcribe));
        var customPiano = wsl.BuildAnalysisStartInfo(custom.ToAnalysisOptions(MusicAnalysisMode.PianoTranscribe));
        check(customMusic.ArgumentList.Contains("--config-json") && customPiano.ArgumentList.Contains("--config-json"),
            "Custom AI parameters pass --config-json to music and piano workers");

        var vm = new MusicAiParametersViewModel();
        vm.BpOnsetThreshold = "2.5";
        var rejected = false;
        try { vm.BuildValidatedProfile("Inválido"); }
        catch (FormatException) { rejected = true; }
        check(rejected, "Invalid parameter value is rejected with FormatException");

        vm.ResetDefaults();
        vm.BpOnsetThreshold = "0.52";
        var built = vm.BuildValidatedProfile("Meu Perfil");
        check(Math.Abs(built.BasicPitch.OnsetThreshold - 0.52) < 1e-6 && MusicAiParameterProfile.Catalog.Count >= 30,
            "Parameter ViewModel validates edits and exposes full catalog descriptions");

        vm.PianoOnsetThreshold = "em edição";
        vm.ApplyUsePreset(AudioSettingsArea.Demucs, "cpu");
        var stems = vm.BuildValidatedProfile("Stems", AudioSettingsArea.Demucs);
        check(stems.Demucs == new DemucsParameters(0, 0.25, 5) && vm.PianoOnsetThreshold == "em edição",
            "A Demucs use preset only edits its own fields and validates independently of the piano");
        vm.ApplyUsePreset(AudioSettingsArea.Rhythm, "steady");
        var rhythm = vm.BuildValidatedProfile("Ritmo", AudioSettingsArea.Rhythm);
        check(rhythm.BeatThis.Dbn && rhythm.Tempo.MinimumSegmentIntervals == 8 && vm.BpOnsetThreshold == "0.52",
            "The steady pulse preset reaches the rhythm pipeline without changing transcription");
        vm.ApplyUsePreset(AudioSettingsArea.BasicPitch, "soft");
        var transcription = vm.BuildValidatedProfile("Basic Pitch", AudioSettingsArea.BasicPitch);
        check(transcription.BasicPitch.MelodiaTrick && transcription.BasicPitch.OnsetThreshold == 0.45,
            "The fingerpicking preset changes the validated Basic Pitch options");

        var storeDir = Directory.CreateTempSubdirectory("panda-profiles-");
        try
        {
            var profileStore = new MusicAiProfileStore(storeDir.FullName);
            profileStore.SaveCustom(built);
            var reloaded = profileStore.LoadAll();
            check(reloaded.Any(p => p.Name == "Meu Perfil" && Math.Abs(p.BasicPitch.OnsetThreshold - 0.52) < 1e-6),
                "Custom AI profile persists and reloads cleanly");
        }
        finally
        {
            storeDir.Delete(recursive: true);
        }
    }

    private static async Task CheckStoreChunkingAndRagAsync(Action<bool, string> check)
    {
        var root = Directory.CreateTempSubdirectory("panda-kb-");
        try
        {
            var kbDir = Path.Combine(root.FullName, "kb");
            var store = new MusicKnowledgeStore(kbDir);
            var wavA = Path.Combine(root.FullName, "valsa_a.wav");
            var stemGuitar = Path.Combine(root.FullName, "guitar_stem.wav");
            var wavB = Path.Combine(root.FullName, "rock_b.wav");
            File.WriteAllBytes(wavA, [10, 20, 30, 40]);
            File.WriteAllBytes(stemGuitar, [11, 21, 31, 41]);
            File.WriteAllBytes(wavB, [99, 98, 97, 96]);

            await store.RegisterStemLinksAsync(wavA, [stemGuitar]);

            var musicA1 = new MusicAnalysisResult("1.0", 44100, 12.0,
                new TunerComparisonResult(new Dictionary<string, PitchEngineResult>
                {
                    ["swiftf0"] = new("swiftf0", 110.0, 0.94, 45.0, [new(0.5, 110.0, 0.94)])
                }),
                new ChordsComparisonResult(new Dictionary<string, ChordEngineResult>
                {
                    ["chordino"] = new("chordino", 80.0, [
                        new("A:min", 0.0, 4.0),
                        new("D:min", 4.0, 8.0),
                        new("E:7", 8.0, 12.0)
                    ])
                }),
                [],
                new TranscriptionResult("basic_pitch", 200.0, [
                    new(0.0, 1.0, 57, "A3", 0.8),
                    new(4.0, 5.0, 62, "D4", 0.75),
                    new(8.5, 9.5, 64, "E4", 0.82)
                ], [new(0.1, 3.8)]));

            var customProfile = MusicAiParameterProfile.BuiltInProfiles[1];
            var musicA2 = musicA1 with
            {
                Transcription = musicA1.Transcription! with
                {
                    Notes = [.. musicA1.Transcription.Notes, new(9.5, 10.0, 69, "A4", 0.7)]
                }
            };

            var rhythmA = new RhythmAnalysis(2, 12.0,
                [new(0, true, null), new(0.5, false, null)],
                [new(0, 12.0, 120.0, 120.0, 1, 4, TempoTrend.Stable)],
                [new(0, 12.0, 4, 4, 1)]);
            var structA = new StructureEstimate(2, "msaf-foote", 12.0, [6.0]);

            var h1 = MusicSessionSummarizer.BuildPayload(musicA1, "violao").Harmony;
            var (songA, run1) = await store.RecordRunAndReindexAsync(wavA, AnalysisRunKind.Full,
                MusicAiParameterProfile.Default, musicA1, h1, rhythmA, structA, -14.2, -1.1);
            var (_, run2) = await store.RecordRunAndReindexAsync(stemGuitar, AnalysisRunKind.Transcribe,
                customProfile, musicA2, h1, null, null, null, null);

            check(run1.SongId == run2.SongId && songA.Title == "valsa_a",
                "Stem audio links to its parent SongId cleanly");

            var merged = AnalysisFusionEngine.Merge(songA.SongId, "valsa_a.wav", songA.PrimaryAudioSha256, 12.0, 44100,
                run1, run1, run2, run1, run1, run1);
            songA = store.SaveMergedComposite(merged.MergedRun);
            check(merged.Music.Transcription?.Notes.Count == 4 && merged.Rhythm?.Tempo[0].StartBpm == 120.0,
                "AnalysisFusionEngine merges tuner, harmony, rhythm, structure and notes across runs");

            var updatedRhythm = rhythmA with { Tempo = [rhythmA.Tempo[0] with { StartBpm = 90, EndBpm = 90 }] };
            (songA, _) = await store.RecordRunAndReindexAsync(wavA, AnalysisRunKind.Rhythm,
                MusicAiParameterProfile.Default, null, null, updatedRhythm, null, null, null);
            check(songA.AverageBpm == 90 && store.LoadChunks(songA.SongId)
                .Any(c => c.Kind == MusicChunkKind.SongProfile && c.Text.Contains("4 notas")),
                "New rhythm supersedes the merged rhythm and keeps its transcription");
            check(await store.ResolveSongIdAsync(stemGuitar) == songA.SongId,
                "Reopening an indexed stem resolves the original song by its hash");

            await store.RecordRunAndReindexAsync(wavB, AnalysisRunKind.Full,
                MusicAiParameterProfile.Default,
                new MusicAnalysisResult("1.0", 44100, 4.0, null, null, [],
                    new TranscriptionResult("basic_pitch", 50.0, [new(0.0, 1.0, 48, "C3", 0.9)])),
                null, null, null, null, null);

            store.AddUserNote(songA.SongId, "Praticar o salto para E7 no compasso 5.", 8.0, 10.0);
            var chunksA = store.LoadChunks(songA.SongId);
            check(chunksA.Any(c => c.Kind == MusicChunkKind.SongProfile)
                && chunksA.Any(c => c.Kind == MusicChunkKind.SectionSummary)
                && chunksA.Any(c => c.Kind == MusicChunkKind.MeasureWindow)
                && chunksA.Any(c => c.Kind == MusicChunkKind.ExperimentDiff)
                && chunksA.Any(c => c.Kind == MusicChunkKind.UserAnnotation),
                "MusicalChunkBuilder creates all five semantic chunk families per song");

            var citation = "#1";
            var handler = new StubRagHandler(request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path == "/api/tags")
                {
                    var tags = JsonSerializer.Serialize(new { models = new[] { new { name = "qwen3:4b" }, new { name = "nomic-embed-text:latest" } } });
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(tags, Encoding.UTF8, "application/json") };
                }
                if (path == "/api/embed")
                {
                    using var body = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                    var inputs = body.RootElement.GetProperty("input").EnumerateArray().ToArray();
                    var vecs = inputs.Select(el =>
                    {
                        var text = el.GetString() ?? "";
                        return text.Contains("E7") || text.Contains("compasso 5", StringComparison.OrdinalIgnoreCase)
                            ? new[] { 0.9, 0.1, 0.0 }
                            : new[] { 0.1, 0.9, 0.0 };
                    }).ToArray();
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { embeddings = vecs })) };
                }
                var chat = JsonSerializer.Serialize(new
                {
                    done = true,
                    message = new
                    {
                        role = "assistant",
                        content = JsonSerializer.Serialize(new
                        {
                            resposta = "No compasso 5 entra o acorde E7.",
                            citacoes = new[] { citation },
                            sugestao_pratica = "Treine D:min -> E:7 em loop.",
                            fala_curta_panda = "No compasso cinco aparece o Mi com sétima!"
                        })
                    }
                });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(chat, Encoding.UTF8, "application/json") };
            });

            using var client = new HttpClient(handler);
            var cfg = new PetChatConfiguration("qwen3:4b", 11434, TimeSpan.FromSeconds(10));
            var models = await MusicEmbeddingClient.ListInstalledModelsAsync(client, cfg);
            check(models.EmbeddingModels.Contains("nomic-embed-text:latest") && models.ChatModels.Contains("qwen3:4b"),
                "Ollama tags parser separates embedding and chat models");

            songA = await MusicEmbeddingClient.IndexSongEmbeddingsAsync(store, songA.SongId, "nomic-embed-text:latest", client, cfg);
            var qVec = (await MusicEmbeddingClient.EmbedBatchAsync(client, ["Onde aparece o E7 no compasso 5?"], "nomic-embed-text:latest", cfg))[0];
            var search = MusicRagRetriever.Search(store, songA.SongId, "Onde aparece o E7 no compasso 5?", qVec,
                topK: 4, embeddingModel: "nomic-embed-text");
            check(search.UsedVectors
                && search.Hits.All(h => h.Chunk.SongId == songA.SongId)
                && search.Hits.Any(h => h.MatchedScope),
                "Hybrid RAG search isolates by SongId and applies measure scope boost");

            var mismatchedVectors = MusicRagRetriever.Search(store, songA.SongId, "E7", qVec, embeddingModel: "another-embed");
            check(!mismatchedVectors.UsedVectors && mismatchedVectors.Hits.All(hit => hit.Bm25Score > 0),
                "Vectors from a different model are ignored even when their dimensions match");
            var missingEvidence = MusicRagRetriever.Search(store, songA.SongId, "Qual o xilofone?");
            var outsideSong = MusicRagRetriever.Search(store, songA.SongId, "E7 no compasso 99");
            check(missingEvidence.Hits.Length == 0 && outsideSong.Hits.Length == 0,
                "Lexical search excludes unrelated chunks and respects explicit measures");

            var lexicalFallback = MusicRagRetriever.Search(store, songA.SongId, "loudness dBFS", queryVector: null, topK: 3);
            check(!lexicalFallback.UsedVectors && lexicalFallback.Hits.Length > 0,
                "RAG search degrades cleanly to BM25 lexical ranking when embeddings are absent");

            var ragReply = await MusicRagChatService.AskAsync(client, "Qual acorde entra no compasso 5?", search, cfg);
            check(ragReply.Answer.Contains("E7") && ragReply.Citations.Length == 1,
                "MusicRagChatService returns validated structured answer with citations");
            citation = "#99";
            var rejectedCitation = false;
            try { await MusicRagChatService.AskAsync(client, "Qual acorde entra no compasso 5?", search, cfg); }
            catch (InvalidDataException) { rejectedCitation = true; }
            check(rejectedCitation, "The chat service rejects citations outside the retrieved context");

            var pkgPath = Path.Combine(root.FullName, "valsa_a.pandakb.zip");
            store.ExportSongPackage(songA.SongId, pkgPath);
            var importedRoot = Path.Combine(root.FullName, "kb2");
            var store2 = new MusicKnowledgeStore(importedRoot);
            var imported = store2.ImportSongPackage(pkgPath);
            check(imported.SongId == songA.SongId && store2.LoadChunks(imported.SongId).Count == chunksA.Count,
                "Song knowledge package exports and imports cleanly");

            var unsafeZip = Path.Combine(root.FullName, "unsafe.pandakb.zip");
            using (var zip = ZipFile.Open(unsafeZip, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("../evil.txt");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("bad");
            }
            var blocked = false;
            try { store2.ImportSongPackage(unsafeZip); }
            catch (InvalidDataException) { blocked = true; }
            check(blocked, "Knowledge package import blocks zip-slip path traversal");

            store.AddUserNote(songA.SongId, "Repetir passagem lenta");
            store.AddUserNote(songA.SongId, "Repetir passagem lenta");
            var dupChunks = store.LoadChunks(songA.SongId);
            var dupSearch = MusicRagRetriever.Search(store, songA.SongId, "Repetir passagem lenta");
            check(dupChunks.Select(c => c.ChunkId).Distinct(StringComparer.Ordinal).Count() == dupChunks.Count
                && dupSearch.Hits.Length > 0,
                "Duplicate annotation texts created in the same minute keep distinct ChunkIds and searchable index");

            var embedRequestCount = 0;
            using var batchedClient = new HttpClient(new StubRagHandler(request =>
            {
                Interlocked.Increment(ref embedRequestCount);
                using var body = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                var inputs = body.RootElement.GetProperty("input").EnumerateArray().ToArray();
                var vecs = inputs.Select(_ => new[] { 0.5, 0.5, 0.0 }).ToArray();
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { embeddings = vecs }))
                };
            }));
            var batchedSong = await MusicEmbeddingClient.IndexSongEmbeddingsAsync(
                store, songA.SongId, "nomic-embed-text:latest", batchedClient, cfg, token: default, batchSize: 2);
            check(embedRequestCount >= 3 && batchedSong.EmbeddedChunkCount == batchedSong.ChunkCount,
                "IndexSongEmbeddingsAsync partitions chunks into bounded batches without losing vectors");

            var concurrentStoreA = new MusicKnowledgeStore(kbDir);
            var concurrentStoreB = new MusicKnowledgeStore(kbDir);
            var noteBeforeCount = store.LoadSong(songA.SongId)!.UserNotes.Length;
            var runBeforeCount = store.LoadRuns(songA.SongId).Count;
            await Task.WhenAll(
                Task.Run(() => concurrentStoreA.AddUserNote(songA.SongId, "Nota concorrente A")),
                Task.Run(() => concurrentStoreB.AddUserNote(songA.SongId, "Nota concorrente B")),
                concurrentStoreA.RecordRunAndReindexAsync(wavA, AnalysisRunKind.Loudness,
                    MusicAiParameterProfile.Default, null, null, null, null, -13.5, -1.2),
                Task.Run(() => concurrentStoreB.SaveEmbeddings(songA.SongId, "nomic-embed-text:latest", 3,
                    [new SongChunkVector(dupChunks[0].ChunkId, [1f, 0f, 0f])])));
            var afterSong = store.LoadSong(songA.SongId)!;
            check(afterSong.UserNotes.Length == noteBeforeCount + 2
                && store.LoadRuns(songA.SongId).Count == runBeforeCount + 1
                && store.LoadCatalog().Any(s => s.SongId == songA.SongId),
                "Concurrent store mutations preserve all notes, runs and catalog integrity");
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static async Task CheckRepeatedPackageImportAsync(Action<bool, string> check)
    {
        var root = Directory.CreateTempSubdirectory("panda-kb-reimport-");
        try
        {
            var source = new MusicKnowledgeStore(Path.Combine(root.FullName, "source"));
            var localRoot = Path.Combine(root.FullName, "local");
            var local = new MusicKnowledgeStore(localRoot);
            var wav = Path.Combine(root.FullName, "ensaio.wav");
            File.WriteAllBytes(wav, [10, 11, 12, 13]);
            Task<(KnowledgeSongEntry Song, AnalysisRunRecord Run)> Record(MusicKnowledgeStore store, double lufs) =>
                store.RecordRunAndReindexAsync(wav, AnalysisRunKind.Loudness, MusicAiParameterProfile.Default,
                    null, null, null, null, lufs, -1.0);

            var (song, originalRun) = await Record(source, -18);
            var (_, removedRun) = await Record(source, -17);
            var songId = song.SongId;
            var originalNote = source.AddUserNote(songId, "Anotação do pacote inicial", 1, 2).UserNotes.Single();
            var initialPackage = Path.Combine(root.FullName, "initial.pandakb.zip");
            source.ExportSongPackage(songId, initialPackage);
            local.ImportSongPackage(initialPackage);

            var (_, localRun) = await Record(local, -16);
            var localNote = local.AddUserNote(songId, "Anotação feita aqui", 3, 4).UserNotes.Last();
            var editedNote = originalNote with { Text = "Anotação revisada aqui", EndSeconds = 2.5 };
            var localSong = local.DeleteRun(songId, removedRun.RunId) with
            {
                Title = "Título ajustado no destino",
                UserNotes = [editedNote, localNote]
            };
            var songDir = Path.Combine(localRoot, "songs", songId);
            File.WriteAllText(Path.Combine(songDir, "song.json"), JsonSerializer.Serialize(localSong));
            var editedRunPath = Path.Combine(songDir, "runs", originalRun.RunId + ".json");
            File.WriteAllText(editedRunPath, JsonSerializer.Serialize(originalRun with { IntegratedLufs = -20 }));
            var editedRunBytes = File.ReadAllBytes(editedRunPath);

            var (_, newRun) = await Record(source, -15);
            var newNote = source.AddUserNote(songId, "Anotação nova do pacote", 5, 6).UserNotes.Last();
            var updatedPackage = Path.Combine(root.FullName, "next.pandakb.zip");
            source.ExportSongPackage(songId, updatedPackage);

            foreach (var package in new[] { updatedPackage, updatedPackage, initialPackage })
            {
                local.ImportSongPackage(package);
                var reopened = new MusicKnowledgeStore(localRoot);
                var surviving = reopened.LoadSong(songId)!;
                check(surviving.Title == localSong.Title && surviving.UserNotes.SequenceEqual([editedNote, localNote, newNote]),
                    "Reimport preserves the local title, the edited note and its interval, and adds a new note once");

                var runs = reopened.LoadRuns(songId);
                check(runs.Count == 3 && runs.Select(run => run.RunId).ToHashSet().SetEquals([originalRun.RunId, localRun.RunId, newRun.RunId])
                    && File.ReadAllBytes(editedRunPath).SequenceEqual(editedRunBytes),
                    "Reimport preserves edited analysis bytes and a local deletion, adding each new analysis once");
                check(reopened.LoadCatalog().Single().RunCount == runs.Count
                    && reopened.LoadChunks(songId).Count(chunk => chunk.Kind == MusicChunkKind.UserAnnotation) == 3,
                    "Reimport rebuilds the catalog and note index from the surviving content");
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static async Task CheckRegressionFixesAsync(Action<bool, string> check)
    {
        // 1. Harte/MIREX inversion & break merging across N
        check(MusicSessionSummarizer.NormalizeChordLabel("C:maj/3") == "C/E"
            && MusicSessionSummarizer.NormalizeChordLabel("A:min/b3") == "Am/C",
            "MusicSessionSummarizer translates Harte/MIREX chord inversions");
        var chordsWithRest = MusicSessionSummarizer.FilterAndMergeChords([
            new("C:maj", 0.0, 2.0),
            new("N", 2.0, 6.0),
            new("C:maj", 6.0, 8.0)
        ]);
        check(chordsWithRest.Count == 2 && chordsWithRest[0].EndSeconds == 2.0 && chordsWithRest[1].StartSeconds == 6.0,
            "FilterAndMergeChords does not merge identical chords across N silence");

        // 2. BM25 preserves note 'Dó' and MeasureRegex parses en-dash ranges
        var tokens = MusicBm25Index.Tokenize("Acorde Dó maior e C/G");
        check(tokens.Contains("do") && tokens.Contains("c/g") && tokens.Contains("c") && tokens.Contains("g"),
            "MusicBm25Index preserves 'do' (Dó) and indexes slash chord parts");
        var enDashScope = MusicRagRetriever.ParseScope("Veja os compassos 8–4 e comp. 12");
        check(enDashScope.MeasureStart == 4 && enDashScope.MeasureEnd == 12,
            "MusicRagRetriever parses en-dash, reversed bounds, and multiple measure references");

        // 3. Embedding preservation across complementary Loudness run & rejection of disallowed zip entry
        var dir = Directory.CreateTempSubdirectory("panda-reg-");
        try
        {
            var wav = Path.Combine(dir.FullName, "reg.wav");
            File.WriteAllBytes(wav, [1, 2, 3, 4, 5, 6, 7, 8]);
            var store = new MusicKnowledgeStore(Path.Combine(dir.FullName, "kb"));
            var harmony = new HarmonicSummary("C major", 0.9, "chordino", [new("C", "I", 0, 4)]);
            var (song1, _) = await store.RecordRunAndReindexAsync(
                wav, AnalysisRunKind.Chords, MusicAiParameterProfile.Default, null, harmony, null, null, null, null);
            var chunks1 = store.LoadChunks(song1.SongId);
            var vecs = chunks1.Select(c => new SongChunkVector(c.ChunkId, [1f, 0f])).ToArray();
            var embedded = store.SaveEmbeddings(song1.SongId, "nomic-embed-text", 2, vecs);
            var (songAfterLoudness, loudnessRun) = await store.RecordRunAndReindexAsync(
                wav, AnalysisRunKind.Loudness, MusicAiParameterProfile.Default, null, null, null, null, -14.2, -1.1);
            check(songAfterLoudness.EmbeddedChunkCount >= embedded.EmbeddedChunkCount - 1 && songAfterLoudness.EmbeddedChunkCount > 0,
                "Complementary Loudness run preserves stable musical chunk embeddings");

            var afterDelete = store.DeleteRun(songAfterLoudness.SongId, loudnessRun.RunId);
            check(afterDelete.IntegratedLufs is null && afterDelete.SamplePeakDbfs is null,
                "DeleteRun clears phantom loudness metadata when last loudness run is removed");

            var badZip = Path.Combine(dir.FullName, "bad.pandakb.zip");
            using (var zip = ZipFile.Open(badZip, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("payload.exe");
                using var w = new StreamWriter(entry.Open());
                w.Write("not-allowed");
            }
            var rejectedPayload = false;
            try { store.ImportSongPackage(badZip); }
            catch (InvalidDataException) { rejectedPayload = true; }
            check(rejectedPayload, "ImportSongPackage rejects disallowed files outside whitelist");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private sealed class StubRagHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
