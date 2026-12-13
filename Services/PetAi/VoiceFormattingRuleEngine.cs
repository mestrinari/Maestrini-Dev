using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MaestriniDev.Services.PetAi;

public static class VoiceFormattingRuleEngine
{
    private static readonly Dictionary<string, string> PortugueseNumberWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["um"] = "1", ["uma"] = "1", ["primeiro"] = "1", ["primeira"] = "1",
        ["dois"] = "2", ["duas"] = "2", ["segundo"] = "2", ["segunda"] = "2",
        ["três"] = "3", ["tres"] = "3", ["terceiro"] = "3", ["terceira"] = "3",
        ["quatro"] = "4", ["quarto"] = "4", ["quarta"] = "4",
        ["cinco"] = "5", ["quinto"] = "5", ["quinta"] = "5",
        ["seis"] = "6", ["sexto"] = "6", ["sexta"] = "6",
        ["sete"] = "7", ["sétimo"] = "7", ["setimo"] = "7", ["sétima"] = "7", ["setima"] = "7",
        ["oito"] = "8", ["oitavo"] = "8", ["oitava"] = "8",
        ["nove"] = "9", ["nono"] = "9", ["nona"] = "9",
        ["dez"] = "10", ["décimo"] = "10", ["decimo"] = "10", ["décima"] = "10", ["decima"] = "10",
        ["onze"] = "11", ["décimo primeiro"] = "11", ["decimo primeiro"] = "11",
        ["doze"] = "12", ["décimo segundo"] = "12", ["decimo segundo"] = "12",
        ["treze"] = "13",
        ["quatorze"] = "14", ["catorze"] = "14",
        ["quinze"] = "15",
        ["dezesseis"] = "16",
        ["dezessete"] = "17",
        ["dezoito"] = "18",
        ["dezenove"] = "19",
        ["vinte"] = "20"
    };

    private static readonly string NumberPattern = BuildNumberRegexAlternation();

    private sealed record CompiledTrigger(Regex Regex, string OutputFormat);
    private sealed record TriggerHit(int Index, int Length, string? NumberToken, string OutputFormat);

    public static string Apply(string? text, IEnumerable<VoiceInlineFormatRule>? rules)
    {
        if (string.IsNullOrWhiteSpace(text) || rules is null)
            return text ?? string.Empty;

        var compiled = CompileRules(rules);
        if (compiled.Count == 0)
            return text;

        var hits = new List<TriggerHit>();
        foreach (var rule in compiled)
        {
            foreach (Match match in rule.Regex.Matches(text))
            {
                if (!match.Success)
                    continue;

                var numRaw = match.Groups["num"].Success ? match.Groups["num"].Value : null;
                var normalizedNum = NormalizeNumber(numRaw);
                hits.Add(new TriggerHit(match.Index, match.Length, normalizedNum, rule.OutputFormat));
            }
        }

        if (hits.Count == 0)
            return text;

        // Ordenar por posição; em empate, preferir o match mais longo e descartar sobreposições
        var ordered = hits
            .OrderBy(h => h.Index)
            .ThenByDescending(h => h.Length)
            .ToList();

        var filtered = new List<TriggerHit>();
        var cursorEnd = -1;
        foreach (var hit in ordered)
        {
            if (hit.Index < cursorEnd)
                continue;
            filtered.Add(hit);
            cursorEnd = hit.Index + hit.Length;
        }

        var sb = new StringBuilder();
        var prefix = text[..filtered[0].Index].Trim();
        if (prefix.Length > 0)
            sb.AppendLine(prefix);

        for (var i = 0; i < filtered.Count; i++)
        {
            var current = filtered[i];
            var contentStart = current.Index + current.Length;
            var contentEnd = i + 1 < filtered.Count ? filtered[i + 1].Index : text.Length;
            var rawSegment = contentStart < contentEnd
                ? text[contentStart..contentEnd]
                : string.Empty;

            var cleanedBody = CleanSegment(rawSegment);
            var formatted = current.OutputFormat
                .Replace("{n}", current.NumberToken ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("{texto}", cleanedBody, StringComparison.OrdinalIgnoreCase)
                .TrimEnd();

            if (i > 0 || prefix.Length > 0)
                sb.AppendLine();
            sb.Append(formatted);
        }

        return sb.ToString().Trim();
    }

    public static List<VoiceInlineFormatRule> ParseRulesFromLines(string? rawLines)
    {
        var result = new List<VoiceInlineFormatRule>();
        if (string.IsNullOrWhiteSpace(rawLines))
            return result;

        foreach (var line in rawLines.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var sep = line.IndexOf("=>", StringComparison.Ordinal);
            if (sep <= 0)
                continue;

            var triggers = line[..sep].Trim();
            var format = line[(sep + 2)..].Trim();
            if (triggers.Length > 0 && format.Length > 0)
                result.Add(new VoiceInlineFormatRule { Triggers = triggers, OutputFormat = format });
        }

        return result;
    }

    public static string FormatRulesToLines(IEnumerable<VoiceInlineFormatRule>? rules)
    {
        if (rules is null)
            return string.Empty;

        return string.Join(
            Environment.NewLine,
            rules.Select(r => $"{r.Triggers} => {r.OutputFormat}"));
    }

    private static List<CompiledTrigger> CompileRules(IEnumerable<VoiceInlineFormatRule> rules)
    {
        var compiled = new List<CompiledTrigger>();
        foreach (var rule in rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Triggers) || string.IsNullOrWhiteSpace(rule.OutputFormat))
                continue;

            var variants = rule.Triggers.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var variant in variants)
            {
                var pattern = BuildPatternFromVariant(variant);
                if (!string.IsNullOrEmpty(pattern))
                    compiled.Add(new CompiledTrigger(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), rule.OutputFormat));
            }
        }
        return compiled;
    }

    private static string BuildPatternFromVariant(string variant)
    {
        var tokens = variant.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
            return string.Empty;

        var hasNumber = false;
        var parts = new List<string>(tokens.Length);
        foreach (var token in tokens)
        {
            if (string.Equals(token, "{n}", StringComparison.OrdinalIgnoreCase))
            {
                hasNumber = true;
                parts.Add($@"(?<num>{NumberPattern})");
            }
            else
            {
                parts.Add(BuildAccentTolerantToken(token));
            }
        }

        var core = string.Join(@"\s+", parts);
        if (!hasNumber && tokens.Length == 1)
            return @"(?:(?:^|(?<=[\r\n.!?;]\s*))(?<!\p{L})" + core + @"(?!\p{L})|(?<!\p{L})" + core + @"(?=\s*[:—–]))";

        return @"(?<!\p{L})" + core + @"(?!\p{L})";
    }

    private static string BuildAccentTolerantToken(string token)
    {
        var sb = new StringBuilder();
        var decomposed = token.Normalize(NormalizationForm.FormD);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;

            sb.Append(char.ToLowerInvariant(ch) switch
            {
                'a' => "[aáàâã]",
                'e' => "[eéê]",
                'i' => "[ií]",
                'o' => "[oóôõ]",
                'u' => "[uú]",
                'c' => "[cç]",
                _ => Regex.Escape(ch.ToString())
            });
        }
        return sb.ToString();
    }

    private static string BuildNumberRegexAlternation()
    {
        var wordAlts = PortugueseNumberWords.Keys
            .OrderByDescending(k => k.Length)
            .Select(k => Regex.Escape(k).Replace("\\ ", "\\s+"));

        return @"\d+[º°ª]?|" + string.Join("|", wordAlts);
    }

    private static string? NormalizeNumber(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var trimmed = raw.Trim().TrimEnd('º', '°', 'ª');
        if (int.TryParse(trimmed, out _))
            return trimmed;

        var collapsed = Regex.Replace(trimmed, @"\s+", " ");
        if (PortugueseNumberWords.TryGetValue(collapsed, out var mapped))
            return mapped;

        return trimmed;
    }

    private static string CleanSegment(string raw)
    {
        var cleaned = raw.Trim().TrimStart(':', '-', '–', '—', ',', '.', ';').Trim();
        if (cleaned.Length == 0)
            return string.Empty;

        if (char.IsLetter(cleaned[0]) && char.IsLower(cleaned[0]))
            return char.ToUpper(cleaned[0], CultureInfo.CurrentCulture) + cleaned[1..];

        return cleaned;
    }
}

