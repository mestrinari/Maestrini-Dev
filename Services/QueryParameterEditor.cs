namespace MaestriniDev.Services;

internal static class QueryParameterEditor
{
    public static string Read(string url)
    {
        var (query, fragment) = QueryBounds(url);
        return query < 0 ? "" : url[(query + 1)..fragment].Replace('&', '\n');
    }

    public static string Apply(string url, string parameters)
    {
        var lines = parameters.Replace("\r\n", "\n", StringComparison.Ordinal);
        for (var index = 0; index < lines.Length; index++)
        {
            var character = lines[index];
            if (character == '\n') continue;
            if (character is '&' or '#' || char.IsWhiteSpace(character) || char.IsControl(character))
                throw new ArgumentException("Use um parâmetro por linha e codifique espaços ou separadores como %20, %26 e %23.");
            if (character != '%') continue;
            if (index + 2 >= lines.Length || !Uri.IsHexDigit(lines[index + 1]) || !Uri.IsHexDigit(lines[index + 2]))
                throw new ArgumentException("Cada % deve ser seguido de dois dígitos hexadecimais no editor de parâmetros.");
            index += 2;
        }

        var (query, fragment) = QueryBounds(url);
        var prefix = url[..(query >= 0 ? query : fragment)];
        var suffix = url[fragment..];
        return lines.Length == 0 ? prefix + suffix : prefix + "?" + lines.Replace('\n', '&') + suffix;
    }

    private static (int Query, int Fragment) QueryBounds(string url)
    {
        var fragment = url.IndexOf('#');
        if (fragment < 0) fragment = url.Length;
        return (url.AsSpan(0, fragment).IndexOf('?'), fragment);
    }
}
