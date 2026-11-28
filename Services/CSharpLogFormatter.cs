using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MaestriniDev.Services;

public enum LogValueKind
{
    Null,
    Boolean,
    Number,
    DateTime,
    String,
    Entity,
    EntityList,
    ScalarList
}

public sealed record ParsedLogValue(
    LogValueKind Kind,
    string? RawScalar = null,
    ParsedLogEntity? Entity = null,
    IReadOnlyList<ParsedLogEntity>? EntityList = null,
    IReadOnlyList<ParsedLogValue>? ScalarList = null,
    string? ElementTypeName = null);

public sealed record ParsedLogProperty(string Name, ParsedLogValue Value);

public sealed record ParsedLogEntity(
    string ClassName,
    string? VariableName,
    IReadOnlyList<ParsedLogProperty> Properties,
    bool IsListContainer = false,
    IReadOnlyList<ParsedLogEntity>? ListItems = null);

/// <summary>
/// Parses linear C#/ORM/text/JSON logs of objects and entities and formats them either into
/// structured C# Object Initializers (following the strict C# log formatting rules) or into structured JSON.
/// </summary>
public static class CSharpLogFormatter
{
    private static readonly string[] DateFormats =
    [
        "dd/MM/yyyy HH:mm:ss",
        "dd/MM/yyyy HH:mm:ss.fff",
        "dd/MM/yyyy HH:mm",
        "dd/MM/yyyy",
        "yyyy-MM-ddTHH:mm:ss",
        "yyyy-MM-ddTHH:mm:ssZ",
        "yyyy-MM-ddTHH:mm:ss.fff",
        "yyyy-MM-ddTHH:mm:ss.fffZ",
        "yyyy-MM-ddTHH:mm:ss.fffffff",
        "yyyy-MM-ddTHH:mm:ss.fffffffZ",
        "yyyy-MM-ddTHH:mm:sszzz",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-dd HH:mm:ss.fff",
        "yyyy-MM-dd HH:mm"
    ];

