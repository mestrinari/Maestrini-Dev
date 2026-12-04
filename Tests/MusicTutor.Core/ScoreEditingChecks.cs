using System.Text;
using System.Xml;
using System.Xml.Linq;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class ScoreEditingChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var input = new TranscriptionResult("piano_transcription", 10, [
            new(0, 0.5, 60, "C4", 0.8),
            new(0, 0.5, 43, "G2", 0.8),
            new(2, 2.5, 67, "G4", 0.8)
        ]);
        var rows = input.Notes.Select(note => new TranscriptionNoteEdit(note)).ToArray();
        rows[0].Figure = "colcheia";
        rows[0].Stem = "cima";
        rows[1].Voice = "2";
        rows[1].Staff = "2";
        rows[1].Stem = "down";
        rows[2].SystemNumber = "2";
        var edited = TranscriptionNoteEdit.Apply(input, rows, 3);
        var xml = MusicXmlExporter.ExportWithRhythm(edited, "Piano", null, null);
        MusicXmlDraft.Validate(xml);
        var score = XDocument.Parse(xml);
        var notes = score.Descendants("note").Where(note => note.Element("pitch") is not null).ToArray();
        check(notes.Any(note => (string?)note.Element("stem") == "up" && (string?)note.Element("type") == "eighth")
            && notes.Any(note => (int?)note.Element("voice") == 2 && (int?)note.Element("staff") == 2
                && (string?)note.Element("stem") == "down")
            && score.Descendants("backup").Any() && (int?)score.Descendants("staves").Single() == 2,
            "MusicXML writes note notation and independent voices on two staves");

        check(score.Descendants("measure").Skip(1).First().Element("print")?.Attribute("new-system")?.Value == "yes",
            "Starting a numbered system inserts a MusicXML measure break");
        var pdf = Encoding.Latin1.GetString(SheetMusicPdfExporter.ExportConfigured(edited, "Piano", null, null,
            new(SystemsOnPage: 1)));
        check(pdf.StartsWith("%PDF-", StringComparison.Ordinal) && pdf.Contains("/Count 2")
            && pdf.Contains("(F) Tj") && pdf.Contains("(G) Tj"),
            "PDF honors a manual system break and renders both staves");

        var rhythm = new RhythmAnalysis(2, 3, [new(0.25, true, null), new(1, false, null)],
            [new(0, 3, 90, 120, 1, 4, TempoTrend.Accelerando)], [new(0, 3, 4, 4, 1)]);
        var cropped = ScoreExcerpt.From(edited, null, rhythm, ScoreExcerpt.ParseStart("0,25"));
        check(cropped.Notes.Notes[0].StartSeconds == 0 && cropped.Notes.Notes[0].EndSeconds == 0.25
            && cropped.Notes.Notes[^1].StartSeconds == 1.75
            && cropped.Rhythm?.Tempo[0].StartBpm == 92.5 && cropped.Rhythm?.Beats[0].Seconds == 0,
            "PDF crop trims sustained notes and rebases tempo and beats without changing the source");
        var withPedals = edited with { Pedals = [new(0, 0.4), new(1.5, 2.6)], TotalPedals = 2 };
        var croppedPedals = ScoreExcerpt.From(withPedals, null, rhythm, ScoreExcerpt.ParseStart("0,5"));
        check(croppedPedals.Notes.Pedals is [{ StartSeconds: 1.0, EndSeconds: 2.1 }] && croppedPedals.Notes.TotalPedals == 1,
            "PDF crop trims and rebases sustain pedals");

        var bassOnlyAfterCrop = XDocument.Parse(MusicXmlExporter.ExportWithRhythm(croppedPedals.Notes, "Piano", null, null));
        check(bassOnlyAfterCrop.Descendants("staves").SingleOrDefault() is null or { Value: "1" }
            || (bassOnlyAfterCrop.Descendants("note").Any(n => (int?)n.Element("staff") == 1)
                && bassOnlyAfterCrop.Descendants("note").Any(n => (int?)n.Element("staff") == 2)),
            "Score excerpt produces consistent staves when only one staff remains");

        var manualStaff2Only = new TranscriptionResult("piano_transcription", 10, [
            new(0, 0.5, 43, "G2", 0.8, Notation: new NoteNotation(Voice: 2, Staff: 2))
        ]);
        var staff2OnlyXml = MusicXmlExporter.ExportWithRhythm(manualStaff2Only, "Piano", null, null);
        MusicXmlDraft.Validate(staff2OnlyXml);
        var staff2OnlyDoc = XDocument.Parse(staff2OnlyXml);
        check((int?)staff2OnlyDoc.Descendants("staves").Single() == 2
            && staff2OnlyDoc.Descendants("note").Any(n => (int?)n.Element("staff") == 1 && n.Element("rest") is not null),
            "Staff-2-only piano scores emit complete rests on staff 1");

        Reject<FormatException>(() => ScoreExcerpt.From(edited, null, rhythm, 3));
        Reject<FormatException>(() => ScoreExcerpt.ParseStart("NaN"));
        check(edited.Notes[^1].StartSeconds == 2, "Invalid PDF start is rejected without modifying the transcription");

        Reject<XmlException>(() => MusicXmlDraft.Validate("<score-partwise>"));
        Reject<XmlException>(() => MusicXmlDraft.Validate("<!DOCTYPE score-partwise [<!ENTITY x 'unsafe'>]><score-partwise/>"));
        Reject<FormatException>(() => MusicXmlDraft.Validate("<score-partwise/>"));
        check(true, "MusicXML editor validation rejects malformed, incomplete and DTD-bearing drafts");

        var rest = rows[0].Copy();
        rest.IsRest = true;
        rest.Voice = "2";
        rest.Figure = "mínima";
        var withRest = TranscriptionNoteEdit.Apply(input, [rows[0], rest], 3, 2);
        var restXml = XDocument.Parse(MusicXmlExporter.ExportWithRhythm(withRest, "Piano", null, null));
        check(restXml.Descendants("note").Any(element => element.Element("rest") is not null
            && (int?)element.Element("voice") == 2 && (string?)element.Element("type") == "half")
            && withRest.VoiceCount == 2,
            "An explicit rest is exported in its own voice with the configured figure");

        var restPdf = Encoding.Latin1.GetString(SheetMusicPdfExporter.ExportConfigured(withRest, "Piano", null, null, new()));
        check(restPdf.Contains(" 6 3 re f"), "PDF draws the configured half rest");

        var partialBeatMeasure = new TranscriptionResult("piano_transcription", 10, [
            new(1.0, 1.5, 60, "C4", 0.8),
            new(2.0, 2.5, 60, "C4", 0.8)
        ], Quantization: 16);
        var autoRestPdf = Encoding.Latin1.GetString(SheetMusicPdfExporter.ExportConfigured(partialBeatMeasure, "Piano", null, null, new()));
        check(autoRestPdf.Contains(" 6 3 re f"), "PDF draws automatic half rest for leading silence in a partial measure");

        Reject<FormatException>(() => TranscriptionNoteEdit.Apply(input, [rows[0], rest], 3, 1));
        rest.Voice = "1";
        Reject<FormatException>(() => TranscriptionNoteEdit.Apply(input, [rows[0], rest], 3, 2));
        Reject<FormatException>(() => TranscriptionNoteEdit.Apply(input, [rest, rest.Copy()], 3, 2));
        check(true, "Undeclared voices and overlapping rests in the same voice and staff are rejected");

        CheckFigureDurations(check);

        rows[1].Voice = "17";
        Reject<FormatException>(() => TranscriptionNoteEdit.Apply(input, rows, 3));
        rows[1].Voice = "2";
        rows[1].Staff = "3";
        Reject<FormatException>(() => TranscriptionNoteEdit.Apply(input, rows, 3));
        check(true, "Score editor rejects unsupported voices and staves");

        var crossedQuarter = new TranscriptionResult("piano_transcription", 1, [
            new(1.75, 2.25, 60, "C4", 0.8, Notation: new NoteNotation(Type: "quarter"))
        ], Quantization: 16);
        var crossedXml = XDocument.Parse(MusicXmlExporter.ExportWithRhythm(crossedQuarter, "Piano", null, null));
        var tiedNotes = crossedXml.Descendants("note").Where(n => n.Element("pitch") is not null).ToArray();
        check(tiedNotes.Length == 2 && tiedNotes.All(n => (string?)n.Element("type") == "eighth" && n.Element("tie") is not null),
            "Sliced notes across a barline emit slice figure types rather than the unsliced NoteNotation type");
    }

    private static void CheckFigureDurations(Action<bool, string> check)
    {
        var fixedTempo = new RhythmAnalysis(2, 8, [],
            [new(0, 8, 90, 90, 1, 4, TempoTrend.Stable)], []);
        var row = new TranscriptionNoteEdit(new(1, 1.25, 60, "C4", 0.8));
        var result = new TranscriptionResult("basic_pitch", 0, []);
        row.SelectFigure("quarter", () => MusicXmlExporter.CreateScoreTimeline(result, fixedTempo), 8);
        var notes = TranscriptionNoteEdit.Apply(result, [row], 8).Notes;
        check(notes[0].StartSeconds == 1 && Math.Abs(notes[0].EndSeconds - (1 + 60d / 90)) < 1e-10,
            "Quarter-note selection keeps the onset and uses the specified tempo");

        var variable = new RhythmAnalysis(2, 8, [], [
            new(0, 2, 120, 120, 1, 4, TempoTrend.Stable), new(2, 8, 60, 60, 1, 4, TempoTrend.Stable)], []);
        row.Start = "1,75";
        row.IsRest = true;
        row.SelectFigure("quarter", () => MusicXmlExporter.CreateScoreTimeline(result, variable), 8);
        check(row.End == "2.5" && row.Figure == "quarter", "A rest duration follows a tempo change inside its interval");
        row.SelectFigure("", () => throw new InvalidOperationException("Automatic duration must remain untouched."), 8);
        check(row.End == "2.5" && row.Figure == "", "Automatic figure selection preserves the manually set time");
        Reject<FormatException>(() => row.SelectFigure("whole", () => MusicXmlExporter.CreateScoreTimeline(result, variable), 3));
        check(row.End == "2.5" && row.Figure == "", "A figure beyond the audio end preserves the current figure and timing");

        row.Start = "0";
        row.IsRest = false;
        row.SelectFigure("64th", () => MusicXmlExporter.CreateScoreTimeline(result, null), 8);
        var shortFigure = TranscriptionNoteEdit.Apply(result, [row], 8);
        var xml = XDocument.Parse(MusicXmlExporter.ExportWithRhythm(shortFigure, "Piano", null, null));
        var pitched = xml.Descendants("note").Single(note => note.Element("pitch") is not null);
        check(row.End == "0.03125" && (int?)xml.Descendants("divisions").Single() == 16
            && (int?)pitched.Element("duration") == 1 && (string?)pitched.Element("type") == "64th",
            "The default tempo and MusicXML resolution preserve a selected sixty-fourth note");
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
