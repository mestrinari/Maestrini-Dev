using System.Text;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class PdfRhythmChecks
{
    internal static void Run(string root, Action<bool, string> check)
    {
        var notes = new TranscriptionResult("basic_pitch", 10,
            [new(0, 0.5, 60, "C4", 1), new(1.25, 2.5, 64, "E4", 1), new(1.75, 2.2, 67, "G4", 1)]);
        var rhythm = new RhythmAnalysis(2, 3, [],
            [new(0, 1.5, 120, 120, 1, 4, TempoTrend.Stable),
             new(1.5, 3, 100, 100, 3, 8, TempoTrend.AbruptChange)],
            [new(0, 1.5, 3, 4, 0.75), new(1.5, 3, 6, 8, 0.75)]);
        var destination = Path.Combine(root, "rhythmic-score.pdf");
        SheetMusicPdfExporter.ExportWithRhythm(destination, notes, "Violão", null, rhythm);
        var pdf = Encoding.ASCII.GetString(File.ReadAllBytes(destination));
        check(pdf.StartsWith("%PDF-1.4", StringComparison.Ordinal)
            && pdf.Contains("(120 BPM)") && pdf.Contains("(150 BPM)"),
            "PDF writes a valid header and shows quarter-note BPM for both sections");
        check(pdf.Contains("/F2 9 Tf 63.00 720.00 Td (3)") && pdf.Contains("/F2 9 Tf 63.00 709.00 Td (4)")
            && pdf.Contains("Td (6) Tj ET") && pdf.Contains("Td (8) Tj ET"),
            "PDF draws the initial 3/4 signature and the change to 6/8");
        check(pdf.Contains(" c S"), "PDF draws a tie for the note crossing the meter boundary");

        var ramp = rhythm with { Tempo = [new(0, 2.5, 120, 150, 1, 4, TempoTrend.Accelerando)] };
        var rampPdf = Encoding.ASCII.GetString(SheetMusicPdfExporter.ExportWithRhythm(notes, "Violão", null, ramp));
        check(rampPdf.Contains("120-130 BPM") && rampPdf.Contains("140-150 BPM"),
            "PDF summarizes multiple tempo marks within a measure");
        var legacy = SheetMusicPdfExporter.ExportToBytes(notes, "Violão");
        check(legacy.SequenceEqual(SheetMusicPdfExporter.ExportWithRhythm(notes, "Violão", null, null))
            && legacy.SequenceEqual(SheetMusicPdfExporter.ExportWithRhythm(notes, "Violão", null,
                new RhythmAnalysis(2, 3, [], [], [new(0, 3, null, null, 0)]))),
            "PDF keeps the legacy export when the rhythmic map supplies no timing");
    }
}
