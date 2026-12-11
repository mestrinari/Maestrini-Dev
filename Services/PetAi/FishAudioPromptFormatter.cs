using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace MaestriniDev.Services.PetAi;

public static partial class FishAudioPromptFormatter
{
    private static readonly string[] SubtleLadder =
        ["[calm]", "[curious]", "[serious]", "[annoyed]", "[frustrated]"];

    private static readonly string[] ModerateLadder =
        ["[calm]", "[serious]", "[annoyed]", "[frustrated]", "[angry]"];

    private static readonly string[] IntenseLadder =
        ["[serious]", "[annoyed]", "[frustrated]", "[angry]", "[furious]"];

    private static readonly string[] ExplosiveLadder =
        ["[annoyed]", "[frustrated]", "[angry]", "[furious]", "[shouting]"];

    [GeneratedRegex(@"^\s*\[[a-zA-Z][a-zA-Z0-9\s_-]*\]", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingFishTagRegex();

    [GeneratedRegex(@"^\s*(\d+)[\.\)]\s+(?:\[[ xX]\]\s+)?(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberedListItemRegex();

    [GeneratedRegex(@"^\s*[-*•]\s+(?:\[[ xX]\]\s+)?(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex BulletListItemRegex();

    [GeneratedRegex(@"^\s*#{1,6}\s+(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^\s*(?:>\s*)+", RegexOptions.CultureInvariant)]
    private static partial Regex QuotePrefixRegex();

    [GeneratedRegex(@"\s{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex MultiSpaceRegex();

    public static string[] GetPresetTags(FishAudioListIntensity intensity) => intensity switch
    {
        FishAudioListIntensity.Off => [],
        FishAudioListIntensity.Subtle => SubtleLadder,
        FishAudioListIntensity.Moderate => ModerateLadder,
        FishAudioListIntensity.Intense => IntenseLadder,
        FishAudioListIntensity.Explosive => ExplosiveLadder,
        _ => ModerateLadder
    };

    public static string[] ResolveTagLadder(FishAudioConfig? config)
    {
        if (config is null)
            return GetPresetTags(FishAudioListIntensity.Moderate);

        if (!config.EnablePromptFormatting || config.ListIntensity == FishAudioListIntensity.Off)
            return [];

        if (!string.IsNullOrWhiteSpace(config.CustomListTags))
        {
            var custom = ParseCustomTags(config.CustomListTags);
            if (custom.Length > 0)
                return custom;
        }

        return GetPresetTags(config.ListIntensity);
    }

    public static string Format(string text, FishAudioConfig? config = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            return text;

        if (config is { EnablePromptFormatting: false })
            return text;

        var ladder = ResolveTagLadder(config);
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var formattedLines = new List<string>(lines.Length);

        var listIndex = 0;
        var inList = false;

        foreach (var rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                listIndex = 0;
                inList = false;
                if (formattedLines.Count > 0 && formattedLines[^1].Length > 0)
                    formattedLines.Add(string.Empty);
                continue;
            }

            var numberedMatch = NumberedListItemRegex().Match(rawLine);
            if (numberedMatch.Success)
            {
                var number = numberedMatch.Groups[1].Value;
                var cleanedItem = CleanInlineMarkdown(numberedMatch.Groups[2].Value);
                formattedLines.Add(FormatListItem($"{number}. {cleanedItem}", cleanedItem, ladder, listIndex, inList));
                listIndex++;
                inList = true;
                continue;
            }

            var bulletMatch = BulletListItemRegex().Match(rawLine);
            if (bulletMatch.Success)
            {
                var cleanedItem = CleanInlineMarkdown(bulletMatch.Groups[1].Value);
                formattedLines.Add(FormatListItem(cleanedItem, cleanedItem, ladder, listIndex, inList));
                listIndex++;
                inList = true;
                continue;
            }

            var headingMatch = HeadingRegex().Match(rawLine);
            if (headingMatch.Success)
            {
                listIndex = 0;
                inList = false;
                var headingText = CleanInlineMarkdown(headingMatch.Groups[1].Value);
                if (headingText.Length > 0 && !headingText.EndsWith("[break]", StringComparison.OrdinalIgnoreCase))
                    headingText += " [break]";
                if (headingText.Length > 0)
                    formattedLines.Add(headingText);
                continue;
            }

            listIndex = 0;
            inList = false;
            var cleanedParagraph = CleanInlineMarkdown(rawLine);
            if (cleanedParagraph.Length > 0)
                formattedLines.Add(cleanedParagraph);
        }

        while (formattedLines.Count > 0 && formattedLines[^1].Length == 0)
            formattedLines.RemoveAt(formattedLines.Count - 1);

        return string.Join("\n", formattedLines).Trim();
    }

    private static string FormatListItem(
        string displayText,
        string itemBody,
        string[] ladder,
        int listIndex,
        bool inList)
    {
        if (ladder.Length == 0 || LeadingFishTagRegex().IsMatch(itemBody))
            return displayText;

        var tag = ladder[Math.Min(listIndex, ladder.Length - 1)];
        return inList
            ? $"[break] {tag} {displayText}"
            : $"{tag} {displayText}";
    }

    private static string[] ParseCustomTags(string rawTags)
    {
        var parts = rawTags.Split([",", ";", "|", "->"], StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>(parts.Length);

        foreach (var part in parts)
        {
            var token = part.Trim();
            if (token.Length == 0)
                continue;

            if (!(token.StartsWith('[') && token.EndsWith(']')))
                token = $"[{token.Trim('[', ']')}]";

            if (token.Length > 2)
                result.Add(token);
        }

        return [.. result];
    }

    private static string CleanInlineMarkdown(string value)
    {
        var cleaned = QuotePrefixRegex().Replace(value, string.Empty)
            .Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("__", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal);

        return MultiSpaceRegex().Replace(cleaned, " ").Trim();
    }
}

