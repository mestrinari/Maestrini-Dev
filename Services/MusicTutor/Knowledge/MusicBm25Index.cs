using System.Globalization;
using System.Text;

namespace MaestriniDev.Services.MusicTutor.Knowledge;

internal static class MusicBm25Index
{
    private const double K1 = 1.5;
    private const double B = 0.75;
    private static readonly HashSet<string> CommonQueryWords = new(StringComparer.Ordinal)
    {
        "as", "ao", "aos", "com", "da", "das", "de", "dos", "em", "foi",
        "na", "nas", "no", "nos", "o", "os", "onde", "para", "por", "qual", "quais",
        "que", "se", "tem", "um", "uma"
    };

    internal static string[] Tokenize(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        var normalized = RemoveDiacritics(text).ToLowerInvariant();
        var tokens = new List<string>();
        var current = new StringBuilder();

        foreach (var ch in normalized)
        {
            if (char.IsLetterOrDigit(ch) || ch is '#' or '/' or '-' or '_')
            {
                current.Append(ch);
            }
            else if (current.Length > 0)
            {
                AddTokenWithSubparts(tokens, current.ToString());
                current.Clear();
            }
        }
        if (current.Length > 0)
            AddTokenWithSubparts(tokens, current.ToString());
        return [.. tokens];
    }

    private static void AddTokenWithSubparts(List<string> tokens, string token)
    {
        tokens.Add(token);
        if (token.Contains('/'))
        {
            foreach (var part in token.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!string.Equals(part, token, StringComparison.Ordinal))
                    tokens.Add(part);
            }
        }
    }

    internal static Dictionary<string, double> ScoreDocuments(
        IReadOnlyList<(string Id, string Text)> documents,
        string query)
    {
        var queryTokens = Tokenize(query).Where(term => !CommonQueryWords.Contains(term))
            .Distinct(StringComparer.Ordinal).ToArray();
        var scores = new Dictionary<string, double>(documents.Count, StringComparer.Ordinal);
        foreach (var doc in documents)
            scores[doc.Id] = 0.0;
        if (documents.Count == 0 || queryTokens.Length == 0)
            return scores;

        var docTokens = documents.Select(d => (d.Id, Tokens: Tokenize(d.Text))).ToArray();
        var avgLen = Math.Max(1.0, docTokens.Average(d => d.Tokens.Length));
        var docFreq = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var (_, tokens) in docTokens)
        {
            foreach (var term in tokens.Distinct(StringComparer.Ordinal))
                docFreq[term] = docFreq.GetValueOrDefault(term) + 1;
        }

        var n = documents.Count;
        foreach (var (id, tokens) in docTokens)
        {
            if (tokens.Length == 0) continue;
            var tfMap = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in tokens)
                tfMap[t] = tfMap.GetValueOrDefault(t) + 1;

            double score = 0;
            foreach (var q in queryTokens)
            {
                if (!tfMap.TryGetValue(q, out var tf))
                    continue;
                var df = docFreq.GetValueOrDefault(q, 0);
                var idf = Math.Log(1.0 + (n - df + 0.5) / (df + 0.5));
                var denom = tf + K1 * (1.0 - B + B * (tokens.Length / avgLen));
                score += idf * ((tf * (K1 + 1.0)) / denom);
            }
            scores[id] = score;
        }
        return scores;
    }

    private static string RemoveDiacritics(string text)
    {
        var formD = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (var ch in formD)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}

