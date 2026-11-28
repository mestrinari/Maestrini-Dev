using System.Text;
using MaestriniDev.Models;
namespace MaestriniDev.Services;
public static class CurlImporter
{
 public static ApiRequest Parse(string source)
 {
  var tokens = new List<string>(); var word = new StringBuilder(); char quote = '\0'; bool escaped = false;
  source = source.Replace("\\\r\n", " ").Replace("\\\n", " ");
  foreach (var c in source)
  {
   if (escaped) { word.Append(c); escaped = false; continue; }
   if (c == '\\' && quote != '\'') { escaped = true; continue; }
   if (quote != '\0') { if (c == quote) quote = '\0'; else word.Append(c); continue; }
   if (c is '\'' or '"') { quote = c; continue; }
   if (char.IsWhiteSpace(c)) { if (word.Length > 0) { tokens.Add(word.ToString()); word.Clear(); } continue; }
   word.Append(c);
  }
  if (quote != '\0') throw new ArgumentException("Aspas não fechadas no cURL.");
  if (escaped) word.Append('\\');
  if (word.Length > 0) tokens.Add(word.ToString());
  if (tokens.Count == 0 || tokens[0] is not ("curl" or "curl.exe")) throw new ArgumentException("Cole um comando curl Bash.");
  var result = new ApiRequest { Url = "", Headers = "" }; var headers = new List<string>(); bool explicitMethod = false;
  for (int i = 1; i < tokens.Count; i++)
  {
   string Next() => ++i < tokens.Count ? tokens[i] : throw new ArgumentException("Opção cURL sem valor.");
   switch(tokens[i])
   {
    case "-X": case "--request": result.Method = Next().ToUpperInvariant(); explicitMethod = true; break;
    case "-H": case "--header": headers.Add(Next()); break;
    case "--url": result.Url = Next(); break;
    case "-d": case "--data": case "--data-raw": case "--data-binary":
     var data = Next(); if (data.StartsWith('@')) throw new ArgumentException("Importação de @arquivo não suportada; selecione o arquivo na interface.");
     result.Body += (result.Body.Length > 0 ? "&" : "") + data; result.Payload = "Texto"; break;
    case "-u": case "--user":
     var auth = Next().Split(':', 2); result.Auth = "Basic"; result.Username = auth[0]; result.Password = auth.Length > 1 ? auth[1] : ""; break;
    case "-L": case "--location": result.FollowRedirects = true; break;
    case "--max-time": result.TimeoutMs = checked((int)(double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture) * 1000)); break;
    case "--compressed": case "-s": case "--silent": case "-S": case "--show-error": break;
    default:
     if (tokens[i].StartsWith('-')) throw new ArgumentException($"Opção não suportada: {tokens[i]}");
     if (result.Url.Length > 0) throw new ArgumentException("Use apenas uma URL por chamada.");
     result.Url = tokens[i]; break;
   }
  }
  if (!Uri.TryCreate(result.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new ArgumentException("URL HTTP/HTTPS ausente ou inválida.");
  if (!explicitMethod && result.Payload != "Sem body") result.Method = "POST";
  result.Headers = string.Join("\n", headers);
  var contentType = headers.FirstOrDefault(h => h.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase)) ?? "";
  if (result.Payload != "Sem body") result.Payload = contentType.Contains("json", StringComparison.OrdinalIgnoreCase) || result.Body.TrimStart().StartsWith('{') || result.Body.TrimStart().StartsWith('[') ? "JSON" : contentType.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) ? "Form URL Encoded" : "Texto";
  return result;
 }
}
