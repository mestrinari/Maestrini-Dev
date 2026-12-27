using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using MaestriniDev.Services.MusicTutor;

internal static class TranscriptionEditingChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var original = new TranscriptionResult(TranscriptionResult.PianoEngine, 20,
            [new(0.1, 0.4, 60, "C4", 0.7087, 90)], [new(0, 0.5)], 1, 1, "midi_velocity_normalized");
        var row = new TranscriptionNoteEdit(original.Notes[0]) { Start = "0,25", End = "0.75", Midi = "61", Velocity = "100" };
        var added = new TranscriptionNoteEdit(new(0, 0.4, 48, "C3", 0.63, 80));
        var edited = TranscriptionNoteEdit.Apply(original, [row, added], 1);
        check(edited.Notes is [{ Midi: 48 }, { Midi: 61, Note: "C#4", StartSeconds: 0.25, EndSeconds: 0.75, Velocity: 100 }]
            && edited.Notes[1].Amplitude == 0.7874 && edited.Pedals == original.Pedals && edited.TotalNotes == 2
            && original.Notes[0].Midi == 60, "Edits sort notes and keep piano velocity, amplitude and pedal data consistent");
        check(TranscriptionNoteEdit.Apply(edited, [added], 1).TotalNotes == 1,
            "Removing rows updates the exported note count");

        row.End = "NaN";
        try
        {
            TranscriptionNoteEdit.Apply(original, [row], 1);
            throw new InvalidOperationException("Expected invalid timing to be rejected.");
        }
        catch (FormatException error)
        {
            check(error.Message.Contains("Linha 1") && original.Notes[0].EndSeconds == 0.4,
                "Invalid input identifies its row and preserves the analyzed result");
        }

        var output = Directory.CreateTempSubdirectory("panda-edit-check-");
        try
        {
            var jsonPath = Path.Combine(output.FullName, "transcricao.json");
            MusicTranscriptionJsonExporter.Export(jsonPath, new("1.0", 44100, 1, null, null, [], edited));
            using var json = JsonDocument.Parse(File.ReadAllText(jsonPath));
            var xml = XDocument.Parse(MusicXmlExporter.ExportWithRhythm(edited, "Piano", null, null));
            check(json.RootElement.GetProperty("transcription").GetProperty("notes")[1].GetProperty("midi").GetInt32() == 61
                && xml.Descendants("pitch").Any(pitch => (string?)pitch.Element("step") == "C"
                    && (int?)pitch.Element("alter") == 1 && (int?)pitch.Element("octave") == 4),
                "JSON and MusicXML include the manually edited note");
        }
        finally
        {
            output.Delete(recursive: true);
        }

        var harmony = new HarmonicSummary("C major", 1, "worker", [new("Am7", "vi", 0, 1)]);
        var options = new SheetMusicPdfExporter.Settings("Estudo (versão 2)", "Meu nome", "Piano solo", ShowChords: false);
        var pdf = Encoding.Latin1.GetString(SheetMusicPdfExporter.ExportConfigured(edited, "Piano", harmony, null, options));
        check(pdf.Contains(@"Estudo \(versao 2\)") && pdf.Contains("Piano solo | Meu nome")
            && pdf.Contains("Tonalidade: C major") && !pdf.Contains("Am7"),
            "Configured PDF renders a custom title and credits while hiding chord symbols");
        var withChords = Encoding.Latin1.GetString(SheetMusicPdfExporter.ExportConfigured(
            edited, "Piano", harmony, null, options with { ShowChords = true }));
        check(withChords.Contains("Am7"), "PDF keeps chord symbols when enabled");
    }
}