    private static readonly Regex ProxyPattern = new(
        @"^(?:Castle\.Proxies\.|System\.Data\.Entity\.DynamicProxies\.|NHibernate\.Proxy\.|Microsoft\.EntityFrameworkCore\.Proxies\.)[A-Za-z0-9_`+.$]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex IsoOrBrDatePattern = new(
        @"^(?:\d{2}/\d{2}/\d{4}(?:\s+\d{2}:\d{2}(?::\d{2}(?:\.\d{1,7})?)?)?|\d{4}-\d{2}-\d{2}[T\s]\d{2}:\d{2}(?::\d{2}(?:\.\d{1,7})?)?(?:Z|[+-]\d{2}:?\d{2})?)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex DateTimeParseCallPattern = new(
        @"^DateTime\.Parse\(\s*""([^""]+)""\s*\)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Formats raw linear log text into C# Object Initializers following the strict C# entity log rules.
    /// </summary>
    public static string FormatToCSharp(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;

        var entities = ParseInput(input);
        if (entities.Count == 0)
            return input.Trim();

        var grouped = GroupRelatedEntities(entities);
        var sb = new StringBuilder();
        var usedVarNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < grouped.Count; i++)
        {
            if (i > 0)
            {
                sb.AppendLine();
                sb.AppendLine();
            }

            var entity = grouped[i];
            if (entity.IsListContainer && entity.ListItems is { Count: > 0 })
            {
                var itemClass = CleanIdentifier(entity.ClassName, "Registro");
                var baseListVar = ToCamelCase(entity.VariableName ?? Pluralize(itemClass));
                var listVar = NextUniqueVariableName(baseListVar, usedVarNames);

                sb.Append("List<").Append(itemClass).Append("> ").Append(listVar).AppendLine(" = new()");
                sb.AppendLine("{");
                for (var j = 0; j < entity.ListItems.Count; j++)
                {
                    sb.Append("    ").Append(FormatInlineEntityInitializer(entity.ListItems[j]));
                    if (j < entity.ListItems.Count - 1)
                        sb.Append(',');
                    sb.AppendLine();
                }
                sb.Append("};");
            }
            else
            {
                var className = CleanIdentifier(entity.ClassName, "Objeto");
                var baseVar = ToCamelCase(entity.VariableName ?? className);
                var varName = NextUniqueVariableName(baseVar, usedVarNames);

                sb.Append(className).Append(' ').Append(varName).Append(" = new ").AppendLine(className);
                sb.AppendLine("{");
                WriteEntityPropertiesCSharp(sb, entity.Properties, indentLevel: 1);
                sb.Append("};");
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Formats raw linear log text (or C# object initializer log or unformatted/escaped JSON) into indented JSON.
    /// </summary>
    public static string FormatToJson(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return "{}";

        var trimmed = UnwrapEscapedJsonStringIfNeeded(input.Trim());

        // If the input is already valid JSON, pretty-print it directly.
        if (TryFormatRawJson(trimmed, out var prettyJson))
            return prettyJson;

        var entities = ParseInput(trimmed);
        if (entities.Count == 0)
        {
            // Fallback: wrap raw text lines into a structured JSON payload without losing any data.
            var lines = trimmed.Replace("\r\n", "\n").Replace('\r', '\n')
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToArray();
            return JsonSerializer.Serialize(new { log = lines }, JsonWriteOptions);
        }

        var grouped = GroupRelatedEntities(entities);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }))
        {
            if (grouped.Count == 1 && !grouped[0].IsListContainer)
            {
                WriteEntityJson(writer, grouped[0], includeClassMetadata: true);
            }
            else
            {
                writer.WriteStartArray();
                foreach (var entity in grouped)
                {
                    if (entity.IsListContainer && entity.ListItems != null)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("$collection", $"List<{CleanIdentifier(entity.ClassName, "Registro")}>");
                        writer.WritePropertyName("items");
                        writer.WriteStartArray();
                        foreach (var item in entity.ListItems)
                            WriteEntityJson(writer, item, includeClassMetadata: false);
                        writer.WriteEndArray();
                        writer.WriteEndObject();
                    }
                    else
                    {
                        WriteEntityJson(writer, entity, includeClassMetadata: true);
                    }
                }
                writer.WriteEndArray();
            }
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static readonly JsonSerializerOptions JsonWriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static void WriteEntityPropertiesCSharp(StringBuilder sb, IReadOnlyList<ParsedLogProperty> properties, int indentLevel)
    {
        var indent = new string(' ', indentLevel * 4);
        for (var i = 0; i < properties.Count; i++)
        {
            var prop = properties[i];
            var propName = CleanIdentifier(prop.Name, $"Propriedade{i + 1}");
            sb.Append(indent).Append(propName).Append(" = ");
            WriteValueCSharp(sb, propName, prop.Value, indentLevel);
            if (i < properties.Count - 1)
                sb.Append(',');
            sb.AppendLine();
        }
    }

    private static void WriteValueCSharp(StringBuilder sb, string propertyName, ParsedLogValue value, int indentLevel)
    {
        var indent = new string(' ', indentLevel * 4);
        switch (value.Kind)
        {
            case LogValueKind.Null:
                sb.Append("null");
                break;

            case LogValueKind.Boolean:
                sb.Append(value.RawScalar);
                break;

            case LogValueKind.Number:
                sb.Append(value.RawScalar);
                break;

            case LogValueKind.DateTime:
                sb.Append("DateTime.Parse(\"").Append(EscapeCSharpString(value.RawScalar ?? "")).Append("\")");
                break;

            case LogValueKind.String:
                sb.Append('"').Append(EscapeCSharpString(value.RawScalar ?? "")).Append('"');
                break;

            case LogValueKind.Entity when value.Entity != null:
                var nestedClass = CleanIdentifier(value.Entity.ClassName, CleanIdentifier(propertyName, "Objeto"));
                sb.Append("new ").AppendLine(nestedClass);
                sb.Append(indent).AppendLine("{");
                WriteEntityPropertiesCSharp(sb, value.Entity.Properties, indentLevel + 1);
                sb.Append(indent).Append('}');
                break;

            case LogValueKind.EntityList when value.EntityList != null:
                var itemType = CleanIdentifier(
                    value.ElementTypeName ?? value.EntityList.FirstOrDefault()?.ClassName ?? Singularize(propertyName),
                    "Item");
                if (value.EntityList.Count == 0)
                {
                    sb.Append("new List<").Append(itemType).Append(">()");
                }
                else
                {
                    sb.Append("new List<").Append(itemType).AppendLine(">");
                    sb.Append(indent).AppendLine("{");
                    var childIndent = new string(' ', (indentLevel + 1) * 4);
                    for (var i = 0; i < value.EntityList.Count; i++)
                    {
                        sb.Append(childIndent).Append(FormatInlineEntityInitializer(value.EntityList[i]));
                        if (i < value.EntityList.Count - 1)
                            sb.Append(',');
                        sb.AppendLine();
                    }
                    sb.Append(indent).Append('}');
                }
                break;

            case LogValueKind.ScalarList when value.ScalarList != null:
                var scalarType = InferScalarListType(value.ScalarList);
                if (value.ScalarList.Count == 0)
                {
                    sb.Append("new List<").Append(scalarType).Append(">()");
                }
                else
                {
                    sb.Append("new List<").Append(scalarType).Append("> { ");
                    for (var i = 0; i < value.ScalarList.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        WriteValueCSharp(sb, propertyName, value.ScalarList[i], indentLevel + 1);
                    }
                    sb.Append(" }");
                }
                break;

            default:
                sb.Append("null");
                break;
        }
    }

    private static string FormatInlineEntityInitializer(ParsedLogEntity entity)
    {
        var sb = new StringBuilder();
        sb.Append("new() { ");
        for (var i = 0; i < entity.Properties.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            var prop = entity.Properties[i];
            var propName = CleanIdentifier(prop.Name, $"Campo{i + 1}");
            sb.Append(propName).Append(" = ").Append(FormatInlineValueCSharp(propName, prop.Value));
        }
        sb.Append(" }");
        return sb.ToString();
    }

    private static string FormatInlineValueCSharp(string propertyName, ParsedLogValue value)
    {
        return value.Kind switch
        {
            LogValueKind.Null => "null",
            LogValueKind.Boolean => value.RawScalar ?? "false",
            LogValueKind.Number => value.RawScalar ?? "0",
            LogValueKind.DateTime => $"DateTime.Parse(\"{EscapeCSharpString(value.RawScalar ?? "")}\")",
            LogValueKind.String => $"\"{EscapeCSharpString(value.RawScalar ?? "")}\"",
            LogValueKind.Entity when value.Entity != null => FormatInlineEntityInitializer(value.Entity),
            LogValueKind.EntityList when value.EntityList != null =>
                $"new List<{CleanIdentifier(value.ElementTypeName ?? value.EntityList.FirstOrDefault()?.ClassName ?? Singularize(propertyName), "Item")}> {{ {string.Join(", ", value.EntityList.Select(FormatInlineEntityInitializer))} }}",
            LogValueKind.ScalarList when value.ScalarList != null =>
                $"new List<{InferScalarListType(value.ScalarList)}> {{ {string.Join(", ", value.ScalarList.Select(v => FormatInlineValueCSharp(propertyName, v)))} }}",
            _ => "null"
        };
    }

    private static void WriteEntityJson(Utf8JsonWriter writer, ParsedLogEntity entity, bool includeClassMetadata)
    {
        writer.WriteStartObject();
        if (includeClassMetadata && !string.IsNullOrWhiteSpace(entity.ClassName))
        {
            writer.WriteString("$type", CleanIdentifier(entity.ClassName, "Objeto"));
        }

        var seenProps = new HashSet<string>(StringComparer.Ordinal);
        foreach (var prop in entity.Properties)
        {
            var name = prop.Name;
            if (!seenProps.Add(name))
            {
                var suffix = 2;
                while (!seenProps.Add($"{name}_{suffix}")) suffix++;
                name = $"{name}_{suffix}";
            }
            writer.WritePropertyName(name);
            WriteValueJson(writer, prop.Value);
        }
        writer.WriteEndObject();
    }

    private static void WriteValueJson(Utf8JsonWriter writer, ParsedLogValue value)
    {
        switch (value.Kind)
        {
            case LogValueKind.Null:
                writer.WriteNullValue();
                break;
            case LogValueKind.Boolean:
                writer.WriteBooleanValue(string.Equals(value.RawScalar, "true", StringComparison.OrdinalIgnoreCase));
                break;
            case LogValueKind.Number:
                var numText = (value.RawScalar ?? "0").TrimEnd('m', 'M', 'd', 'D', 'f', 'F', 'L', 'l');
                if (long.TryParse(numText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l))
                    writer.WriteNumberValue(l);
                else if (decimal.TryParse(numText, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    writer.WriteNumberValue(d);
                else
                    writer.WriteStringValue(value.RawScalar);
                break;
            case LogValueKind.DateTime:
            case LogValueKind.String:
                writer.WriteStringValue(value.RawScalar ?? "");
                break;
            case LogValueKind.Entity when value.Entity != null:
                WriteEntityJson(writer, value.Entity, includeClassMetadata: !string.IsNullOrWhiteSpace(value.Entity.ClassName) && value.Entity.ClassName != "Objeto");
                break;
            case LogValueKind.EntityList when value.EntityList != null:
                writer.WriteStartArray();
                foreach (var item in value.EntityList)
                    WriteEntityJson(writer, item, includeClassMetadata: false);
                writer.WriteEndArray();
                break;
            case LogValueKind.ScalarList when value.ScalarList != null:
                writer.WriteStartArray();
                foreach (var item in value.ScalarList)
                    WriteValueJson(writer, item);
                writer.WriteEndArray();
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }

    #region Input Parsing (Linear Logs, C#/ORM Dumps, Key-Value & JSON)

    public static IReadOnlyList<ParsedLogEntity> ParseInput(string input)
    {
        var cleaned = UnwrapEscapedJsonStringIfNeeded(input.Trim());
        if (string.IsNullOrWhiteSpace(cleaned))
            return [];

        // 1. Check if input is JSON (object or array) or contains embedded JSON payload.
        if (TryParseJsonEntities(cleaned, out var jsonEntities) && jsonEntities.Count > 0)
            return jsonEntities;

        // 2. Check if input has braced entity blocks: ClassName { Prop = Val, ... } or new ClassName { ... } or List<ClassName> x = new() { ... }
        if (cleaned.Contains('{') && cleaned.Contains('}'))
        {
            var braced = ParseBracedEntities(cleaned);
            if (braced.Count > 0)
                return braced;
        }

        // 3. Parse linear / line-by-line / delimited key-value entity logs.
        return ParseLinearKeyValueEntities(cleaned);
    }

    private static string UnwrapEscapedJsonStringIfNeeded(string text)
    {
        if (text.Length >= 2 && text.StartsWith('"') && text.EndsWith('"'))
        {
            try
            {
                var unescaped = JsonSerializer.Deserialize<string>(text);
                if (!string.IsNullOrWhiteSpace(unescaped))
                    return unescaped.Trim();
            }
            catch
            {
                // Keep original text if it is not a single JSON string literal.
            }
        }
        return text;
    }

    private static bool TryFormatRawJson(string text, out string formattedJson)
    {
        formattedJson = "";
        if (!(text.StartsWith('{') && text.EndsWith('}')) && !(text.StartsWith('[') && text.EndsWith(']')))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(text);
            formattedJson = JsonSerializer.Serialize(doc.RootElement, JsonWriteOptions);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryParseJsonEntities(string text, out List<ParsedLogEntity> entities)
    {
        entities = [];
        if (!(text.StartsWith('{') && text.EndsWith('}')) && !(text.StartsWith('[') && text.EndsWith(']')))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                entities.Add(JsonObjectToEntity(doc.RootElement, "Objeto"));
                return true;
            }
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                var listItems = new List<ParsedLogEntity>();
                foreach (var elem in doc.RootElement.EnumerateArray())
                {
                    if (elem.ValueKind == JsonValueKind.Object)
                        listItems.Add(JsonObjectToEntity(elem, "Item"));
                }
                if (listItems.Count > 0)
                {
                    var className = listItems[0].ClassName != "Item" ? listItems[0].ClassName : "Registro";
                    entities.Add(new ParsedLogEntity(className, Pluralize(className), [], IsListContainer: true, ListItems: listItems));
                    return true;
                }
            }
        }
        catch
        {
            // Not strict JSON; continue with C#/ORM log parser.
        }
        return false;
    }

    private static ParsedLogEntity JsonObjectToEntity(JsonElement obj, string fallbackClassName)
    {
        var className = fallbackClassName;
        var props = new List<ParsedLogProperty>();

        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name is "$type" or "__type" or "@type" && prop.Value.ValueKind == JsonValueKind.String)
            {
                var extracted = ExtractShortClassName(prop.Value.GetString() ?? fallbackClassName);
                if (!string.IsNullOrWhiteSpace(extracted))
                    className = extracted;
                continue;
            }

            props.Add(new ParsedLogProperty(prop.Name, JsonElementToValue(prop.Name, prop.Value)));
        }

        return new ParsedLogEntity(className, null, props);
    }

    private static ParsedLogValue JsonElementToValue(string propName, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return new ParsedLogValue(LogValueKind.Null);

            case JsonValueKind.True:
                return new ParsedLogValue(LogValueKind.Boolean, "true");

            case JsonValueKind.False:
                return new ParsedLogValue(LogValueKind.Boolean, "false");

            case JsonValueKind.Number:
                return new ParsedLogValue(LogValueKind.Number, element.GetRawText());

            case JsonValueKind.String:
                var str = element.GetString() ?? "";
                if (TryNormalizeDateString(str, out var formattedDate))
                    return new ParsedLogValue(LogValueKind.DateTime, formattedDate);
                return new ParsedLogValue(LogValueKind.String, str);

            case JsonValueKind.Object:
                var nestedClass = CleanIdentifier(propName, "Objeto");
                return new ParsedLogValue(LogValueKind.Entity, Entity: JsonObjectToEntity(element, nestedClass));

            case JsonValueKind.Array:
                var items = element.EnumerateArray().ToArray();
                if (items.All(x => x.ValueKind == JsonValueKind.Object))
                {
                    var itemType = CleanIdentifier(Singularize(propName), "Item");
                    var entityItems = items.Select(x => JsonObjectToEntity(x, itemType)).ToArray();
                    return new ParsedLogValue(LogValueKind.EntityList, EntityList: entityItems, ElementTypeName: itemType);
                }
                var scalarItems = items.Select(x => JsonElementToValue(propName, x)).ToArray();
                return new ParsedLogValue(LogValueKind.ScalarList, ScalarList: scalarItems);

            default:
                return new ParsedLogValue(LogValueKind.String, element.GetRawText());
        }
    }

