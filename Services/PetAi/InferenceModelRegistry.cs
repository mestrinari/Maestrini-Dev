using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.PetAi;

internal sealed record AsrModelDefinition(string Id, string DisplayName, string Runtime,
    string? Repository = null, string? FileName = null, string? Variant = null);

internal sealed class InferenceModelRegistry
{
    internal static string CatalogPath => Path.Combine(AppContext.BaseDirectory, "Tools", "Asr", "model-catalog.json");
    internal static InferenceModelRegistry Load()
    {
        var path = Environment.GetEnvironmentVariable("MAESTRINI_ASR_CATALOG");
        if (path is not null && !Path.IsPathFullyQualified(path))
            throw new InvalidDataException("MAESTRINI_ASR_CATALOG deve apontar para um arquivo com caminho absoluto.");
        return Load(path ?? CatalogPath);
    }

    private sealed record Catalog(int SchemaVersion, AsrModelDefinition[] Models);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false, AllowDuplicateProperties = false, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly IReadOnlyList<AsrModelDefinition> _models;
    private InferenceModelRegistry(AsrModelDefinition[] models) => _models = Array.AsReadOnly(models);

    internal static InferenceModelRegistry Load(string path)
    {
        using var file = File.OpenRead(path);
        var bytes = new byte[64 * 1024 + 1];
        int count = file.ReadAtLeast(bytes, bytes.Length, false);
        if (count == bytes.Length)
            throw new InvalidDataException("O catálogo ASR excede 64 KiB.");
        Catalog? catalog;
        try { catalog = JsonSerializer.Deserialize<Catalog>(bytes.AsSpan(0, count), Options); }
        catch (JsonException error) { throw new InvalidDataException("Catálogo ASR inválido.", error); }
        if (catalog is not { SchemaVersion: 1, Models.Length: > 0 } ||
            catalog.Models.Any(model => model is null || !IsValid(model)) ||
            catalog.Models.Select(model => (model.Runtime, model.Id)).Distinct().Count() != catalog.Models.Length)
            throw new InvalidDataException("O catálogo ASR contém modelos inválidos, duplicados ou de um runtime incompatível.");
        return new(catalog.Models);
    }

    internal IEnumerable<AsrModelDefinition> ForRuntime(string runtime) => _models.Where(model => model.Runtime == runtime);

    internal AsrModelDefinition Resolve(string runtime, string id) =>
        ForRuntime(runtime).FirstOrDefault(model => model.Id == id)
        ?? throw new InvalidDataException($"Modelo '{id}' indisponível para o runtime {runtime} no catálogo ASR.");

    private static bool IsValid(AsrModelDefinition model) =>
        IsIdentifier(model.Id) && !string.IsNullOrWhiteSpace(model.DisplayName) && model.DisplayName.Length <= 96 &&
        model.Runtime switch
        {
            "faster-whisper" => model.Repository?.Split('/') is { Length: 2 } parts &&
                parts.All(IsIdentifier) && model.FileName is null && model.Variant is null,
            "whisper.net" => model.Repository is null && IsIdentifier(model.FileName) &&
                model.FileName!.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) && IsIdentifier(model.Variant),
            _ => false
        };

    private static bool IsIdentifier(string? value) => value is { Length: > 0 and <= 96 } &&
        char.IsAsciiLetterOrDigit(value[0]) && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    internal static string RequireOllamaTag(string? model)
    {
        if (string.IsNullOrWhiteSpace(model) || model.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            throw new InvalidOperationException("Informe o nome de um modelo instalado no Ollama, sem espaços.");
        return model;
    }

    // Legacy discovery hint. A tag alone is not evidence of a runtime capability.
    private static readonly string[] EmbeddingHints = ["embed", "bge-", "mxbai-", "all-minilm", "snowflake-arctic"];
    internal static bool IsEmbeddingTag(string name) =>
        EmbeddingHints.Any(hint => name.Contains(hint, StringComparison.OrdinalIgnoreCase));

    internal static IEnumerable<string> PiperVoices(string directory) =>
        Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.onnx").Where(path => File.Exists(path + ".json"))
                .Select(path => Path.GetFileNameWithoutExtension(path)).Order(StringComparer.CurrentCultureIgnoreCase)
            : [];
}
