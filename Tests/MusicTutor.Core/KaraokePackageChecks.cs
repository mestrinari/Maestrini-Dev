using System.IO.Compression;
using MaestriniDev.Services.MusicTutor;
using NAudio.Wave;

internal static class KaraokePackageChecks
{
    internal static async Task RunAsync(Action<bool, string> assert)
    {
        var root = Path.Combine(Path.GetTempPath(), "panda-package-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var wave = Path.Combine(root, "voice.wav");
            using (var writer = new WaveFileWriter(wave, new WaveFormat(44100, 16, 1)))
                writer.Write(new byte[88200], 0, 88200);
            var session = new StemMixerSession(1,
                [new StemTrackState("Custom voice", wave, true, true, false, -12, 0.2f, 0.1, 0.9, 0.3)],
                -6, 0, false, 200, "default");
            var lyrics = new KaraokeLyricsDocument("1.0", "pt", "test", "test", 1,
                [new KaraokeLine(0.1, 0.5, "Teste", [new KaraokeWord("Teste", 0.1, 0.5)])], []);
            var pitch = new VocalPitchReference("1.0", "test", 1, 0.01, [new VocalPitchPoint(0.2, 220, 57, 1)]);
            var zip = Path.Combine(root, "package.zip");
            await KaraokePackageExporter.ExportAsync(zip, session, lyrics, 0, pitch, -120);
            var panda = Path.Combine(root, "Minha música.panda");
            var summary = new MaestroSongSummary(1, new string('a', 64), "Música de teste", "Artista informado",
                "qwen3:8b", "test-digest", DateTimeOffset.UtcNow,
                new MaestroAudioFacts(1, 44100, 1, -6, -12, 0, Enumerable.Repeat(-12d, 10).ToArray()),
                new MaestroTopics("Estética fornecida.", "Histórico informado.", "Curiosidades fornecidas.", "Comentário musical."),
                "Contexto fornecido com referência: https://example.com/fonte");
            var sheet = MaestroReferenceStore.Parse(await File.ReadAllTextAsync(MaestroReferenceChecks.FuelFixturePath));
            summary = summary with { KnownSong = new("Fuel", "Metallica", sheet.SongId, sheet.Work.Composers, sheet.Recording.Album,
                "Texto de teste fornecido pelo usuário."), References = [sheet] };
            await KaraokePackageExporter.ExportAsync(panda, session, lyrics, 0, pitch, -120, summary);
            var emptyLyricsPackage = Path.Combine(root, "empty.panda");
            await KaraokePackageExporter.ExportAsync(emptyLyricsPackage, session, lyrics with { Lines = [] }, 0, pitch, 0);
            var emptyImport = await KaraokePackageImporter.ImportAsync(emptyLyricsPackage, Path.Combine(root, "empty-library"));
            assert(emptyImport.Tracks.Length == 1, "A package with no recognized words can be reopened");
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var canceledLibrary = Path.Combine(root, "canceled-library");
            try
            {
                await KaraokePackageImporter.ImportAsync(emptyLyricsPackage, canceledLibrary, cancellation.Token);
                assert(false, "Canceled package import must not succeed");
            }
            catch (OperationCanceledException)
            {
                assert(!Directory.Exists(canceledLibrary) || Directory.GetFileSystemEntries(canceledLibrary).Length == 0,
                    "Canceled package import leaves no incomplete extraction");
            }
            File.Delete(wave);
            var pandaSession = await KaraokePackageImporter.ImportAsync(panda, Path.Combine(root, "panda-library"));
            assert(pandaSession.KaraokeOffsetMs == -120 && File.Exists(pandaSession.Tracks[0].Path),
                "Panda format exports and imports with audio and synchronization");
            assert(pandaSession.MaestroSummary?.Topics == summary.Topics && pandaSession.MaestroSummary.SourceContext == summary.SourceContext
                && pandaSession.MaestroSummary.ModelDigest == summary.ModelDigest,
                "Panda carries four Maestro topics and provenance without Ollama or original source audio");
            assert(pandaSession.MaestroContext?.Lyrics == summary.KnownSong.Lyrics && pandaSession.MaestroReferences[0].Sources.Length == 3,
                "Panda imports reference sources, authors and song context without consulting Ollama");
            var reexported = Path.Combine(root, "Reexportado.panda");
            await KaraokePackageExporter.ExportAsync(reexported, pandaSession, lyrics, 0, pitch, -120);
            var reimported = await KaraokePackageImporter.ImportAsync(reexported, Path.Combine(root, "reimported"));
            assert(reimported.MaestroSummary?.Topics == summary.Topics, "Reexporting a package preserves its imported Maestro summary");
            assert(pandaSession.PackagePath == Path.GetFullPath(panda), "Package retains its original file path for Save changes");
            const string draft = "Rascunho fornecido pelo usuário, ainda sem realinhar.";
            await KaraokePackageExporter.ExportAsync(panda, pandaSession with { MasterDb = -9 }, lyrics, 0, pitch, 140,
                lyricsDraft: draft);
            var savedChanges = await KaraokePackageImporter.ImportAsync(panda, Path.Combine(root, "saved-changes"));
            assert(savedChanges.KaraokeOffsetMs == 140 && savedChanges.MasterDb == -9 && savedChanges.LyricsDraft == draft,
                "Saving the same Panda file preserves changed mix, synchronization and pending lyric draft");
            var beforeFailure = File.ReadAllBytes(panda);
            var failedSave = false;
            try { await KaraokePackageExporter.ExportAsync(panda, savedChanges with { Tracks = [savedChanges.Tracks[0] with { Path = Path.Combine(root, "missing.wav") }] }, lyrics, 0, pitch, 140); }
            catch (FileNotFoundException) { failedSave = true; }
            assert(failedSave && beforeFailure.SequenceEqual(File.ReadAllBytes(panda)), "Failed package save leaves the original Panda file intact");
            var imported = await KaraokePackageImporter.ImportAsync(zip, Path.Combine(root, "library"));
            assert(imported.MaestroSummary is null, "Legacy ZIP without Maestro remains compatible");
            assert(File.Exists(imported.Tracks[0].Path), "Package restores audio without original source");
            assert(imported.KaraokeOffsetMs == -120 && imported.KaraokeVocalsTrack == 0,
                "Package restores synchronization and custom vocal track");
            assert(imported.Tracks[0].Muted && imported.Tracks[0].Offset == 0.3 && imported.Tracks[0].TrimStart == 0.1,
                "Package preserves mix and track timing");
            var loadedLyrics = await KaraokeSynchronizer.TryLoadAsync(KaraokeSynchronizer.DefaultSidecarPath(imported.Tracks[0].Path));
            assert(loadedLyrics?.Lines[0].Words[0].Start == 0.1, "Package preserves word timing");
            var loadedPitch = await VocalPitchAnalyzer.TryLoadAsync(VocalPitchAnalyzer.DefaultSidecarPath(imported.Tracks[0].Path));
            assert(loadedPitch?.Points.Count == 1, "Package preserves vocal pitch reference");
            var saved = await StemMixerSession.LoadAsync(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(imported.Tracks[0].Path))!, "karaoke.pandamix"));
            assert(saved.KaraokeOffsetMs == -120, "Imported session persists synchronization for reopening");
            var badZip = Path.Combine(root, "bad.zip");
            using (var archive = ZipFile.Open(badZip, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("../escape.txt").Open()))
                writer.Write("invalid");
            var rejected = false;
            try { await KaraokePackageImporter.ImportAsync(badZip, Path.Combine(root, "invalid")); }
            catch (InvalidDataException) { rejected = true; }
            assert(rejected && Directory.GetDirectories(Path.Combine(root, "invalid")).Length == 0,
                "Package rejects path traversal and cleans incomplete import");
            var libraryFolder = Path.Combine(root, "catalog"); Directory.CreateDirectory(libraryFolder);
            File.WriteAllText(Path.Combine(libraryFolder, "B.PANDA"), "");
            File.WriteAllText(Path.Combine(libraryFolder, "A.panda"), "");
            File.WriteAllText(Path.Combine(libraryFolder, "ignored.zip"), "");
            var entries = PandaPackageLibrary.List(libraryFolder);
            assert(entries.Length == 2 && entries[0].Name == "A.panda" && entries.All(e => Path.IsPathFullyQualified(e.Path)),
                "Library lists Panda files case-insensitively with full paths and stable ordering");