    private static List<ParsedLogEntity> ParseBracedEntities(string text)
    {
        var result = new List<ParsedLogEntity>();
        var pos = 0;

        while (pos < text.Length)
        {
            var openBrace = FindNextUnquotedChar(text, '{', pos);
            if (openBrace < 0)
            {
                var trailing = text[pos..].Trim(' ', '\t', '\r', '\n', ';', ',');
                if (!string.IsNullOrWhiteSpace(trailing))
                {
                    result.AddRange(ParseLinearKeyValueEntities(trailing));
                }
                break;
            }

            // Check if there is an unclosed '[' before openBrace that wraps a collection like:
            // List<Exemplo> exemplos = [ { Id = 1, Nome = "A" }, { Id = 2, Nome = "B" } ]
            var bracketOpen = FindEnclosingBracketBeforeBrace(text, pos, openBrace);
            if (bracketOpen >= 0)
            {
                var bracketClose = FindMatchingCloseBracket(text, bracketOpen);
                if (bracketClose > openBrace)
                {
                    var rawHeader = text[pos..bracketOpen].Trim(' ', '\t', '\r', '\n', ';', ',');
                    var bracketBody = text[(bracketOpen + 1)..bracketClose].Trim();
                    var (hdrClass, hdrVar, isExplicitList) = ParseEntityHeader(rawHeader);
                    var defaultItemClass = isExplicitList ? hdrClass : Singularize(hdrClass);
                    var listItems = ParseCollectionItems(bracketBody, defaultItemClass);
                    if (listItems.Count > 0)
                    {
                        var actualItemClass = listItems.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.ClassName) && x.ClassName is not ("Objeto" or "Item"))?.ClassName
                                              ?? defaultItemClass;
                        var listVarName = hdrVar ?? (isExplicitList ? Pluralize(actualItemClass) : hdrClass);
                        result.Add(new ParsedLogEntity(actualItemClass, listVarName, [], IsListContainer: true, ListItems: listItems));
                    }
                    pos = bracketClose + 1;
                    while (pos < text.Length && (char.IsWhiteSpace(text[pos]) || text[pos] is ';' or ','))
                        pos++;
                    continue;
                }
            }

