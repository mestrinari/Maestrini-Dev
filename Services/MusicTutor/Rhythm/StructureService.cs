using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed record StructuralSection(double StartSeconds, double EndSeconds, string? Group = null);

internal sealed record StructureEstimate(int SchemaVersion, string Engine, double DurationSeconds, double[] Boundaries)
{
    private const double MinimumSectionSeconds = 2;
    private const int DescriptorSize = 24;
    private const double MaximumGroupDistance = 0.45;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public double[][]? Descriptors { get; init; }

    internal static StructureEstimate Parse(string json)
    {
        var result = JsonSerializer.Deserialize<StructureEstimate>(json, JsonOptions);
        if (result is null || result.SchemaVersion is not (1 or 2) || result.Engine != "msaf-foote"
            || !double.IsFinite(result.DurationSeconds) || result.DurationSeconds <= 0 || result.Boundaries is null)
            throw new InvalidDataException("Resultado de estrutura inválido.");

        var previous = 0d;
        foreach (var boundary in result.Boundaries)
        {
            if (!double.IsFinite(boundary) || boundary <= previous || boundary >= result.DurationSeconds)
                throw new InvalidDataException("Fronteiras estruturais fora de ordem ou da duração do áudio.");
            previous = boundary;
        }

        if (result.SchemaVersion == 2 && (result.Descriptors is null
            || result.Descriptors.Length != (result.Boundaries.Length == 0 ? 0 : result.Boundaries.Length + 1)
            || result.Descriptors.Any(values => values?.Length != DescriptorSize
                || values.Any(value => !double.IsFinite(value) || Math.Abs(value) > 1000))))
            throw new InvalidDataException("Descritores de seção inválidos ou incompatíveis com as fronteiras.");

        return result;
    }

    internal IReadOnlyList<StructuralSection> GetSections()
    {
        var sections = new List<StructuralSection>();
        var edges = new double[Boundaries.Length + 2];
        Boundaries.CopyTo(edges, 1);
        edges[^1] = DurationSeconds;
        var groups = new List<List<double[]>>();
        var first = 0;
        for (var next = 1; next < edges.Length; next++)
        {
            var end = edges[next];
            if (next < edges.Length - 1 && (end - edges[first] < MinimumSectionSeconds
                || DurationSeconds - end < MinimumSectionSeconds))
                continue;

            var label = SchemaVersion == 2 && Descriptors is { Length: > 0 }
                ? GetGroupLabel(groups, CombinedDescriptor(Descriptors, edges, first, next))
                : null;
            sections.Add(new StructuralSection(edges[first], end, label));
            first = next;
        }

        return sections;
    }

    private static double[] CombinedDescriptor(double[][] descriptors, double[] edges, int start, int end)
    {
        var combined = new double[DescriptorSize];
        for (var section = start; section < end; section++)
        {
            var weight = (edges[section + 1] - edges[section]) / (edges[end] - edges[start]);
            for (var column = 0; column < combined.Length; column++)
                combined[column] += descriptors[section][column] * weight;
        }
        return combined;
    }

    private static string GetGroupLabel(List<List<double[]>> groups, double[] descriptor)
    {
        // Compare with every member so an intermediate section cannot link two dissimilar ones.
        var index = groups.FindIndex(group => group.All(member => Distance(member, descriptor) <= MaximumGroupDistance));
        if (index < 0)
        {
            index = groups.Count;
            groups.Add([]);
        }
        groups[index].Add(descriptor);

        var label = "";
        for (var groupNumber = index + 1; groupNumber > 0; groupNumber = (groupNumber - 1) / 26)
            label = (char)('A' + (groupNumber - 1) % 26) + label;
        return label;
    }

    private static double Distance(double[] left, double[] right)
    {
        var sum = 0d;
        for (var i = 0; i < left.Length; i++)
        {
            var difference = left[i] - right[i];
            sum += difference * difference;
        }
        return Math.Sqrt(sum / left.Length);
    }
}

internal sealed class StructureService(StageArtifactStore store)
{
    private readonly CachedAudioWorker _worker = new(store, "segment_structure.py", "msaf-foote",
        "análise estrutural com MSAF", TimeSpan.FromMinutes(3));

    internal Task<(StructureEstimate Estimate, bool Cached)> AnalyzeAsync(StageArtifact audio, CancellationToken token) =>
        AnalyzeAsync(audio, null, token);

    internal async Task<(StructureEstimate Estimate, bool Cached)> AnalyzeAsync(
        StageArtifact audio, StructureParameters? parameters, CancellationToken token)
    {
        var artifact = await _worker.AnalyzeAsync(audio, json => StructureEstimate.Parse(json),
            parameters is { IsDefault: false } ? parameters.ToCanonicalJson() : null, token).ConfigureAwait(false);
        var json = await File.ReadAllTextAsync(artifact.Path, token).ConfigureAwait(false);
        return (StructureEstimate.Parse(json), artifact.CacheHit);
    }
}
