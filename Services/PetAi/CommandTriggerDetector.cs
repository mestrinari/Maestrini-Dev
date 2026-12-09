using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MaestriniDev.Services.PetAi;

public enum TriggerKind
{
    None,
    StartTicketTemplate,
    FinalizeDraft,
    ClearDraft,
    UndoDraft
}

public sealed record TriggerMatch(TriggerKind Kind, string MatchedPhrase, string RemainderText);

public static class CommandTriggerDetector
{
    private static readonly string[] StartPhrases =
    [
        "ei panda anota isso",
        "ei panda anote isso",
        "ei panda anota ai",
        "panda anota isso",
        "panda anote isso",
        "panda anota ai",
        "panda abre chamado",
        "panda abrir chamado",
        "panda monta um chamado",
        "panda monta chamado",
        "panda monta o prompt",
        "panda prepara o prompt",
        "panda cria um chamado",
        "anota isso panda",
        "anota ai panda"
    ];

    private static readonly string[] FinalizePhrases =
    [
        "finaliza",
        "finalizar",
        "pode fechar",
        "conclui o chamado",
        "concluir chamado",
        "terminou"
    ];

    private static readonly string[] ClearPhrases =
    [
        "limpa tudo",
        "limpar tudo",
        "zera o campo",
        "cancela o chamado",
        "cancelar chamado"
    ];

    private static readonly string[] UndoPhrases =
    [
        "desfaz",
        "desfazer",
        "volta a ultima alteracao",
        "voltar ultima alteracao"
    ];

    public static TriggerMatch Detect(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return new TriggerMatch(TriggerKind.None, string.Empty, string.Empty);

        var trimmed = input.Trim();
        var normalized = NormalizeForMatch(trimmed);

        if (MatchesExactOrPrefix(normalized, ClearPhrases, out var clearPhrase))
            return new TriggerMatch(TriggerKind.ClearDraft, clearPhrase, string.Empty);

        if (MatchesExactOrPrefix(normalized, UndoPhrases, out var undoPhrase))
            return new TriggerMatch(TriggerKind.UndoDraft, undoPhrase, string.Empty);

        if (MatchesExactOrPrefix(normalized, FinalizePhrases, out var finPhrase))
            return new TriggerMatch(TriggerKind.FinalizeDraft, finPhrase, string.Empty);

        if (TryMatchStartTrigger(trimmed, normalized, out var matchedStart, out var remainder))
            return new TriggerMatch(TriggerKind.StartTicketTemplate, matchedStart, remainder);

        return new TriggerMatch(TriggerKind.None, string.Empty, trimmed);
    }

    private static bool TryMatchStartTrigger(
        string original,
        string normalized,
        out string matchedPhrase,
        out string remainder)
    {
        var normWords = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var phrase in StartPhrases)
        {
            var phraseWords = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (normWords.Length < phraseWords.Length)
                continue;

            var matched = true;
            for (var i = 0; i < phraseWords.Length; i++)
            {
                if (!WordsClose(normWords[i], phraseWords[i]))
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                matchedPhrase = phrase;
                remainder = ExtractRemainderByWordCount(original, phraseWords.Length);
                return true;
            }
        }

        matchedPhrase = string.Empty;
        remainder = original;
        return false;
    }

    private static bool MatchesExactOrPrefix(string normalized, string[] candidates, out string matched)
    {
        foreach (var candidate in candidates)
        {
            if (string.Equals(normalized, candidate, StringComparison.Ordinal))
            {
                matched = candidate;
                return true;
            }
        }
        matched = string.Empty;
        return false;
    }

    private static bool WordsClose(string actual, string target)
    {
        if (string.Equals(actual, target, StringComparison.Ordinal))
            return true;

        if (target.Length >= 4 && Math.Abs(actual.Length - target.Length) <= 1)
            return Levenshtein(actual, target) <= 1;

        return false;
    }

    private static string ExtractRemainderByWordCount(string original, int wordsToSkip)
    {
        var i = 0;
        var skipped = 0;
        var inWord = false;

        while (i < original.Length)
        {
            var isWordChar = char.IsLetterOrDigit(original[i]);
            if (isWordChar && !inWord)
            {
                inWord = true;
            }
            else if (!isWordChar && inWord)
            {
                inWord = false;
                skipped++;
                if (skipped >= wordsToSkip)
                    break;
            }
            i++;
        }

        if (inWord)
            skipped++;

        if (skipped < wordsToSkip)
            return string.Empty;

        while (i < original.Length && (char.IsWhiteSpace(original[i]) || char.IsPunctuation(original[i])))
            i++;

        return i < original.Length ? original[i..].Trim() : string.Empty;
    }

    internal static string NormalizeForMatch(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        var lastSpace = true;

        foreach (var ch in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark)
                continue;

            var lower = char.ToLowerInvariant(ch);
            if (char.IsLetterOrDigit(lower))
            {
                sb.Append(lower);
                lastSpace = false;
            }
            else if (!lastSpace)
            {
                sb.Append(' ');
                lastSpace = true;
            }
        }

        return sb.ToString().Trim();
    }

    private static int Levenshtein(string a, string b)
    {
        var costs = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
            costs[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            var prev = i - 1;
            costs[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cur = costs[j];
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                costs[j] = Math.Min(Math.Min(costs[j] + 1, costs[j - 1] + 1), prev + cost);
                prev = cur;
            }
        }

        return costs[b.Length];
    }
}