            // Verificação de espaço livre na importação de pacotes
            var diskRejected = false;
            try { KaraokePackageImporter.EnsureDiskSpaceAvailable(root, 100L * 1024 * 1024, simulatedAvailableBytes: 50L * 1024 * 1024); }
            catch (IOException) { diskRejected = true; }
            assert(diskRejected, "EnsureDiskSpaceAvailable rejects extraction when free space is below required size + margin");
            KaraokePackageImporter.EnsureDiskSpaceAvailable(root, 10L * 1024 * 1024, simulatedAvailableBytes: 200L * 1024 * 1024);

            // Contrato de telemetria KaraokeOperationTracker
            var tracker = new KaraokeOperationTracker("sess-test", maxHistory: 8);
            var gen = 1;
            var okVal = await tracker.RunAsync("Etapa", 1, () => gen, () => false, "t1", "swiftf0", "default",
                _ => Task.FromResult((42, KaraokeOperationState.Completed, (string?)new string('a', 64), 10, 0, new string('x', 300))),
                CancellationToken.None);
            var discarded = false;
            try
            {
                await tracker.RunAsync("Etapa2", 1, () => gen, () => false, "t1", "swiftf0", "default",
                    _ => { gen = 2; return Task.FromResult((0, KaraokeOperationState.Completed, (string?)null, 0, 0, "ok")); },
                    CancellationToken.None);
            }
            catch (OperationCanceledException) { discarded = true; }
            var history = tracker.GetHistory();
            assert(okVal == 42 && discarded && history.Count == 2
                && history[0].FinalState == KaraokeOperationState.Completed && history[0].Detail.Length <= 240
                && history[1].FinalState == KaraokeOperationState.DiscardedByContextChange,
                "KaraokeOperationTracker records bounded telemetry and discards stale-context completions");
        }
        finally { Directory.Delete(root, true); }
    }
}
