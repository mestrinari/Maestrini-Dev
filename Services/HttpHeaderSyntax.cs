namespace MaestriniDev.Services;

internal static class HttpHeaderSyntax
{
    public static bool IsName(ReadOnlySpan<char> name)
    {
        const string punctuation = "!#$%&'*+-.^_\x60|~";
        if (name.IsEmpty) return false;
        foreach (var character in name)
            if (!char.IsAsciiLetterOrDigit(character) && !punctuation.Contains(character))
                return false;
        return true;
    }

    public static bool HasControlCharacter(ReadOnlySpan<char> value)
    {
        foreach (var character in value)
            if (char.IsControl(character) && character != '\t') return true;
        return false;
    }
}
