using System.Text;
using System.Xml.Linq;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class ScorePreparationChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var transcription = new TranscriptionResult("piano_transcription", 0, [
            new(0.12, 0.31, 60, "C4", 0.7, 89),
            new(0.126, 0.13, 64, "E4", 0.7, 89)
        ], [new(0.12, 0.31)]);
        var analysis = new MusicAnalysisResult("1.0", 44100, 3, null, null, [], transcription);
        var quantized = TranscriptionQuantizer.Apply(analysis, null, 16).Transcription!;
        check(quantized.Notes.All(note => note.StartSeconds == 0.125 && note.EndSeconds == 0.25)
            && quantized.Quantization == 16 && quantized.Pedals == transcription.Pedals
            && transcription.Notes[0].StartSeconds == 0.12, "Input quantization snaps both note endpoints, retains a minimum duration and preserves pedals");

        var gridAtExport = TranscriptionQuantizer.ApplyForScore(analysis, null, 8, false).Transcription!;
        check(gridAtExport.Quantization == 8 && gridAtExport.Notes[0].StartSeconds == 0
            && gridAtExport.Notes[0].EndSeconds == 0.25 && analysis.Transcription!.Notes[0].StartSeconds == 0.12,
            "Score export applies the newly selected grid without changing the editor result");
        check(ReferenceEquals(TranscriptionQuantizer.ApplyForScore(analysis, null, null, false), analysis),
            "Disabled export quantization preserves the edited timings");

        var restDraft = analysis with
        {
            Transcription = transcription with
            {
                Notes = [new(0.03, 0.07, 60, "C4", 0.7), new(0.08, 0.12, -1, "Pausa", 0, IsRest: true)]
            }
        };
        try
        {
            TranscriptionQuantizer.ApplyForScore(restDraft, null, 8, false);
            throw new InvalidOperationException("Expected overlapping quantized rest to be rejected.");
        }
        catch (FormatException error)
        {
            check(error.Message.Contains("sobrepõe"), "Export quantization reports a rest overlap created by a coarse grid");
        }

        var tempo = new RhythmAnalysis(2, 4, [], [
            new(0, 1, 120, 120, 1, 4, TempoTrend.Stable), new(1, 4, 60, 60, 1, 4, TempoTrend.Stable)], []);
        var acrossChange = analysis with
        {
            Transcription = transcription with { Notes = [new(0.78, 1.54, 60, "C4", 0.7)] }
        };
        var adjusted = TranscriptionQuantizer.Apply(acrossChange, tempo, 8).Transcription!.Notes[0];
        check(adjusted.StartSeconds == 0.75 && adjusted.EndSeconds == 1.5,
            "Quantization follows the musical beat grid across a tempo change");

        var shortAudio = analysis with
        {
            DurationSeconds = 0.2,
            Transcription = transcription with { Notes = [new(0.03, 0.18, 60, "C4", 0.7)] }
        };
        check(ReferenceEquals(TranscriptionQuantizer.Apply(shortAudio, null, 1), shortAudio),
            "A recording shorter than one selected grid step keeps its notes intact");

        var exportDirectory = Directory.CreateTempSubdirectory("panda-piano-rhythm-");
        try
        {
            var path = Path.Combine(exportDirectory.FullName, "transcricao.json");
            MusicTranscriptionJsonExporter.Export(path, acrossChange, tempo);
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            var exported = RhythmAnalysis.Parse(json.RootElement.GetProperty("rhythm").GetRawText());
            check(exported.Tempo.SequenceEqual(tempo.Tempo), "Piano JSON can carry the complete rhythm analysis beside the notes");
        }
        finally
        {
            exportDirectory.Delete(recursive: true);
        }

        check(ScoreSystemLayout.Build(10, [3], 8, 3).SequenceEqual([(0, 3), (3, 4), (7, 3)])
            && ScoreSystemLayout.Build(20, [], 8, 1).Count == 3
            && ScoreSystemLayout.Build(2, [], 8, 8).Count == 2,
            "The target layout balances measures and preserves manual breaks and practical limits");

        var score = transcription with { Notes = [new(0, 0.4, 60, "C4", 0.7), new(9, 9.45, 67, "G4", 0.7)] };
        var xml = XDocument.Parse(MusicXmlExporter.ExportConfigured(score, "Piano", null, null, 3, 8));
        var breaks = xml.Descendants("measure").Where(bar => bar.Element("print") is not null)
            .Select(bar => (int)bar.Attribute("number")!).ToArray();
        var pdf = Encoding.Latin1.GetString(SheetMusicPdfExporter.ExportConfigured(score, "Piano", null, null,
            new(SystemsOnPage: 1, TotalSystems: 3)));
        check(breaks.SequenceEqual([3, 5]) && pdf.Contains("/Count 3"),
            "PDF and MusicXML both honor the requested number of systems");
    }
}
