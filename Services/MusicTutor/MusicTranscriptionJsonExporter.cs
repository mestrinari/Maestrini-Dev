using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services.MusicTutor;

internal static class MusicTranscriptionJsonExporter
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    internal static void Export(string path, MusicAnalysisResult analysis)
    {
        if (analysis.Transcription is null)
            throw new InvalidOperationException("Não há transcrição para exportar.");

        var report = new MusicAnalysisResult(analysis.SchemaVersion, analysis.SampleRate,
            analysis.DurationSeconds, null, null, analysis.Warnings, analysis.Transcription);
        File.WriteAllText(path, JsonSerializer.Serialize(report, Options));
    }
}
