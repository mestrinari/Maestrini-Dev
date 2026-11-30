using System.IO;
using System.Text;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class AudacitySectionLabels
{
    internal static Task ExportAsync(string destination, string audio, IReadOnlyList<StructuralSection> sections,
        CancellationToken token)
    {
        if (sections.Count == 0)
            throw new InvalidOperationException("Nenhuma seção disponível para exportar.");

        return RhythmTextExport.WriteAsync(destination, audio, ".txt", async (output, cancellation) =>
        {
            await using var writer = new StreamWriter(output, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\n" };
            for (var index = 0; index < sections.Count; index++)
            {
                var section = sections[index];
                var group = section.Group is null ? "" : $" · grupo {section.Group}";
                var line = FormattableString.Invariant(
                    $"{section.StartSeconds:0.000000000}\t{section.EndSeconds:0.000000000}\tSeção {index + 1}{group}");
                await writer.WriteLineAsync(line.AsMemory(), cancellation).ConfigureAwait(false);
            }
        }, token);
    }
}
