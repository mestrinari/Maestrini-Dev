using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Services.MusicTutor;

internal static class MusicTranscriptionJsonExporter
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    internal static void Export(string path, MusicAnalysisResult analysis, RhythmAnalysis? rhythm = null)
    {
        if (analysis.Transcription is null)
            throw new InvalidOperationException("Não há transcrição para exportar.");

        var report = new MusicAnalysisResult(analysis.SchemaVersion, analysis.SampleRate,
            analysis.DurationSeconds, null, null, analysis.Warnings, analysis.Transcription);
        var json = JsonSerializer.SerializeToNode(report, Options)!.AsObject();
        if (rhythm is not null)
            json["rhythm"] = JsonNode.Parse(rhythm.Serialize());
        File.WriteAllText(path, json.ToJsonString(Options));
    }
}
