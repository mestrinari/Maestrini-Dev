using System.Globalization;
using System.Text.Json;

namespace MaestriniDev.Services;

internal static class JsonResponseTree
{
    private const int PageSize = 100;

    public static IEnumerable<(string Label, JsonElement Value)[]> Pages(JsonElement container) =>
        Children(container).Chunk(PageSize);

    private static IEnumerable<(string Label, JsonElement Value)> Children(JsonElement container)
    {
        if (container.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in container.EnumerateObject())
                yield return (property.Name, property.Value);
        }
        else if (container.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in container.EnumerateArray())
                yield return ((index++).ToString(CultureInfo.InvariantCulture), item);
        }
    }
}
