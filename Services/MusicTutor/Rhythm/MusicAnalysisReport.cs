using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed record MusicAnalysisReport(
    int SchemaVersion, string AudioFile, [property: JsonPropertyName("beatSource")] string? BeatInput, RhythmAnalysis? Rhythm,
    MusicAnalysisReport.SectionMap? Structure, AudioLoudness? Loudness)
{
    internal sealed record SectionMap(string Engine, double DurationSeconds, IReadOnlyList<StructuralSection> Sections);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    internal static async Task ExportAsync(string destination, string audio, BeatSource beatSource, RhythmAnalysis? rhythm,
        StructureEstimate? structure, AudioLoudness? loudness, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (rhythm is null && structure is null && loudness is null)
            throw new InvalidOperationException("Nenhuma análise disponível para exportar.");

        destination = Path.GetFullPath(destination);
        if (!string.Equals(Path.GetExtension(destination), ".json", StringComparison.OrdinalIgnoreCase)
            || string.Equals(destination, Path.GetFullPath(audio),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new IOException("Escolha um arquivo JSON distinto do áudio original.");

        rhythm?.Validate();
        var report = new MusicAnalysisReport(1, Path.GetFileName(audio),
            rhythm is null ? null : beatSource == BeatSource.Hpss ? "hpss" : "direct", rhythm,
            structure is null ? null : new SectionMap(structure.Engine, structure.DurationSeconds, structure.GetSections()),
            loudness);
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".music-report-{Guid.NewGuid():N}.tmp");
        var ownsTemporary = false;
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous))
            {
                ownsTemporary = true;
                await JsonSerializer.SerializeAsync(output, report, JsonOptions, token).ConfigureAwait(false);
            }

            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
            ownsTemporary = false;
        }
        finally
        {
            if (ownsTemporary) File.Delete(temporary);
        }
    }
}
