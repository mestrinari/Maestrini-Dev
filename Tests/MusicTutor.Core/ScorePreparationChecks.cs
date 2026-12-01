using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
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

        var longScore = transcription with
        {
            Notes = Enumerable.Range(0, 37).Select(index => new TranscribedNote(2 * index, 2 * index + 0.25,
                60, "C4", 0.7)).ToArray()
        };
        var widePdf = Encoding.Latin1.GetString(SheetMusicPdfExporter.ExportConfigured(longScore, "Piano", null, null,
            new(TotalSystems: 5)));
        var measureLabels = Regex.Matches(widePdf, @"BT /F1 8 Tf ([0-9.]+) [0-9.]+ Td \(([0-9]+)\) Tj ET");
        check(measureLabels.Count == 37 && measureLabels.All(label =>
                double.Parse(label.Groups[1].Value, CultureInfo.InvariantCulture) <= 553),
            "All 37 measure labels stay inside the page when systems use up to eight measures");

        var pianoRange = transcription with { Notes = [.. transcription.Notes, new(0.4, 0.6, 67, "G4", 0.7)] };
        var arranged = MusicXmlExporter.ArrangePianoStaves(pianoRange);
        var twoStaves = XDocument.Parse(MusicXmlExporter.ExportWithRhythm(arranged, "Piano", null, null));
        check(arranged.Notes[0].Notation is { Staff: 2, Voice: 2 } && arranged.Notes[1].Notation?.Staff == 2
            && arranged.Notes[2].Notation is null && (int?)twoStaves.Descendants("staves").Single() == 2
            && twoStaves.Descendants("clef").Any(clef => (string?)clef.Element("sign") == "F"),
            "Automatic piano arrangement distributes high and low notes over two staves");
        var manual = arranged with { Notes = [arranged.Notes[0] with { Notation = new NoteNotation(Voice: 2, Staff: 2) }, .. arranged.Notes.Skip(1)] };
        check(ReferenceEquals(MusicXmlExporter.ArrangePianoStaves(manual), manual),
            "Automatic arrangement preserves a manually assigned piano voice");

        var withRestAndMixed = pianoRange with { Notes = [.. pianoRange.Notes, new(0.6, 0.8, -1, "Pausa", 0, IsRest: true)] };
        var mixedWithRest = MusicXmlExporter.ArrangePianoStaves(withRestAndMixed);
        check(mixedWithRest.Notes[0].Notation is { Staff: 2, Voice: 2 } && mixedWithRest.Notes[3].IsRest
            && mixedWithRest.Notes[3].Notation is null,
            "Automatic piano arrangement preserves two staves even when explicit rests exist");

        var bassStudy = transcription with { Notes = [new(0, 0.5, 43, "G2", 0.7), new(0.5, 1.0, 55, "G3", 0.7)] };
        var bassArranged = MusicXmlExporter.ArrangePianoStaves(bassStudy);
        var bassXml = MusicXmlExporter.ExportWithRhythm(bassArranged, "Piano", null, null);
        MusicXmlDraft.Validate(bassXml);
        var bassDoc = XDocument.Parse(bassXml);
        check((int?)bassDoc.Descendants("staves").Single() == 2
            && bassDoc.Descendants("note").Any(note => (int?)note.Element("staff") == 1 && note.Element("rest") is not null)
            && bassDoc.Descendants("note").Any(note => (int?)note.Element("staff") == 2 && note.Element("pitch") is not null),
            "Low piano passages place bass notes on staff 2 with valid rests on staff 1");
    }
}
