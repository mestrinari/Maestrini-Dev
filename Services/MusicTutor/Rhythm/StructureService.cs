using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed record StructuralSection(double StartSeconds, double EndSeconds);

internal sealed record StructureEstimate(int SchemaVersion, string Engine, double DurationSeconds, double[] Boundaries)
{
    private const double MinimumSectionSeconds = 2;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static StructureEstimate Parse(string json)
    {
        var result = JsonSerializer.Deserialize<StructureEstimate>(json, JsonOptions);
        if (result is null || result.SchemaVersion != 1 || result.Engine != "msaf-foote"
            || !double.IsFinite(result.DurationSeconds) || result.DurationSeconds <= 0 || result.Boundaries is null)
            throw new InvalidDataException("Resultado de estrutura inválido.");

        var previous = 0d;
        foreach (var boundary in result.Boundaries)
        {
            if (!double.IsFinite(boundary) || boundary <= previous || boundary >= result.DurationSeconds)
                throw new InvalidDataException("Fronteiras estruturais fora de ordem ou da duração do áudio.");
            previous = boundary;
        }

        return result;
    }

    internal IReadOnlyList<StructuralSection> GetSections()
    {
        var sections = new List<StructuralSection>();
        var start = 0d;
        foreach (var boundary in Boundaries)
        {
            if (boundary - start < MinimumSectionSeconds || DurationSeconds - boundary < MinimumSectionSeconds)
                continue;
            sections.Add(new StructuralSection(start, boundary));
            start = boundary;
        }
        sections.Add(new StructuralSection(start, DurationSeconds));
        return sections;
    }
}

internal sealed class StructureService(StageArtifactStore store)
{
    private readonly CachedAudioWorker _worker = new(store, "segment_structure.py", "msaf-foote",
        "análise estrutural com MSAF", TimeSpan.FromMinutes(3));

    internal async Task<(StructureEstimate Estimate, bool Cached)> AnalyzeAsync(StageArtifact audio, CancellationToken token)
    {
        var artifact = await _worker.AnalyzeAsync(audio, json => StructureEstimate.Parse(json), token).ConfigureAwait(false);
        var json = await File.ReadAllTextAsync(artifact.Path, token).ConfigureAwait(false);
        return (StructureEstimate.Parse(json), artifact.CacheHit);
    }
}
