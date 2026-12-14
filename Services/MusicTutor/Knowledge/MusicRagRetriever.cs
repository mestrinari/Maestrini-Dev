using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MaestriniDev.Services.MusicTutor.Knowledge;

internal sealed record QueryScope(int? MeasureStart, int? MeasureEnd, double? TimeSeconds);

internal sealed record RagSearchHit(
    int Rank,
    MusicKnowledgeChunk Chunk,
    double RrfScore,
    double VectorScore,
    double Bm25Score,
    bool MatchedScope);

internal sealed record RagSearchResult(
    string Query,
    QueryScope Scope,
    bool UsedVectors,
    RagSearchHit[] Hits,
    string FormattedContext);

internal static partial class MusicRagRetriever
{
    private const int RrfK = 60;
    private const int MaximumContextBytes = 14 * 1024;

    [GeneratedRegex(@"(?:compassos?|comp\.?)\s+(\d{1,4})(?:\s*(?:-|–|—|a|ate|até)\s*(\d{1,4}))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MeasureRegex();

    [GeneratedRegex(@"(?:(\d{1,2}):(\d{2})|(\d+(?:[.,]\d+)?)\s*(?:s|seg|segundos)\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TimeRegex();

    internal static QueryScope ParseScope(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return new QueryScope(null, null, null);

        int? mStart = null, mEnd = null;
        foreach (Match mMatch in MeasureRegex().Matches(query))
        {
            if (int.TryParse(mMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var first))
            {
                var second = mMatch.Groups[2].Success && int.TryParse(mMatch.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s)
                    ? s
                    : first;
                var lo = Math.Min(first, second);
                var hi = Math.Max(first, second);
                mStart = mStart is int prevStart ? Math.Min(prevStart, lo) : lo;
                mEnd = mEnd is int prevEnd ? Math.Max(prevEnd, hi) : hi;
            }
        }

        double? time = null;
        var tMatch = TimeRegex().Match(query);
        if (tMatch.Success)
        {
            if (tMatch.Groups[1].Success && tMatch.Groups[2].Success)
            {
                var mins = int.Parse(tMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                var secs = int.Parse(tMatch.Groups[2].Value, CultureInfo.InvariantCulture);
                time = mins * 60 + secs;
            }
            else if (tMatch.Groups[3].Success
                && double.TryParse(tMatch.Groups[3].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var s))
            {
                time = s;
            }
        }

        return new QueryScope(mStart, mEnd, time);
    }

    internal static RagSearchResult Search(
        MusicKnowledgeStore store,
        string? songId,
        string query,
        float[]? queryVector = null,
        int topK = 6,
        bool searchAllSongs = false,
        string? embeddingModel = null)
    {
        topK = Math.Clamp(topK, 1, 20);
        var scope = ParseScope(query);

        var targetSongIds = !searchAllSongs && !string.IsNullOrWhiteSpace(songId)
            ? new[] { songId! }
            : store.LoadCatalog().Select(s => s.SongId).ToArray();

        var candidates = new List<MusicKnowledgeChunk>();
        var seenChunkIds = new HashSet<string>(StringComparer.Ordinal);
        var vectorMap = new Dictionary<string, float[]>(StringComparer.Ordinal);
        foreach (var id in targetSongIds)
        {
            foreach (var chunk in store.LoadChunks(id))
            {
                if (seenChunkIds.Add(chunk.ChunkId))
                    candidates.Add(chunk);
            }
            var bundle = queryVector is null || string.IsNullOrWhiteSpace(embeddingModel)
                ? null : store.LoadEmbeddings(id);
            if (bundle is not null && MusicEmbeddingClient.SameEmbeddingModel(bundle.Model, embeddingModel))
                foreach (var item in bundle.Vectors)
                    vectorMap[item.ChunkId] = item.Vector;
        }

        if (candidates.Count == 0)
            return new RagSearchResult(query, scope, false, [], "Nenhum chunk indexado na base para esta seleção.");

        var normalizedQueryVec = queryVector is { Length: > 0 } ? MusicEmbeddingClient.NormalizeL2(queryVector) : null;

        var bm25Scores = MusicBm25Index.ScoreDocuments(
            candidates.Select(c => (c.ChunkId, $"{c.Text}\n{string.Join(' ', c.Keywords)}")).ToArray(),
            query);

        var vecScores = candidates.Where(c => normalizedQueryVec is not null
                && vectorMap.TryGetValue(c.ChunkId, out var vec) && vec.Length == normalizedQueryVec.Length)
            .ToDictionary(
            c => c.ChunkId,
            c => MusicEmbeddingClient.CosineSimilarityNormalized(normalizedQueryVec!, vectorMap[c.ChunkId]),
            StringComparer.Ordinal);

        var bm25Ranks = bm25Scores.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select((kv, idx) => (kv.Key, Rank: idx + 1))
            .ToDictionary(x => x.Key, x => x.Rank, StringComparer.Ordinal);

        var vecRanks = vecScores.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
                .Select((kv, idx) => (kv.Key, Rank: idx + 1))
                .ToDictionary(x => x.Key, x => x.Rank, StringComparer.Ordinal);

        var scored = ScoreCandidates(candidates, scope, bm25Ranks, vecRanks, vecScores, bm25Scores, strictScope: true);
        if (scored.Count == 0 && scope.MeasureStart is null && scope.TimeSeconds is not null)
            scored = ScoreCandidates(candidates, scope, bm25Ranks, vecRanks, vecScores, bm25Scores, strictScope: false);

        var selected = scored
            .OrderByDescending(x => x.Rrf)
            .ThenBy(x => x.Chunk.StartSeconds)
            .Take(topK)
            .ToList();

        var hits = new List<RagSearchHit>(selected.Count);
        var contextSb = new StringBuilder();
        var usedBytes = 0;
        foreach (var item in selected)
        {
            var chunk = item.Chunk;
            var rank = hits.Count + 1;
            var source = $"### Fonte #{rank} ({chunk.SongTitle} · {chunk.Kind} · {chunk.MeasureSpanLabel} · {chunk.TimeSpanLabel})\n{chunk.Text}\n\n";
            var bytes = Encoding.UTF8.GetByteCount(source);
            if (usedBytes + bytes > MaximumContextBytes)
                continue;
            contextSb.Append(source);
            usedBytes += bytes;
            hits.Add(new RagSearchHit(rank, chunk, Math.Round(item.Rrf, 6), Math.Round(item.Vec, 4),
                Math.Round(item.Bm25, 4), item.ScopeHit));
        }

        return new RagSearchResult(query, scope, hits.Any(h => vecRanks.ContainsKey(h.Chunk.ChunkId)),
            [.. hits], contextSb.ToString().TrimEnd());
    }

    private static List<(MusicKnowledgeChunk Chunk, double Rrf, double Vec, double Bm25, bool ScopeHit)> ScoreCandidates(
        List<MusicKnowledgeChunk> candidates,
        QueryScope scope,
        Dictionary<string, int> bm25Ranks,
        Dictionary<string, int> vecRanks,
        Dictionary<string, double> vecScores,
        Dictionary<string, double> bm25Scores,
        bool strictScope)
    {
        var scored = new List<(MusicKnowledgeChunk Chunk, double Rrf, double Vec, double Bm25, bool ScopeHit)>(candidates.Count);
        foreach (var chunk in candidates)
        {
            var scopeHit = MatchesScope(chunk, scope);
            if (strictScope && (scope.MeasureStart is not null || scope.TimeSeconds is not null) && !scopeHit)
                continue;

            var rrf = bm25Ranks.TryGetValue(chunk.ChunkId, out var lexicalRank) ? 1.0 / (RrfK + lexicalRank) : 0;
            if (vecRanks.TryGetValue(chunk.ChunkId, out var vectorRank))
                rrf += 1.0 / (RrfK + vectorRank);
            if (scopeHit)
                rrf += 0.05;
            if (rrf == 0)
                continue;
            if (chunk.Kind == MusicChunkKind.SongProfile)
                rrf += 0.004;

            scored.Add((chunk, rrf, vecScores.GetValueOrDefault(chunk.ChunkId), bm25Scores[chunk.ChunkId], scopeHit));
        }
        return scored;
    }

    private static bool MatchesScope(MusicKnowledgeChunk chunk, QueryScope scope)
    {
        if (chunk.Kind is MusicChunkKind.SongProfile or MusicChunkKind.ExperimentDiff)
            return false;
        if (scope.MeasureStart is int ms && (chunk.MeasureStart is not int cs || chunk.MeasureEnd is not int ce
            || cs > scope.MeasureEnd.GetValueOrDefault(ms) || ce < ms))
            return false;
        if (scope.TimeSeconds is double t && (chunk.StartSeconds > t || chunk.EndSeconds < t))
            return false;
        return scope.MeasureStart is not null || scope.TimeSeconds is not null;
    }
}

