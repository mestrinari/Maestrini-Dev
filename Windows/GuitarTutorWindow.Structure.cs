using System.Windows;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private async void Structure_Click(object sender, RoutedEventArgs e) =>
        await AnalyzeStructureAsync(AnalyzeLocalStructureAsync);

    private static async Task<(StructureEstimate Estimate, bool Cached)> AnalyzeLocalStructureAsync(
        string path, CancellationToken token)
    {
        var store = CreateRhythmStore();
        var audio = await new CanonicalAudioNormalizer(store).NormalizeAsync(path, token).ConfigureAwait(false);
        return await new StructureService(store).AnalyzeAsync(audio, token).ConfigureAwait(false);
    }

    internal Task AnalyzeStructureAsync(Func<string, CancellationToken, Task<(StructureEstimate Estimate, bool Cached)>> analyze) =>
        RunAudioInspectionAsync(analyze, "Detectando seções com MSAF…", "Análise de estrutura",
            text => StructureResultsBox.Text = text, (estimate, cached) =>
            {
                var sections = estimate.GetSections();
                var title = sections.Count == 1 ? "Sem divisões internas estimadas · MSAF (Foote)"
                    : $"{sections.Count} seções estimadas · MSAF (Foote)";
                if (cached) title += " · cache";
                return string.Join(Environment.NewLine, sections.Select((section, index) =>
                {
                    var group = section.Group is null ? "" : $" · grupo {section.Group}";
                    return $"Seção {index + 1}{group} · {section.StartSeconds:F2}s–{section.EndSeconds:F2}s";
                }).Prepend(title));
            });
}
