using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace MaestriniDev.Services.PetAi.Knowledge;

public static class PetKnowledgeStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev",
        "PetAi",
        "Knowledge",
        "knowledge-index.json");

    public static PetKnowledgeDatabase Load(string? path = null)
    {
        var target = ResolvePath(path);
        (byte[] Bytes, string Version) snapshot;
        try
        {
            snapshot = NoteFileStore.Read(target);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return new PetKnowledgeDatabase { FileSnapshot = (target, null) };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new IOException("Não foi possível ler o índice RAG do Pet. Verifique o acesso ao arquivo.", error);
        }

        try
        {
            using var input = new MemoryStream(snapshot.Bytes, writable: false);
            using var reader = new StreamReader(input, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            var db = JsonSerializer.Deserialize<PetKnowledgeDatabase>(reader.ReadToEnd(), JsonOptions)
                ?? throw InvalidIndex();
            Validate(db);
            db.FileSnapshot = (target, snapshot.Version);
            return db;
        }
        catch (Exception error) when (error is JsonException or DecoderFallbackException)
        {
            throw InvalidIndex(error);
        }
    }

    public static void Save(PetKnowledgeDatabase db, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        Validate(db);
        var target = ResolvePath(path);
        var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var expectedVersion = db.FileSnapshot is { } snapshot && string.Equals(snapshot.Path, target, pathComparison)
            ? snapshot.Version
            : Load(target).FileSnapshot?.Version;

        var store = new NoteFileStore(Path.GetDirectoryName(target)!, "pet-knowledge-index-write");
        try
        {
            var version = store.Save(target, expectedVersion, stream => JsonSerializer.Serialize(stream, db, JsonOptions));
            db.FileSnapshot = (target, version);
        }
        catch (NoteFileConflictException error)
        {
            throw new IOException("O índice RAG do Pet mudou desde a abertura. Reabra o índice antes de tentar gravar novamente.", error);
        }
    }

    private static string ResolvePath(string? path) => Path.GetFullPath(string.IsNullOrWhiteSpace(path) ? DefaultPath : path);

    private static void Validate(PetKnowledgeDatabase db)
    {
        if (db.SchemaVersion != 1 || db.Chunks is null || db.Chunks.Any(chunk => chunk is null))
            throw InvalidIndex();
    }

    private static InvalidDataException InvalidIndex(Exception? inner = null) =>
        new("O índice RAG do Pet está inválido ou usa uma versão incompatível. Restaure uma cópia válida antes de atualizar.", inner);

    internal static async Task<(IReadOnlyList<PetKnowledgeHit> Hits, string? Warning)> RetrieveAsync(
        string query, IReadOnlyCollection<string> collections, bool allowFallback, CancellationToken token, string? path = null)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(query))
            return ([], null);

        try
        {
            var hits = await Task.Run(() => Search(Load(path), query, collections, topK: 4), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return (hits, null);
        }
        catch (Exception error) when (allowFallback && (error is IOException or InvalidDataException or UnauthorizedAccessException))
        {
            token.ThrowIfCancellationRequested();
            const string warning = "Base de conhecimento indisponível. A resposta foi gerada sem esse contexto.";
            Trace.TraceWarning("Panda AI: falha ao recuperar contexto do índice ({0}).", error.GetType().Name);
            return ([], warning);
        }
    }

    public static void UpsertSourceChunks(
        PetKnowledgeDatabase db,
        string collection,
        string sourceName,
        IReadOnlyList<PetKnowledgeChunk> newChunks)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(newChunks);

        var existingEmbeddings = db.Chunks
            .Where(c => string.Equals(c.Collection, collection, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(c.SourceName, sourceName, StringComparison.OrdinalIgnoreCase) &&
                        c.Embedding is { Length: > 0 })
            .GroupBy(c => c.ContentHash, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Embedding!, StringComparer.Ordinal);

        db.Chunks.RemoveAll(c =>
            string.Equals(c.Collection, collection, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(c.SourceName, sourceName, StringComparison.OrdinalIgnoreCase));

        foreach (var chunk in newChunks)
        {
            if (chunk.Embedding is null && existingEmbeddings.TryGetValue(chunk.ContentHash, out var cached))
                db.Chunks.Add(chunk with { Embedding = cached });
            else
                db.Chunks.Add(chunk);
        }
    }

    public static IReadOnlyList<PetKnowledgeHit> Search(
        PetKnowledgeDatabase db,
        string query,
        IReadOnlyCollection<string> collections,
        float[]? queryEmbedding = null,
        int topK = 4)
    {
        if (db is null || db.Chunks.Count == 0 || topK <= 0)
            return Array.Empty<PetKnowledgeHit>();

        var allowed = new HashSet<string>(collections ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var candidates = db.Chunks.Where(c => allowed.Count == 0 || allowed.Contains(c.Collection)).ToList();
        if (candidates.Count == 0)
            return Array.Empty<PetKnowledgeHit>();

        var bm25Ranked = RankBm25(candidates, query);
        var vecRanked = queryEmbedding is { Length: > 0 }
            ? RankCosine(candidates, queryEmbedding)
            : new Dictionary<string, int>(StringComparer.Ordinal);

        if (bm25Ranked.Count == 0 && vecRanked.Count == 0)
            return Array.Empty<PetKnowledgeHit>();

        var hits = new List<PetKnowledgeHit>();
        foreach (var chunk in candidates)
        {
            var hasBm25 = bm25Ranked.TryGetValue(chunk.Id, out var bm25Rank);
            var hasVec = vecRanked.TryGetValue(chunk.Id, out var vecRank);
            if (!hasBm25 && !hasVec)
                continue;

            var score = 0.0;
            if (hasBm25) score += 1.0 / (60.0 + bm25Rank);
            if (hasVec) score += 1.0 / (60.0 + vecRank);

            var source = (hasBm25, hasVec) switch
            {
                (true, true) => "Híbrido (BM25 + Vetor)",
                (true, false) => "BM25",
                _ => "Vetor"
            };
            hits.Add(new PetKnowledgeHit(chunk, score, source));
        }

        return hits
            .OrderByDescending(h => h.Score)
            .Take(topK)
            .ToArray();
    }

    private static Dictionary<string, int> RankBm25(List<PetKnowledgeChunk> docs, string query)
    {
        var queryTokens = Tokenize(query).Distinct(StringComparer.Ordinal).ToArray();
        if (queryTokens.Length == 0)
            return new Dictionary<string, int>(StringComparer.Ordinal);

        var tokenizedDocs = docs.Select(d => Tokenize($"{d.SectionTitle} {d.Text}")).ToList();
        var avgLen = Math.Max(1.0, tokenizedDocs.Average(t => t.Length));
        var n = docs.Count;
        var scores = new List<(string Id, double Score)>();

        const double k1 = 1.5;
        const double b = 0.75;

        for (var i = 0; i < docs.Count; i++)
        {
            var tokens = tokenizedDocs[i];
            if (tokens.Length == 0)
                continue;

            var tfMap = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in tokens)
                tfMap[t] = tfMap.GetValueOrDefault(t) + 1;

            var docScore = 0.0;
            foreach (var term in queryTokens)
            {
                if (!tfMap.TryGetValue(term, out var tf))
                    continue;

                var df = tokenizedDocs.Count(dt => dt.Contains(term, StringComparer.Ordinal));
                var idf = Math.Log(1.0 + (n - df + 0.5) / (df + 0.5));
                var denom = tf + k1 * (1.0 - b + b * (tokens.Length / avgLen));
                docScore += idf * ((tf * (k1 + 1.0)) / denom);
            }

            if (docScore > 0)
                scores.Add((docs[i].Id, docScore));
        }

        return scores
            .OrderByDescending(s => s.Score)
            .Select((s, idx) => (s.Id, Rank: idx + 1))
            .ToDictionary(x => x.Id, x => x.Rank, StringComparer.Ordinal);
    }

    private static Dictionary<string, int> RankCosine(List<PetKnowledgeChunk> docs, float[] queryEmbedding)
    {
        var scores = new List<(string Id, double Sim)>();
        foreach (var doc in docs)
        {
            if (doc.Embedding is not { Length: > 0 } emb || emb.Length != queryEmbedding.Length)
                continue;

            var sim = CosineSimilarity(queryEmbedding, emb);
            if (sim > 0)
                scores.Add((doc.Id, sim));
        }

        return scores
            .OrderByDescending(s => s.Sim)
            .Select((s, idx) => (s.Id, Rank: idx + 1))
            .ToDictionary(x => x.Id, x => x.Rank, StringComparer.Ordinal);
    }

    private static double CosineSimilarity(float[] a, float[] b)
    {
        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }
        var denom = Math.Sqrt(normA) * Math.Sqrt(normB);
        return denom > 0 ? dot / denom : 0.0;
    }

    private static string[] Tokenize(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return Array.Empty<string>();

        var decomposed = text.Normalize(NormalizationForm.FormD);
        var tokens = new List<string>();
        var current = new StringBuilder();

        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;

            var lower = char.ToLowerInvariant(ch);
            if (char.IsLetterOrDigit(lower))
            {
                current.Append(lower);
            }
            else if (current.Length > 0)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
        }

        if (current.Length > 0)
            tokens.Add(current.ToString());

        return tokens.ToArray();
    }
}

