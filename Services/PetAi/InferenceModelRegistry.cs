using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;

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

    internal static IEnumerable<string> PiperVoices(string directory)
    {
        if (!Directory.Exists(directory)) return [];
        var releases = Path.Combine(directory, PiperRelease.DirectoryName);
        var published = Directory.Exists(releases)
            ? Directory.EnumerateDirectories(releases).Select(Path.GetFileName).OfType<string>()
                .Where(name => PiperRelease.Find(directory, name) is not null)
            : [];
        return LegacyPiperVoices(directory).Concat(published).Order(StringComparer.CurrentCultureIgnoreCase);
    }

    internal static IEnumerable<string> LegacyPiperVoices(string directory) => Directory.Exists(directory)
        ? Directory.EnumerateFiles(directory, "*.onnx").Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .Where(name => !PiperRelease.IsReserved(name) && File.Exists(Path.Combine(directory, name + ".onnx.json")))
        : [];
}

internal sealed record PiperRelease(int SchemaVersion, string ModelId, string ModelVersion, string Status,
    string ModelSha256, string ConfigSha256, string BenchmarkSha256, string ApprovalSha256)
{
    internal const string DirectoryName = "versoes";
    internal const string Prefix = "pt_BR-panda-v-";
    private const int ShortHashLength = 16;
    private const int ReceiptLimit = 4096;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false, AllowDuplicateProperties = false, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static bool IsVersioned(string name) => name.StartsWith(Prefix, StringComparison.Ordinal) &&
        name.Length == Prefix.Length + ShortHashLength && name.AsSpan(Prefix.Length).ToString().All(IsHex);

    internal static bool IsReserved(string name) => name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("panda-candidato", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("panda-voz-", StringComparison.OrdinalIgnoreCase);

    internal static PiperRelease? Find(string regionDirectory, string name)
    {
        if (!IsVersioned(name)) return null;
        var directory = Path.Combine(regionDirectory, DirectoryName, name);
        try
        {
            using var file = File.OpenRead(Path.Combine(directory, "publicacao.json"));
            var bytes = new byte[ReceiptLimit + 1];
            var count = file.ReadAtLeast(bytes, bytes.Length, false);
            if (count == bytes.Length) return null;
            var release = JsonSerializer.Deserialize<PiperRelease>(bytes.AsSpan(0, count), Options);
            if (release is not { SchemaVersion: 1, Status: "aprovado" } || release.ModelId != name ||
                !release.ModelVersion.StartsWith("panda-voz-", StringComparison.Ordinal) ||
                !IsHash(release.ModelVersion["panda-voz-".Length..]) ||
                !release.ModelVersion.AsSpan("panda-voz-".Length, ShortHashLength).SequenceEqual(name.AsSpan(Prefix.Length)) ||
                !IsHash(release.ModelSha256) || !IsHash(release.ConfigSha256) ||
                !IsHash(release.BenchmarkSha256) || !IsHash(release.ApprovalSha256))
                return null;
            return HashEquals(Path.Combine(directory, "voice.onnx"), release.ModelSha256) &&
                   HashEquals(Path.Combine(directory, "voice.onnx.json"), release.ConfigSha256) ? release : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static bool IsHash(string value) => value.Length == 64 && value.All(IsHex);
    private static bool IsHex(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f';

    private static bool HashEquals(string path, string expected)
    {
        using var file = File.OpenRead(path);
        return file.Length > 0 && Convert.ToHexStringLower(SHA256.HashData(file)) == expected;
    }
}
