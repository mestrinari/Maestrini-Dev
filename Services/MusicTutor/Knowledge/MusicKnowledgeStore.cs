using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Services.MusicTutor.Knowledge;

internal sealed class MusicKnowledgeStore(string? rootDirectory = null)
{
    private const long MaxPackageBytes = 64L * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> StoreGates = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private readonly string _root = Path.GetFullPath(rootDirectory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev", "MusicTutor", "KnowledgeBase"));

    private SemaphoreSlim Gate => StoreGates.GetOrAdd(_root, _ => new SemaphoreSlim(1, 1));

    internal string RootDirectory => _root;

    private string CatalogPath => Path.Combine(_root, "catalog.json");
    private string SongDir(string songId) => Path.Combine(_root, "songs", ValidateSongId(songId));
    private string SongJsonPath(string songId) => Path.Combine(SongDir(songId), "song.json");
    private string RunsDir(string songId) => Path.Combine(SongDir(songId), "runs");
    private string ChunksPath(string songId) => Path.Combine(SongDir(songId), "chunks.json");
    private string VectorsPath(string songId) => Path.Combine(SongDir(songId), "vectors.json");

    internal static async Task<string> ComputeAudioHashAsync(string audioPath, CancellationToken token = default) =>
        await StageArtifactStore.HashFileAsync(audioPath, token).ConfigureAwait(false);

    internal static string DeriveSongId(string audioSha256) =>
        audioSha256.Trim().ToLowerInvariant()[..24];

    internal async Task<string> ResolveSongIdAsync(string audioPath, CancellationToken token = default)
    {
        var hash = await ComputeAudioHashAsync(audioPath, token).ConfigureAwait(false);
        var catalog = LoadCatalog();
        var linked = catalog.FirstOrDefault(song =>
            string.Equals(song.PrimaryAudioSha256, hash, StringComparison.OrdinalIgnoreCase)
            || song.LinkedAudioHashes.Contains(hash, StringComparer.OrdinalIgnoreCase));
        return linked?.SongId ?? DeriveSongId(hash);
    }

    internal IReadOnlyList<KnowledgeSongEntry> LoadCatalog()
    {
        Gate.Wait();
        try { return LoadCatalogUnlocked(throwOnError: false); }
        finally { Gate.Release(); }
    }

    private IReadOnlyList<KnowledgeSongEntry> LoadCatalogUnlocked(bool throwOnError)
    {
        if (!File.Exists(CatalogPath))
            return [];
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var entries = JsonSerializer.Deserialize<KnowledgeSongEntry[]>(File.ReadAllText(CatalogPath, Encoding.UTF8));
                return entries?.OrderByDescending(e => e.UpdatedAtUtc).ToArray() ?? [];
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(40 * (attempt + 1));
            }
            catch (Exception ex) when (!throwOnError && ex is IOException or JsonException)
            {
                return [];
            }
        }
    }

    internal KnowledgeSongEntry? LoadSong(string songId)
    {
        Gate.Wait();
        try { return LoadSongUnlocked(songId); }
        finally { Gate.Release(); }
    }

    private KnowledgeSongEntry? LoadSongUnlocked(string songId)
    {
        var path = SongJsonPath(songId);
        if (!File.Exists(path))
            return null;
        try
        {
            return JsonSerializer.Deserialize<KnowledgeSongEntry>(File.ReadAllText(path, Encoding.UTF8));
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    internal IReadOnlyList<AnalysisRunRecord> LoadRuns(string songId)
    {
        Gate.Wait();
        try { return LoadRunsUnlocked(songId); }
        finally { Gate.Release(); }
    }

    private IReadOnlyList<AnalysisRunRecord> LoadRunsUnlocked(string songId)
    {
        var dir = RunsDir(songId);
        if (!Directory.Exists(dir))
            return [];
        var list = new List<AnalysisRunRecord>();
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            try
            {
                var run = JsonSerializer.Deserialize<AnalysisRunRecord>(File.ReadAllText(file, Encoding.UTF8));
                if (run is not null)
                    list.Add(run);
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
            }
        }
        return list.OrderBy(r => r.CreatedAtUtc).ToArray();
    }

    internal IReadOnlyList<MusicKnowledgeChunk> LoadChunks(string songId)
    {
        Gate.Wait();
        try { return LoadChunksUnlocked(songId); }
        finally { Gate.Release(); }
    }

    private IReadOnlyList<MusicKnowledgeChunk> LoadChunksUnlocked(string songId)
    {
        var path = ChunksPath(songId);
        if (!File.Exists(path))
            return [];
        try
        {
            return JsonSerializer.Deserialize<MusicKnowledgeChunk[]>(File.ReadAllText(path, Encoding.UTF8)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return [];
        }
    }

    internal SongEmbeddingBundle? LoadEmbeddings(string songId)
    {
        Gate.Wait();
        try { return LoadEmbeddingsUnlocked(songId); }
        finally { Gate.Release(); }
    }

    private SongEmbeddingBundle? LoadEmbeddingsUnlocked(string songId)
    {
        var path = VectorsPath(songId);
        if (!File.Exists(path))
            return null;
        try
        {
            return JsonSerializer.Deserialize<SongEmbeddingBundle>(File.ReadAllText(path, Encoding.UTF8));
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    internal async Task<KnowledgeSongEntry> RegisterStemLinksAsync(
        string parentAudioPath,
        IReadOnlyList<string> stemPaths,
        CancellationToken token = default)
    {
        var parentHash = await ComputeAudioHashAsync(parentAudioPath, token).ConfigureAwait(false);
        var stemHashes = new List<string>();
        foreach (var stem in stemPaths)
            if (File.Exists(stem))
                stemHashes.Add(await ComputeAudioHashAsync(stem, token).ConfigureAwait(false));

        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var catalog = LoadCatalogUnlocked(throwOnError: true).ToList();
            var existing = catalog.FirstOrDefault(s =>
                string.Equals(s.PrimaryAudioSha256, parentHash, StringComparison.OrdinalIgnoreCase)
                || s.LinkedAudioHashes.Contains(parentHash, StringComparer.OrdinalIgnoreCase));

            var songId = existing?.SongId ?? DeriveSongId(parentHash);
            var hashes = new HashSet<string>(existing?.LinkedAudioHashes ?? [], StringComparer.OrdinalIgnoreCase)
            {
                parentHash
            };
            foreach (var stemHash in stemHashes)
                hashes.Add(stemHash);

            var title = existing?.Title ?? Path.GetFileNameWithoutExtension(parentAudioPath);
            var updated = (existing ?? new KnowledgeSongEntry(
                songId,
                title,
                parentHash,
                Path.GetFileName(parentAudioPath),
                0,
                null,
                null,
                null,
                null,
                null,
                [parentHash],
                0,
                0,
                0,
                null,
                0,
                0,
                DateTimeOffset.UtcNow,
                [])) with
            {
                LinkedAudioHashes = [.. hashes],
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };

            token.ThrowIfCancellationRequested();
            return RebuildAndPersistSong(updated, LoadRunsUnlocked(songId), LoadEmbeddingsUnlocked(songId));
        }
        finally
        {
            Gate.Release();
        }
    }

    internal async Task<(KnowledgeSongEntry Song, AnalysisRunRecord Run)> RecordRunAndReindexAsync(
        string audioPath,
        AnalysisRunKind kind,
        MusicAiParameterProfile profile,
        MusicAnalysisResult? analysis,
        HarmonicSummary? harmony,
        RhythmAnalysis? rhythm,
        StructureEstimate? structure,
        double? integratedLufs,
        double? samplePeakDbfs,
        CancellationToken token = default)
    {
        var hash = await ComputeAudioHashAsync(audioPath, token).ConfigureAwait(false);
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var catalog = LoadCatalogUnlocked(throwOnError: true);
            var existing = catalog.FirstOrDefault(s =>
                string.Equals(s.PrimaryAudioSha256, hash, StringComparison.OrdinalIgnoreCase)
                || s.LinkedAudioHashes.Contains(hash, StringComparer.OrdinalIgnoreCase));

            var songId = existing?.SongId ?? DeriveSongId(hash);
            var fileName = Path.GetFileName(audioPath);
            var title = existing?.Title ?? Path.GetFileNameWithoutExtension(audioPath);
            var metrics = AnalysisRunRecord.DescribeMetrics(analysis, harmony, rhythm, structure, integratedLufs);
            var run = new AnalysisRunRecord(
                $"{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}",
                DateTimeOffset.UtcNow,
                songId,
                fileName,
                hash,
                kind,
                profile.Name,
                profile.SummaryText(),
                profile,
                analysis,
                harmony,
                rhythm,
                structure,
                integratedLufs,
                samplePeakDbfs,
                metrics);

            var runPath = Path.Combine(RunsDir(songId), run.RunId + ".json");
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(RunsDir(songId));
            WriteAtomic(runPath, JsonSerializer.Serialize(run, JsonOptions));

            var linkedHashes = new HashSet<string>(existing?.LinkedAudioHashes ?? [], StringComparer.OrdinalIgnoreCase) { hash };
            var duration = Math.Max(existing?.DurationSeconds ?? 0,
                new[] { analysis?.DurationSeconds ?? 0, rhythm?.DurationSeconds ?? 0, structure?.DurationSeconds ?? 0 }.Max());

            var baseSong = (existing ?? new KnowledgeSongEntry(
                songId, title, hash, fileName, duration, null, null, null, null, null, [.. linkedHashes],
                0, 0, 0, null, 0, 0, DateTimeOffset.UtcNow, [])) with
            {
                DurationSeconds = Math.Max(0.1, duration),
                LinkedAudioHashes = [.. linkedHashes]
            };

            var saved = ReindexSongUnlocked(baseSong);
            return (saved, run);
        }
        finally
        {
            Gate.Release();
        }
    }

    internal KnowledgeSongEntry SaveMergedComposite(AnalysisRunRecord mergedRun)
    {
        Gate.Wait();
        try
        {
            var song = LoadSongUnlocked(mergedRun.SongId)
                ?? throw new InvalidOperationException("Música não encontrada na base para salvar a fusão.");
            Directory.CreateDirectory(RunsDir(song.SongId));
            WriteAtomic(Path.Combine(RunsDir(song.SongId), mergedRun.RunId + ".json"),
                JsonSerializer.Serialize(mergedRun, JsonOptions));
            return ReindexSongUnlocked(song);
        }
        finally
        {
            Gate.Release();
        }
    }

    internal KnowledgeSongEntry AddUserNote(string songId, string text, double? startSeconds = null, double? endSeconds = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new FormatException("Escreva uma anotação não vazia para salvar na música.");
        Gate.Wait();
        try
        {
            var song = LoadSongUnlocked(songId) ?? throw new KeyNotFoundException("Música não encontrada na base.");
            var note = new SongUserNote(Guid.NewGuid().ToString("N")[..10], DateTimeOffset.UtcNow, text.Trim(), startSeconds, endSeconds);
            return ReindexSongUnlocked(song with { UserNotes = [.. song.UserNotes, note] });
        }
        finally
        {
            Gate.Release();
        }
    }

    internal KnowledgeSongEntry DeleteRun(string songId, string runId)
    {
        Gate.Wait();
        try
        {
            var song = LoadSongUnlocked(songId) ?? throw new KeyNotFoundException("Música não encontrada na base.");
            var validatedRunId = ValidateIdToken(runId);
            var runPath = Path.Combine(RunsDir(songId), validatedRunId + ".json");
            if (File.Exists(runPath))
                File.Delete(runPath);
            return ReindexSongUnlocked(song with
            {
                DeletedRunIds = [.. (song.DeletedRunIds ?? []).Append(validatedRunId).Distinct(StringComparer.OrdinalIgnoreCase)]
            });
        }
        finally
        {
            Gate.Release();
        }
    }

    internal void DeleteSong(string songId)
    {
        Gate.Wait();
        try
        {
            var dir = SongDir(songId);
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
            var updatedCatalog = LoadCatalogUnlocked(throwOnError: true).Where(s => s.SongId != songId).ToArray();
            Directory.CreateDirectory(_root);
            WriteAtomic(CatalogPath, JsonSerializer.Serialize(updatedCatalog, JsonOptions));
        }
        finally
        {
            Gate.Release();
        }
    }

    internal KnowledgeSongEntry ReindexSong(string songId)
    {
        Gate.Wait();
        try
        {
            return ReindexSongUnlocked(songId);
        }
        finally
        {
            Gate.Release();
        }
    }

    private KnowledgeSongEntry ReindexSongUnlocked(string songId)
    {
        var song = LoadSongUnlocked(songId) ?? throw new KeyNotFoundException("Música não encontrada na base.");
        return ReindexSongUnlocked(song);
    }

    private KnowledgeSongEntry ReindexSongUnlocked(KnowledgeSongEntry song)
    {
        var runs = LoadRunsUnlocked(song.SongId);
        var embeddings = LoadEmbeddingsUnlocked(song.SongId);
        return RebuildAndPersistSong(song, runs, embeddings);
    }

    internal KnowledgeSongEntry SaveEmbeddings(string songId, string model, int dimensions, IReadOnlyList<SongChunkVector> vectors)
    {
        Gate.Wait();
        try
        {
            var song = LoadSongUnlocked(songId) ?? throw new KeyNotFoundException("Música não encontrada na base.");
            var bundle = new SongEmbeddingBundle(model, dimensions, DateTimeOffset.UtcNow, [.. vectors]);
            Directory.CreateDirectory(SongDir(songId));
            WriteAtomic(VectorsPath(songId), JsonSerializer.Serialize(bundle));
            return RebuildAndPersistSong(song, LoadRunsUnlocked(song.SongId), bundle);
        }
        finally
        {
            Gate.Release();
        }
    }

    internal void ExportSongPackage(string songId, string destinationZipPath)
    {
        Gate.Wait();
        try
        {
            var song = LoadSongUnlocked(songId) ?? throw new KeyNotFoundException("Música não encontrada na base.");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationZipPath))!);
            var tmp = $"{destinationZipPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                ZipFile.CreateFromDirectory(SongDir(song.SongId), tmp, CompressionLevel.Optimal, includeBaseDirectory: false);
                File.Move(tmp, destinationZipPath, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    internal KnowledgeSongEntry ImportSongPackage(string packageZipPath)
    {
        if (!File.Exists(packageZipPath))
            throw new FileNotFoundException("Pacote de conhecimento não encontrado.", packageZipPath);

        Gate.Wait();
        try
        {
            var staging = Path.Combine(_root, "import-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                using var archive = ZipFile.OpenRead(packageZipPath);
                const int maxEntries = 2000;
                if (archive.Entries.Count > maxEntries)
                    throw new InvalidDataException($"Pacote excede o limite de {maxEntries} entradas.");

                long totalBytes = 0;
                var buffer = new byte[64 * 1024];
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                        continue;

                    var normalizedEntry = entry.FullName.Replace('\\', '/').TrimStart('/');
                    if (!IsAllowedPackageEntry(normalizedEntry))
                        throw new InvalidDataException($"Pacote contém arquivo não permitido: {entry.FullName}");

                    var destPath = Path.GetFullPath(Path.Combine(staging, normalizedEntry));
                    if (!destPath.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Pacote contém caminho inválido (zip-slip bloqueado).");

                    Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                    using var entryStream = entry.Open();
                    using var outputStream = File.Create(destPath);
                    int read;
                    while ((read = entryStream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        totalBytes = checked(totalBytes + read);
                        if (totalBytes > MaxPackageBytes)
                            throw new InvalidDataException("Pacote excede o limite máximo de 64 MiB.");
                        outputStream.Write(buffer, 0, read);
                    }
                }

                var songJson = Path.Combine(staging, "song.json");
                if (!File.Exists(songJson))
                    throw new InvalidDataException("Pacote inválido: song.json ausente.");
                var rawSong = JsonSerializer.Deserialize<KnowledgeSongEntry>(File.ReadAllText(songJson, Encoding.UTF8))
                    ?? throw new InvalidDataException("Pacote inválido: song.json ilegível.");
                var song = NormalizeImportedSong(rawSong);
                ValidateStagedVectors(Path.Combine(staging, "vectors.json"));

                var finalDir = SongDir(song.SongId);
                if (Directory.Exists(finalDir))
                    return MergeSongPackage(song, staging);
                Directory.CreateDirectory(Path.GetDirectoryName(finalDir)!);
                Directory.Move(staging, finalDir);
                return ReindexSongUnlocked(song.SongId);
            }
            finally
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    private static bool IsAllowedPackageEntry(string normalizedPath)
    {
        if (normalizedPath is "song.json" or "chunks.json" or "vectors.json")
            return true;
        if (!normalizedPath.StartsWith("runs/", StringComparison.OrdinalIgnoreCase))
            return false;
        var rest = normalizedPath["runs/".Length..];
        return !rest.Contains('/') && rest.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && rest.Length > 5;
    }

    private static KnowledgeSongEntry NormalizeImportedSong(KnowledgeSongEntry song)
    {
        ValidateIdToken(song.SongId);
        if (string.IsNullOrWhiteSpace(song.Title) || string.IsNullOrWhiteSpace(song.PrimaryAudioSha256))
            throw new InvalidDataException("Pacote inválido: metadados obrigatórios da música ausentes.");
        return song with
        {
            UserNotes = song.UserNotes ?? [],
            LinkedAudioHashes = song.LinkedAudioHashes ?? [],
            DeletedRunIds = song.DeletedRunIds ?? []
        };
    }

    private static void ValidateStagedVectors(string vectorsPath)
    {
        if (!File.Exists(vectorsPath))
            return;
        var bundle = JsonSerializer.Deserialize<SongEmbeddingBundle>(File.ReadAllText(vectorsPath, Encoding.UTF8))
            ?? throw new InvalidDataException("Pacote inválido: vectors.json ilegível.");
        if (bundle.Vectors is null)
            throw new InvalidDataException("Pacote inválido: vetores ausentes.");
        foreach (var item in bundle.Vectors)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.ChunkId) || item.Vector is null
                || (bundle.Dimensions > 0 && item.Vector.Length != bundle.Dimensions)
                || item.Vector.Any(v => !float.IsFinite(v)))
                throw new InvalidDataException("Pacote inválido: vetor com dimensão ou valor inválido.");
        }
    }

    private KnowledgeSongEntry MergeSongPackage(KnowledgeSongEntry incoming, string staging)
    {
        var local = LoadSongUnlocked(incoming.SongId);
        if (local is not null &&
            !string.Equals(local.PrimaryAudioSha256, incoming.PrimaryAudioSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("O pacote tem o mesmo identificador de uma música local, mas outro áudio principal.");

        var song = local ?? incoming;
        var notes = new List<SongUserNote>(song.UserNotes ?? []);
        var knownNotes = notes.Select(note => note.NoteId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var note in incoming.UserNotes ?? [])
            if (knownNotes.Add(note.NoteId))
                notes.Add(note);

        var linkedHashes = (song.LinkedAudioHashes ?? []).Concat(incoming.LinkedAudioHashes ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var knownRuns = new HashSet<string>(song.DeletedRunIds ?? [], StringComparer.OrdinalIgnoreCase);
        knownRuns.UnionWith(LoadRunsUnlocked(song.SongId).Select(run => run.RunId));
        var localRunsDir = RunsDir(song.SongId);
        var packageRunsDir = Path.Combine(staging, "runs");
        var additions = new List<(string Source, string Destination)>();

        // Validate the package's run identities before adding any files to the local song.
        if (Directory.Exists(packageRunsDir))
        {
            var packageRunIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in Directory.EnumerateFiles(packageRunsDir, "*.json"))
            {
                var run = JsonSerializer.Deserialize<AnalysisRunRecord>(File.ReadAllText(source, Encoding.UTF8));
                if (run is null || !string.Equals(run.SongId, incoming.SongId, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(Path.GetFileNameWithoutExtension(source), ValidateIdToken(run.RunId), StringComparison.OrdinalIgnoreCase)
                    || !packageRunIds.Add(run.RunId))
                    throw new InvalidDataException("Pacote contém uma análise inválida ou repetida.");

                var destination = Path.Combine(localRunsDir, run.RunId + ".json");
                if (!knownRuns.Contains(run.RunId) && !File.Exists(destination))
                {
                    if (Directory.Exists(destination))
                        throw new IOException($"O destino da análise '{run.RunId}' está ocupado por uma pasta.");
                    additions.Add((source, destination));
                }
            }
        }

        if (additions.Count > 0)
        {
            Directory.CreateDirectory(localRunsDir);
            foreach (var (source, destination) in additions)
                File.Move(source, destination, overwrite: false);
        }

        return ReindexSongUnlocked(song with { UserNotes = [.. notes], LinkedAudioHashes = linkedHashes });
    }

    private KnowledgeSongEntry RebuildAndPersistSong(
        KnowledgeSongEntry song,
        IReadOnlyList<AnalysisRunRecord> runs,
        SongEmbeddingBundle? embeddings)
    {
        Directory.CreateDirectory(SongDir(song.SongId));
        var harmony = runs.LastOrDefault(r => r.Harmony is not null)?.Harmony;
        var rhythm = runs.LastOrDefault(r => r.Rhythm is not null)?.Rhythm;
        var lufsRun = runs.LastOrDefault(r => r.Kind == AnalysisRunKind.Loudness
            || r.IntegratedLufs is not null || r.SamplePeakDbfs is not null);

        var meter = rhythm is null
            ? null
            : rhythm.Meter.FirstOrDefault(m => m.Numerator is not null) is { } m0
                ? $"{m0.Numerator}/{m0.Denominator}"
                : null;
        double? bpm = rhythm?.Tempo.Length > 0
            ? Math.Round(rhythm.Tempo.Average(t => (t.StartBpm + t.EndBpm) / 2.0), 1)
            : null;

        var preChunkSong = song with
        {
            EstimatedKey = harmony?.EstimatedKey,
            PrimaryMeter = meter,
            AverageBpm = bpm,
            IntegratedLufs = lufsRun?.IntegratedLufs,
            SamplePeakDbfs = lufsRun?.SamplePeakDbfs,
            RunCount = runs.Count,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };

        var chunks = MusicalChunkBuilder.BuildChunks(preChunkSong, runs);
        WriteAtomic(ChunksPath(song.SongId), JsonSerializer.Serialize(chunks, JsonOptions));

        var chunkIdSet = chunks.Select(c => c.ChunkId).ToHashSet(StringComparer.Ordinal);
        if (embeddings is not null)
        {
            var pruned = embeddings.Vectors.Where(v => chunkIdSet.Contains(v.ChunkId)).ToArray();
            if (pruned.Length != embeddings.Vectors.Length)
            {
                embeddings = embeddings with { Vectors = pruned };
                WriteAtomic(VectorsPath(song.SongId), JsonSerializer.Serialize(embeddings, JsonOptions));
            }
        }
        var validVectorIds = embeddings?.Vectors.Select(v => v.ChunkId).ToHashSet(StringComparer.Ordinal) ?? [];
        var embeddedCount = chunks.Count(c => validVectorIds.Contains(c.ChunkId));
        var diskBytes = Directory.GetFiles(SongDir(song.SongId), "*", SearchOption.AllDirectories)
            .Sum(file => new FileInfo(file).Length);

        var finalSong = preChunkSong with
        {
            ChunkCount = chunks.Count,
            EmbeddedChunkCount = embeddedCount,
            EmbeddingModel = embeddedCount > 0 ? embeddings?.Model : null,
            EmbeddingDimensions = embeddedCount > 0 ? embeddings?.Dimensions ?? 0 : 0,
            DiskBytes = diskBytes
        };

        WriteAtomic(SongJsonPath(finalSong.SongId), JsonSerializer.Serialize(finalSong, JsonOptions));
        UpsertCatalog(finalSong);
        return finalSong;
    }

    private void UpsertCatalog(KnowledgeSongEntry song)
    {
        Directory.CreateDirectory(_root);
        var list = LoadCatalogUnlocked(throwOnError: true).Where(item => item.SongId != song.SongId).ToList();
        list.Add(song);
        WriteAtomic(CatalogPath, JsonSerializer.Serialize(list.OrderByDescending(s => s.UpdatedAtUtc).ToArray(), JsonOptions));
    }

    private static string ValidateSongId(string songId) => ValidateIdToken(songId);

    private static string ValidateIdToken(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new ArgumentException("Identificador inválido.", nameof(value));
        return value;
    }

    private static void WriteAtomic(string destinationPath, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        var temp = $"{destinationPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            File.Move(temp, destinationPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

