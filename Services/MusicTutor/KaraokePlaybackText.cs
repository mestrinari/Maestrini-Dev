using System.Text;
using System.Text.RegularExpressions;

namespace MaestriniDev.Services.MusicTutor;

internal static class KaraokePlaybackText
{
    private static readonly HashSet<string> Titles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Sr.", "Sra.", "Srta.", "Dr.", "Dra.", "Prof.", "Profa.", "Mr.", "Mrs.", "Ms."
    };

    private static bool EndsSentence(string token)
    {
        var end = token.TrimEnd().TrimEnd('"', '\'', '”', '’', ')', ']', '}', '»');
        return end.Length > 0 && end[^1] is '.' or '!' or '?' or '…' && !Titles.Contains(end);
    }

    internal static string BreakSentences(string text) =>
        Regex.Replace(text, @"(?<token>[^\s]+)[^\S\r\n]+(?=\S)", match =>
            EndsSentence(match.Groups["token"].Value) ? match.Groups["token"].Value + "\n" : match.Value);

    internal static IReadOnlyList<KaraokeLine> DisplayLines(KaraokeLyricsDocument? lyrics)
    {
        if (lyrics is null) return [];
        var lines = new List<KaraokeLine>(lyrics.Lines.Count);
        foreach (var line in lyrics.Lines)
        {
            if (line.Words.Count == 0)
            {
                lines.Add(line with { Text = BreakSentences(line.Text) });
                continue;
            }

            var start = 0;
            for (var i = 0; i < line.Words.Count - 1; i++)
            {
                if (!EndsSentence(line.Words[i].Text) || line.Words[i + 1].JoinWithPrevious) continue;
                lines.Add(Part(line, start, i + 1));
                start = i + 1;
            }
            lines.Add(start == 0 ? line : Part(line, start, line.Words.Count));
        }
        return lines;
    }

    private static KaraokeLine Part(KaraokeLine line, int first, int afterLast)
    {
        var words = line.Words.Skip(first).Take(afterLast - first).ToArray();
        var text = new StringBuilder();
        foreach (var word in words)
        {
            if (text.Length > 0 && !word.JoinWithPrevious) text.Append(' ');
            text.Append(word.Text);
        }
        return new(first == 0 ? line.Start : words[0].Start,
            afterLast == line.Words.Count ? line.End : words[^1].End, text.ToString(), words);
    }
}
