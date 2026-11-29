using System.Globalization;
using System.Text;
using MaestriniDev.Models;

namespace MaestriniDev.Services;

public static class CurlImporter
{
    public static ApiRequest Parse(string source)
    {
        var tokens = Tokenize(source);
        if (tokens.Count == 0 || tokens[0] is not ("curl" or "curl.exe"))
            throw new ArgumentException("Cole um comando curl Bash.");

        var result = new ApiRequest { Url = "", Headers = "", FollowRedirects = false };
        var headers = new List<string>();
        var data = new List<string>();
        var explicitMethod = false;
        for (var index = 1; index < tokens.Count; index++)
        {
            var token = tokens[index];
            string? attached = null;
            var equals = token.IndexOf('=');
            if (token.StartsWith("--", StringComparison.Ordinal) && equals > 2)
            {
                attached = token[(equals + 1)..];
                token = token[..equals];
            }
            else if (token.Length > 2 && token[..2] is "-X" or "-H" or "-d" or "-u")
            {
                attached = token[2..];
                token = token[..2];
            }

            string Value()
            {
                if (attached is not null)
                {
                    var value = attached;
                    attached = null;
                    return value;
                }
                if (++index >= tokens.Count) throw new ArgumentException("Opção cURL sem valor.");
                return tokens[index];
            }
            void SetUrl(string url)
            {
                if (result.Url.Length != 0) throw new ArgumentException("Use apenas uma URL por chamada.");
                if (url.Length == 0) throw new ArgumentException("Informe uma URL para a chamada.");
                result.Url = url;
            }

            switch (token)
            {
                case "-X": case "--request":
                    result.Method = Value().ToUpperInvariant();
                    explicitMethod = true;
                    break;
                case "-H": case "--header":
                    var header = Value();
                    var separator = header.IndexOf(':');
                    if (separator < 1 || !HttpHeaderSyntax.IsName(header.AsSpan(0, separator))
                        || HttpHeaderSyntax.HasControlCharacter(header.AsSpan(separator + 1))
                        || header.AsSpan(separator + 1).Trim().IsEmpty)
                        throw new ArgumentException("Use cabeçalhos no formato Nome: Valor. Remoção de cabeçalhos e valores vazios não são suportados.");
                    headers.Add(header);
                    break;
                case "--url": SetUrl(Value()); break;
                case "-d": case "--data": case "--data-raw": case "--data-binary":
                    var part = Value();
                    if (token != "--data-raw" && part.StartsWith('@'))
                        throw new ArgumentException("Importação de @arquivo não suportada; selecione o arquivo na interface.");
                    data.Add(part);
                    break;
                case "-u": case "--user":
                    var auth = Value().Split(':', 2);
                    if (auth.Length != 2) throw new ArgumentException("Informe usuário e senha no formato usuário:senha.");
                    result.Auth = "Basic";
                    result.Username = auth[0];
                    result.Password = auth[1];
                    break;
                case "-L": case "--location": result.FollowRedirects = true; break;
                case "--max-time":
                    if (!decimal.TryParse(Value(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds)
                        || seconds < 0 || seconds > int.MaxValue / 1000m)
                        throw new ArgumentException("Tempo limite do cURL inválido.");
                    result.TimeoutMs = (int)decimal.Ceiling(seconds * 1000);
                    break;
                case "--compressed": case "-s": case "--silent": case "-S": case "--show-error": break;
                default:
                    if (token.StartsWith('-')) throw new ArgumentException("Opção cURL não suportada pelo cliente.");
                    SetUrl(token);
                    break;
            }
            if (attached is not null) throw new ArgumentException("A opção cURL não aceita um valor.");
        }

        if (!Uri.TryCreate(result.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException("URL HTTP/HTTPS ausente ou inválida.");
        if (data.Count > 0)
        {
            if (!explicitMethod) result.Method = "POST";
            if (result.Method is "GET" or "HEAD")
                throw new ArgumentException("O cliente não envia corpo em requisições GET ou HEAD.");
            result.Body = string.Join("&", data.SkipWhile(part => part.Length == 0));
            result.Payload = "Texto";
            if (!headers.Any(header => header.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase)))
                headers.Add("Content-Type: application/x-www-form-urlencoded");
        }
        result.Headers = string.Join("\n", headers);
        return result;
    }

    private static List<string> Tokenize(string source)
    {
        var tokens = new List<string>();
        var word = new StringBuilder();
        var quote = '\0';
        var started = false;
        for (var index = 0; index < source.Length; index++)
        {
            var character = source[index];
            if (character == '\\' && quote != '\'')
            {
                if (index + 1 == source.Length) throw new ArgumentException("Escape incompleto no cURL.");
                var next = source[index + 1];
                if (next == '\n' || (next == '\r' && index + 2 < source.Length && source[index + 2] == '\n'))
                {
                    index += next == '\r' ? 2 : 1;
                    continue;
                }
                if (quote == '\0' || next is '"' or '\\' or '$' or '\x60')
                {
                    word.Append(next);
                    started = true;
                    index++;
                    continue;
                }
            }

            if (quote != '\0')
            {
                if (character == quote) quote = '\0';
                else if (quote == '"' && character is '$' or '\x60') throw UnsupportedShellSyntax();
                else word.Append(character);
                continue;
            }
            if (character is '\'' or '"')
            {
                quote = character;
                started = true;
            }
            else if (char.IsWhiteSpace(character))
            {
                if (!started) continue;
                tokens.Add(word.ToString());
                word.Clear();
                started = false;
            }
            else
            {
                if (character is '$' or '\x60' or '|' or '&' or ';' or '<' or '>') throw UnsupportedShellSyntax();
                word.Append(character);
                started = true;
            }
        }
        if (quote != '\0') throw new ArgumentException("Aspas não fechadas no cURL.");
        if (started) tokens.Add(word.ToString());
        return tokens;
    }

    private static ArgumentException UnsupportedShellSyntax() =>
        new("Expansões e operadores de shell não são suportados. Cole uma única requisição com valores literais.");
}