            var headerText = text[pos..openBrace].Trim(' ', '\t', '\r', '\n', ';', ',');
            var closeBrace = FindMatchingCloseBrace(text, openBrace);
            if (closeBrace < 0)
            {
                result.AddRange(ParseLinearKeyValueEntities(text[pos..]));
                break;
            }

            var body = text[(openBrace + 1)..closeBrace].Trim();
            var (className, varName, isListHeader) = ParseEntityHeader(headerText);

            if (isListHeader || LooksLikeEntityCollectionBody(body))
            {
                var defaultItemClass = isListHeader ? className : Singularize(className);
                var listItems = ParseCollectionItems(body, defaultItemClass);
                if (listItems.Count > 0)
                {
                    var actualItemClass = listItems.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.ClassName) && x.ClassName is not ("Objeto" or "Item"))?.ClassName
                                          ?? defaultItemClass;
                    var listVarName = varName ?? (isListHeader ? Pluralize(actualItemClass) : className);
                    result.Add(new ParsedLogEntity(actualItemClass, listVarName, [], IsListContainer: true, ListItems: listItems));
                }
            }
            else
            {
                var props = ParsePropertiesFromBody(body);
                if (props.Count > 0 || !string.IsNullOrWhiteSpace(headerText))
                {
                    result.Add(new ParsedLogEntity(className, varName, props));
                }
            }

            pos = closeBrace + 1;
            while (pos < text.Length && (char.IsWhiteSpace(text[pos]) || text[pos] is ';' or ','))
                pos++;
        }

        return result;
    }

    private static (string ClassName, string? VarName, bool IsList) ParseEntityHeader(string header)
    {
        if (string.IsNullOrWhiteSpace(header))
            return ("Objeto", null, false);

        // Strip leading timestamps / log levels like "[2026-11-19 14:00:00] [INF] "
        var cleaned = Regex.Replace(header, @"^(?:\[[^\]]+\]\s*)+", "").Trim();
        cleaned = Regex.Replace(cleaned, @"^\d{4}-\d{2}-\d{2}[T\s]\d{2}:\d{2}:\d{2}(?:\.\d+)?\s*(?:INFO|DEBUG|WARN|ERROR|TRACE|INF|DBG|WRN|ERR)?\s*[:|-]?\s*", "", RegexOptions.IgnoreCase).Trim();

        // Match: List<ClassName> varName = new(...) or List<ClassName> varName =
        var listMatch = Regex.Match(cleaned, @"(?:IReadOnlyList|IList|ICollection|IEnumerable|List)<\s*([A-Za-z_][A-Za-z0-9_.]*)\s*>(?:\s+([A-Za-z_][A-Za-z0-9_]*))?\s*(?:=.*)?$");
        if (listMatch.Success)
        {
            var itemClass = ExtractShortClassName(listMatch.Groups[1].Value);
            var varName = listMatch.Groups[2].Success ? listMatch.Groups[2].Value : null;
            return (itemClass, varName, true);
        }

        // Match: ClassName varName = new ClassName(...) or var varName = new ClassName(...)
        var assignNewMatch = Regex.Match(cleaned, @"(?:([A-Za-z_][A-Za-z0-9_.]*)\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*=\s*new(?:\s+([A-Za-z_][A-Za-z0-9_.]*))?\s*(?:\(\s*\))?$");
        if (assignNewMatch.Success)
        {
            var leftType = assignNewMatch.Groups[1].Value;
            var vName = assignNewMatch.Groups[2].Value;
            var rightType = assignNewMatch.Groups[3].Value;
            var chosenType = !string.IsNullOrWhiteSpace(rightType)
                ? rightType
                : (!string.IsNullOrWhiteSpace(leftType) && leftType != "var" ? leftType : vName);
            return (ExtractShortClassName(chosenType), vName, false);
        }

        // Match: new ClassName(...) or new()
        var newMatch = Regex.Match(cleaned, @"^new(?:\s+([A-Za-z_][A-Za-z0-9_.]*))?\s*(?:\(\s*\))?$");
        if (newMatch.Success)
        {
            var typeName = newMatch.Groups[1].Success && !string.IsNullOrWhiteSpace(newMatch.Groups[1].Value)
                ? ExtractShortClassName(newMatch.Groups[1].Value)
                : "Item";
            return (typeName, null, false);
        }

        // Take last token or identifier before ':' or '('
        cleaned = cleaned.TrimEnd(':', '-', '=').Trim();
        var parenIdx = cleaned.IndexOf('(');
        if (parenIdx > 0)
            cleaned = cleaned[..parenIdx].Trim();

        var tokens = cleaned.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length >= 2 &&
            !tokens[^1].Contains('.') &&
            Regex.IsMatch(tokens[^2], @"^[A-Za-z_][A-Za-z0-9_.]*$") &&
            Regex.IsMatch(tokens[^1], @"^[A-Za-z_][A-Za-z0-9_]*$"))
        {
            return (ExtractShortClassName(tokens[^2]), tokens[^1], false);
        }

        var lastToken = tokens.LastOrDefault() ?? "Objeto";
        return (ExtractShortClassName(lastToken), null, false);
    }

    private static bool LooksLikeEntityCollectionBody(string body)
    {
        var trimmed = body.Trim();
        return trimmed.StartsWith('{') ||
               Regex.IsMatch(trimmed, @"^new(?:\s+[A-Za-z_][A-Za-z0-9_.]*)?\s*(?:\(\s*\))?\s*\{");
    }

    private static List<ParsedLogEntity> ParseCollectionItems(string body, string defaultItemClass)
    {
        var items = new List<ParsedLogEntity>();
        var pos = 0;
        while (pos < body.Length)
        {
            var open = FindNextUnquotedChar(body, '{', pos);
            if (open < 0) break;
            var close = FindMatchingCloseBrace(body, open);
            if (close < 0) break;

            var itemHeader = body[pos..open].Trim(' ', '\t', '\r', '\n', ',');
            var (itemClass, _, _) = ParseEntityHeader(itemHeader);
            if (itemClass is "Objeto" or "Item")
                itemClass = defaultItemClass;

            var props = ParsePropertiesFromBody(body[(open + 1)..close]);
            items.Add(new ParsedLogEntity(itemClass, null, props));
            pos = close + 1;
        }
        return items;
    }

    private static List<ParsedLogProperty> ParsePropertiesFromBody(string body)
    {
        var segments = SplitTopLevelSegments(body);
        var properties = new List<ParsedLogProperty>();

        foreach (var rawSegment in segments)
        {
            var segment = rawSegment.Trim();
            if (string.IsNullOrWhiteSpace(segment)) continue;

            if (TrySplitPropertyKeyValue(segment, out var key, out var rawValue))
            {
                properties.Add(new ParsedLogProperty(key, ParseValueToken(key, rawValue)));
            }
        }

        return properties;
    }

    private static List<ParsedLogEntity> ParseLinearKeyValueEntities(string text)
    {
        var entities = new List<ParsedLogEntity>();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        string? currentClass = null;
        var currentProps = new List<ParsedLogProperty>();
        var seenKeysInCurrent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void FlushCurrent()
        {
            if (currentProps.Count == 0) return;
            entities.Add(new ParsedLogEntity(currentClass ?? "Registro", null, currentProps.ToArray()));
            currentProps.Clear();
            seenKeysInCurrent.Clear();
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line))
            {
                FlushCurrent();
                currentClass = null;
                continue;
            }

            // Strip common log timestamp prefix e.g. "2026-11-19 14:00:00 [INF] "
            line = Regex.Replace(line, @"^(?:\[\d{4}-\d{2}-\d{2}[^\]]*\]|\d{4}-\d{2}-\d{2}[T\s]\d{2}:\d{2}:\d{2}(?:\.\d+)?)\s*(?:\[[A-Z]+\]|INFO|DEBUG|WARN|ERROR|INF|DBG)?\s*[:|-]?\s*", "").Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;

            // Check if the line starts with an entity header like "Usuario: Id = 1, Nome = Teste" or "[Usuario] Id = 1..."
            var bracketHeader = Regex.Match(line, @"^\[([A-Za-z_][A-Za-z0-9_.]*)\]\s*(.*)$");
            if (bracketHeader.Success)
            {
                var headerClass = ExtractShortClassName(bracketHeader.Groups[1].Value);
                var remainder = bracketHeader.Groups[2].Value.Trim();
                FlushCurrent();
                currentClass = headerClass;
                if (string.IsNullOrWhiteSpace(remainder))
                    continue;
                line = remainder;
            }
            else
            {
                var colonHeader = Regex.Match(line, @"^([A-Za-z_][A-Za-z0-9_.]*)\s*[:|-]\s*(.+)$");
                if (colonHeader.Success)
                {
                    var candidateHeader = colonHeader.Groups[1].Value;
                    var rhs = colonHeader.Groups[2].Value.Trim();
                    // It's an entity header if the RHS itself contains key=value or key:value pairs!
                    if (Regex.IsMatch(rhs, @"[A-Za-z_][A-Za-z0-9_]*\s*[=:]"))
                    {
                        FlushCurrent();
                        currentClass = ExtractShortClassName(candidateHeader);
                        line = rhs;
                    }
                }
            }

            // Check if the line is purely an entity header with no '=', ':' or '|'
            if (!line.Contains('=') && !line.Contains(':') && !line.Contains('|') &&
                Regex.IsMatch(line, @"^[A-Za-z_][A-Za-z0-9_.]*$"))
            {
                FlushCurrent();
                currentClass = ExtractShortClassName(line);
                continue;
            }

            var inlineSegments = SplitTopLevelSegments(line, allowNewlineSplit: false);
            var lineProps = new List<ParsedLogProperty>();
            foreach (var seg in inlineSegments)
            {
                if (TrySplitPropertyKeyValue(seg, out var k, out var v))
                    lineProps.Add(new ParsedLogProperty(k, ParseValueToken(k, v)));
            }

            if (lineProps.Count == 0) continue;

            // If this single line has multiple properties (e.g. "Id=1, Nome=A") and overlaps keys with currentProps, flush as separate entity!
            if (lineProps.Count > 1 && currentProps.Count > 0 && lineProps.Any(p => seenKeysInCurrent.Contains(p.Name)))
            {
                var prevClass = currentClass;
                FlushCurrent();
                currentClass = prevClass;
            }
            else if (lineProps.Count == 1 && seenKeysInCurrent.Contains(lineProps[0].Name))
            {
                var prevClass = currentClass;
                FlushCurrent();
                currentClass = prevClass;
            }

            foreach (var p in lineProps)
            {
                currentProps.Add(p);
                seenKeysInCurrent.Add(p.Name);
            }
        }

        FlushCurrent();
        return entities;
    }

    private static bool TrySplitPropertyKeyValue(string segment, out string key, out string rawValue)
    {
        key = "";
        rawValue = "";
        var trimmed = segment.Trim(' ', '\t', '\r', '\n', ',', ';');
        if (string.IsNullOrWhiteSpace(trimmed))
            return false;

        var sepIndex = -1;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var ch = trimmed[i];
            if (ch is '{' or '[' or '(' or '"')
                break;
            if (ch == '=')
            {
                sepIndex = i;
                break;
            }
            if (ch == ':' && sepIndex < 0)
            {
                sepIndex = i;
            }
        }

        if (sepIndex <= 0)
            return false;

        var rawKey = trimmed[..sepIndex].Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(rawKey))
            return false;

        key = rawKey;
        rawValue = trimmed[(sepIndex + 1)..].Trim();
        return true;
    }

    private static ParsedLogValue ParseValueToken(string propertyName, string rawValue)
    {
        var token = rawValue.Trim().TrimEnd(',', ';').Trim();

        // 1. Empty or explicit null
        if (string.IsNullOrEmpty(token) ||
            token.Equals("null", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("<null>", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("(null)", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("nil", StringComparison.OrdinalIgnoreCase))
        {
            return new ParsedLogValue(LogValueKind.Null);
        }

        // 2. DateTime.Parse("...") already formatted
        var dtMatch = DateTimeParseCallPattern.Match(token);
        if (dtMatch.Success)
        {
            var innerDate = dtMatch.Groups[1].Value;
            if (TryNormalizeDateString(innerDate, out var normDate))
                return new ParsedLogValue(LogValueKind.DateTime, normDate);
            return new ParsedLogValue(LogValueKind.DateTime, innerDate);
        }

        // 3. Nested collection or object in braces/brackets
        if (token.StartsWith('[') && token.EndsWith(']'))
        {
            var inner = token[1..^1].Trim();
            if (string.IsNullOrWhiteSpace(inner))
                return new ParsedLogValue(LogValueKind.EntityList, EntityList: [], ElementTypeName: Singularize(propertyName));

            if (inner.Contains('{'))
            {
                var fallbackItemType = CleanIdentifier(Singularize(propertyName), "Item");
                var items = ParseCollectionItems(inner, fallbackItemType);
                var resolvedItemType = items.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.ClassName) && x.ClassName is not ("Objeto" or "Item"))?.ClassName
                                       ?? fallbackItemType;
                return new ParsedLogValue(LogValueKind.EntityList, EntityList: items, ElementTypeName: resolvedItemType);
            }

            var scalarTokens = SplitTopLevelSegments(inner, allowNewlineSplit: false)
                .Select(s => ParseValueToken(propertyName, s))
                .ToArray();
            return new ParsedLogValue(LogValueKind.ScalarList, ScalarList: scalarTokens);
        }

        if (token.Contains('{') && token.EndsWith('}'))
        {
            var open = FindNextUnquotedChar(token, '{', 0);
            if (open >= 0)
            {
                var header = token[..open].Trim();
                var inner = token[(open + 1)..^1].Trim();
                var (nestedClass, _, isList) = ParseEntityHeader(header);
                if (nestedClass is "Objeto" or "Item")
                    nestedClass = CleanIdentifier(Singularize(propertyName), "Objeto");

                if (isList || LooksLikeEntityCollectionBody(inner))
                {
                    var items = ParseCollectionItems(inner, nestedClass);
                    return new ParsedLogValue(LogValueKind.EntityList, EntityList: items, ElementTypeName: nestedClass);
                }

                var nestedProps = ParsePropertiesFromBody(inner);
                return new ParsedLogValue(LogValueKind.Entity, Entity: new ParsedLogEntity(nestedClass, null, nestedProps));
            }
        }

        // 4. Quoted string literal
        var wasQuoted = false;
        if (token.Length >= 2 &&
            ((token.StartsWith('"') && token.EndsWith('"')) || (token.StartsWith('\'') && token.EndsWith('\''))))
        {
            wasQuoted = true;
            token = token[1..^1].Replace("\\\"", "\"");
        }

        // 5. Proxy / navigation property without inner data -> preserve as descriptive string
        if (ProxyPattern.IsMatch(token))
        {
            return new ParsedLogValue(LogValueKind.String, token);
        }

        // 6. Date / DateTime detection
        if (TryNormalizeDateString(token, out var formattedDateTime))
        {
            return new ParsedLogValue(LogValueKind.DateTime, formattedDateTime);
        }

        if (!wasQuoted)
        {
            // 7. Boolean detection
            if (token.Equals("true", StringComparison.OrdinalIgnoreCase))
                return new ParsedLogValue(LogValueKind.Boolean, "true");
            if (token.Equals("false", StringComparison.OrdinalIgnoreCase))
                return new ParsedLogValue(LogValueKind.Boolean, "false");

            // 8. Numeric detection (preserve leading-zero strings like CPF/CEP "01234" as strings!)
            if (IsNumericLiteral(token))
            {
                return new ParsedLogValue(LogValueKind.Number, NormalizeNumericLiteral(token));
            }
        }

        return new ParsedLogValue(LogValueKind.String, token);
    }

    private static bool TryNormalizeDateString(string candidate, out string formatted)
    {
        formatted = "";
        var trimmed = candidate.Trim();
        if (trimmed.Length < 10 || trimmed.Length > 40 || !IsoOrBrDatePattern.IsMatch(trimmed))
            return false;

        if (DateTimeOffset.TryParseExact(
                trimmed,
                DateFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal,
                out var parsed))
        {
            formatted = parsed.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);
            return true;
        }

        return false;
    }

    private static bool IsNumericLiteral(string token)
    {
        var raw = token.TrimEnd('m', 'M', 'd', 'D', 'f', 'F', 'L', 'l');
        if (string.IsNullOrWhiteSpace(raw)) return false;

        // Avoid turning codes with leading zeros (e.g. "00123") into numbers.
        var digits = raw.TrimStart('-', '+');
        if (digits.Length > 1 && digits.StartsWith('0') && digits[1] != '.' && digits[1] != ',')
            return false;

        return Regex.IsMatch(raw, @"^[+-]?\d+(?:\.\d+)?$");
    }

    private static string NormalizeNumericLiteral(string token) => token.Trim();

    #endregion

    #region Grouping & Helper Utilities

    /// <summary>
    /// Groups related entities by class while preserving the logical sequence of first appearance in the original log.
    /// Standalone entities remain independent C# blocks; explicit lists remain List&lt;T&gt; blocks.
    /// </summary>
    private static List<ParsedLogEntity> GroupRelatedEntities(IReadOnlyList<ParsedLogEntity> entities)
    {
        if (entities.Count <= 1)
            return entities.ToList();

        var output = new List<ParsedLogEntity>(entities.Count);
        var visited = new bool[entities.Count];

        for (var i = 0; i < entities.Count; i++)
        {
            if (visited[i]) continue;
            visited[i] = true;
            var current = entities[i];
            output.Add(current);

            if (current.IsListContainer)
                continue;

            for (var j = i + 1; j < entities.Count; j++)
            {
                if (visited[j] || entities[j].IsListContainer) continue;
                if (string.Equals(entities[j].ClassName, current.ClassName, StringComparison.OrdinalIgnoreCase))
                {
                    visited[j] = true;
                    output.Add(entities[j]);
                }
            }
        }

        return output;
    }

    private static List<string> SplitTopLevelSegments(string text, bool allowNewlineSplit = true)
    {
        var results = new List<string>();
        var depthBrace = 0;
        var depthBracket = 0;
        var depthParen = 0;
        var inQuotes = false;
        var quoteChar = '\0';
        var start = 0;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '\\' && i + 1 < text.Length)
                {
                    i++;
                    continue;
                }
                if (ch == quoteChar)
                    inQuotes = false;
                continue;
            }

            if (ch is '"' or '\'')
            {
                inQuotes = true;
                quoteChar = ch;
                continue;
            }

            switch (ch)
            {
                case '{': depthBrace++; break;
                case '}': if (depthBrace > 0) depthBrace--; break;
                case '[': depthBracket++; break;
                case ']': if (depthBracket > 0) depthBracket--; break;
                case '(': depthParen++; break;
                case ')': if (depthParen > 0) depthParen--; break;
            }

            if (depthBrace == 0 && depthBracket == 0 && depthParen == 0)
            {
                var isDelimiter = ch is ',' or ';' or '|' || (allowNewlineSplit && ch == '\n');
                if (isDelimiter)
                {
                    var slice = text[start..i].Trim();
                    if (!string.IsNullOrWhiteSpace(slice))
                        results.Add(slice);
                    start = i + 1;
                }
            }
        }

        if (start < text.Length)
        {
            var tail = text[start..].Trim();
            if (!string.IsNullOrWhiteSpace(tail))
                results.Add(tail);
        }

        return results;
    }

    private static int FindNextUnquotedChar(string text, char target, int startIndex)
    {
        var inQuotes = false;
        var quoteChar = '\0';
        for (var i = startIndex; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '\\' && i + 1 < text.Length) { i++; continue; }
                if (ch == quoteChar) inQuotes = false;
                continue;
            }
            if (ch is '"' or '\'')
            {
                inQuotes = true;
                quoteChar = ch;
                continue;
            }
            if (ch == target)
                return i;
        }
        return -1;
    }

    private static int FindEnclosingBracketBeforeBrace(string text, int startIndex, int openBraceIndex)
    {
        var inQuotes = false;
        var quoteChar = '\0';
        var openBracket = -1;
        var bracketDepth = 0;

        for (var i = startIndex; i < openBraceIndex; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '\\' && i + 1 < openBraceIndex) { i++; continue; }
                if (ch == quoteChar) inQuotes = false;
                continue;
            }
            if (ch is '"' or '\'')
            {
                inQuotes = true;
                quoteChar = ch;
                continue;
            }
            if (ch == '[')
            {
                if (bracketDepth == 0)
                    openBracket = i;
                bracketDepth++;
            }
            else if (ch == ']')
            {
                if (bracketDepth > 0)
                {
                    bracketDepth--;
                    if (bracketDepth == 0)
                        openBracket = -1;
                }
            }
        }

        return bracketDepth > 0 ? openBracket : -1;
    }

    private static int FindMatchingCloseBracket(string text, int openBracketIndex)
    {
        var depth = 0;
        var inQuotes = false;
        var quoteChar = '\0';
        for (var i = openBracketIndex; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '\\' && i + 1 < text.Length) { i++; continue; }
                if (ch == quoteChar) inQuotes = false;
                continue;
            }
            if (ch is '"' or '\'')
            {
                inQuotes = true;
                quoteChar = ch;
                continue;
            }
            if (ch == '[') depth++;
            else if (ch == ']')
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    private static int FindMatchingCloseBrace(string text, int openBraceIndex)
    {
        var depth = 0;
        var inQuotes = false;
        var quoteChar = '\0';
        for (var i = openBraceIndex; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '\\' && i + 1 < text.Length) { i++; continue; }
                if (ch == quoteChar) inQuotes = false;
                continue;
            }
            if (ch is '"' or '\'')
            {
                inQuotes = true;
                quoteChar = ch;
                continue;
            }
            if (ch == '{') depth++;
            else if (ch == '}')
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    private static string ExtractShortClassName(string rawTypeName)
    {
        if (string.IsNullOrWhiteSpace(rawTypeName))
            return "Objeto";

        var cleaned = rawTypeName.Trim();

        // Strip EF DynamicProxies hash suffix e.g. "System.Data.Entity.DynamicProxies.Usuario_5F3A1B2C..." -> "Usuario"
        if (cleaned.StartsWith("System.Data.Entity.DynamicProxies.", StringComparison.Ordinal))
        {
            cleaned = cleaned["System.Data.Entity.DynamicProxies.".Length..];
            var underscoreIdx = cleaned.LastIndexOf('_');
            if (underscoreIdx > 0 && cleaned[(underscoreIdx + 1)..].Length >= 6)
                cleaned = cleaned[..underscoreIdx];
        }
        else if (cleaned.StartsWith("Castle.Proxies.", StringComparison.Ordinal))
        {
            cleaned = cleaned["Castle.Proxies.".Length..];
            if (cleaned.EndsWith("Proxy", StringComparison.Ordinal) && cleaned.Length > 5)
                cleaned = cleaned[..^5];
        }

        var lastDot = cleaned.LastIndexOf('.');
        if (lastDot >= 0 && lastDot < cleaned.Length - 1)
            cleaned = cleaned[(lastDot + 1)..];

        return CleanIdentifier(cleaned, "Objeto");
    }

    private static string CleanIdentifier(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        var sb = new StringBuilder();
        foreach (var ch in raw.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch == '_')
                sb.Append(ch);
        }

        if (sb.Length == 0)
            return fallback;
        if (char.IsDigit(sb[0]))
            sb.Insert(0, '_');

        return sb.ToString();
    }

    private static string ToCamelCase(string identifier)
    {
        var clean = CleanIdentifier(identifier, "objeto");
        if (clean.Length == 1)
            return clean.ToLowerInvariant();
        var camel = char.ToLowerInvariant(clean[0]) + clean[1..];
        return IsCSharpKeyword(camel) ? "@" + camel : camel;
    }

    private static bool IsCSharpKeyword(string word) => word is
        "class" or "struct" or "record" or "event" or "object" or "string" or "int" or "long" or
        "double" or "decimal" or "bool" or "null" or "true" or "false" or "new" or "base" or
        "this" or "return" or "default" or "params" or "ref" or "out" or "in" or "is" or "as";

    private static string NextUniqueVariableName(string baseName, Dictionary<string, int> counts)
    {
        if (!counts.TryGetValue(baseName, out var count))
        {
            counts[baseName] = 1;
            return baseName;
        }
        count++;
        counts[baseName] = count;
        return $"{baseName}{count}";
    }

    private static string Pluralize(string name)
    {
        var clean = CleanIdentifier(name, "Itens");
        if (clean.EndsWith("s", StringComparison.OrdinalIgnoreCase))
            return clean;
        if (clean.Length > 2 && clean.EndsWith("m", StringComparison.OrdinalIgnoreCase))
            return clean[..^1] + "ns";
        return clean + "s";
    }

    private static string Singularize(string name)
    {
        var clean = CleanIdentifier(name, "Item");
        if (clean.Length > 3 && clean.EndsWith("oes", StringComparison.OrdinalIgnoreCase))
            return clean[..^3] + "ao";
        if (clean.Length > 2 && clean.EndsWith("ns", StringComparison.OrdinalIgnoreCase))
            return clean[..^2] + "m";
        if (clean.Length > 2 && clean.EndsWith("is", StringComparison.OrdinalIgnoreCase))
            return clean[..^2] + "il";
        if (clean.Length > 2 && clean.EndsWith("s", StringComparison.OrdinalIgnoreCase))
            return clean[..^1];
        return clean;
    }

    private static string InferScalarListType(IReadOnlyList<ParsedLogValue> values)
    {
        if (values.Count == 0) return "object";
        var kinds = values.Where(v => v.Kind != LogValueKind.Null).Select(v => v.Kind).Distinct().ToArray();
        if (kinds.Length != 1) return "object";
        return kinds[0] switch
        {
            LogValueKind.Number => values.All(v => long.TryParse(v.RawScalar, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) ? "int" : "decimal",
            LogValueKind.Boolean => "bool",
            LogValueKind.DateTime => "DateTime",
            LogValueKind.String => "string",
            _ => "object"
        };
    }

    private static string EscapeCSharpString(string value) =>
        value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n")
            .Replace("\t", "\\t");

    #endregion
}
