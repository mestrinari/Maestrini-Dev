using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MaestriniDev.Services.PetAi.Knowledge;

public static class PetKnowledgeChunker
{
    public static IReadOnlyList<PetKnowledgeChunk> ChunkGlossaryLines(
        IEnumerable<string> lines,
        string sourceName = "Glossário")
    {
        ArgumentNullException.ThrowIfNull(lines);
        var chunks = new List<PetKnowledgeChunk>();
        var index = 0;

        foreach (var raw in lines)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
                continue;

            index++;
            var hash = ComputeHash($"{PetKnowledgeCollections.Glossary}:{sourceName}:{trimmed}");
            chunks.Add(new PetKnowledgeChunk(
                Id: $"{PetKnowledgeCollections.Glossary}-{index}-{hash[..8]}",
                Collection: PetKnowledgeCollections.Glossary,
                SourceName: sourceName,
                SectionTitle: "Termo",
                Text: trimmed,
                ContentHash: hash));
        }

        return chunks;
    }

    public static IReadOnlyList<PetKnowledgeChunk> ChunkDocument(
        string text,
        string sourceName,
        string collection = PetKnowledgeCollections.WorkspaceDocs,
        int maxChars = 1200,
        int overlapChars = 180)
    {
        if (string.IsNullOrWhiteSpace(text))
            return Array.Empty<PetKnowledgeChunk>();

        maxChars = Math.Clamp(maxChars, 200, 8000);
        overlapChars = Math.Clamp(overlapChars, 0, maxChars / 2);

        var sections = SplitByHeadings(text);
        var chunks = new List<PetKnowledgeChunk>();
        var counter = 0;

        foreach (var (sectionTitle, body) in sections)
        {
            foreach (var slice in SliceWithOverlap(body, maxChars, overlapChars))
            {
                counter++;
                var hash = ComputeHash($"{collection}:{sourceName}:{sectionTitle}:{slice}");
                chunks.Add(new PetKnowledgeChunk(
                    Id: $"{collection}-{counter}-{hash[..8]}",
                    Collection: collection,
                    SourceName: sourceName,
                    SectionTitle: sectionTitle,
                    Text: slice,
                    ContentHash: hash));
            }
        }

        return chunks;
    }

    private static List<(string Title, string Body)> SplitByHeadings(string text)
    {
        var result = new List<(string, string)>();
        var currentTitle = "Geral";
        var currentLines = new List<string>();

        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('#'))
            {
                if (currentLines.Count > 0)
                {
                    var body = string.Join("\n", currentLines).Trim();
                    if (body.Length > 0)
                        result.Add((currentTitle, body));
                    currentLines.Clear();
                }

                currentTitle = trimmed.TrimStart('#', ' ');
                if (string.IsNullOrWhiteSpace(currentTitle))
                    currentTitle = "Seção";
                continue;
            }

            currentLines.Add(line);
        }

        if (currentLines.Count > 0)
        {
            var tail = string.Join("\n", currentLines).Trim();
            if (tail.Length > 0)
                result.Add((currentTitle, tail));
        }

        return result;
    }

    private static IEnumerable<string> SliceWithOverlap(string body, int maxChars, int overlapChars)
    {
        if (body.Length <= maxChars)
        {
            yield return body;
            yield break;
        }

        var start = 0;
        while (start < body.Length)
        {
            var len = Math.Min(maxChars, body.Length - start);
            if (start + len < body.Length)
            {
                var lastBreak = body.LastIndexOf('\n', start + len - 1, len / 2);
                if (lastBreak <= start)
                    lastBreak = body.LastIndexOf(' ', start + len - 1, len / 2);
                if (lastBreak > start)
                    len = lastBreak - start;
            }

            var slice = body.Substring(start, len).Trim();
            if (slice.Length > 0)
                yield return slice;

            if (start + len >= body.Length)
                break;

            start = Math.Max(start + 1, start + len - overlapChars);
        }
    }

    private static string ComputeHash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

