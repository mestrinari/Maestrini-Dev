using System.Text;
using System.Xml.Linq;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class ScoreTimingOverrideChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var notes = new TranscriptionResult("basic_pitch", 0, [new(0, 4, 60, "C4", 1)]);
        var detected = new RhythmAnalysis(2, 3, [new(0, true, null)],
            [new(0, 3, 100, 100, 3, 8, TempoTrend.Stable)], [new(0, 3, 6, 8, 0.75)]);

        var unchanged = ScoreTimingOverride.Parse(" ", "").Apply(detected, notes);
        check(ReferenceEquals(unchanged, detected)
            && ScoreTimingOverride.Parse("", "").Apply(null, notes) is null,
            "Blank override fields preserve auto timing and legacy fallback");

        var tempoOnly = ScoreTimingOverride.Parse(" 96 ", "").Apply(detected, notes)!;
        check(tempoOnly.Meter.SequenceEqual(detected.Meter) && tempoOnly.Tempo.Single().StartBpm == 96
            && tempoOnly.Tempo[0].PulseNumerator == 1 && tempoOnly.Tempo[0].PulseDenominator == 4,
            "A manual quarter-note BPM preserves the inferred meter");

        var meterOnly = ScoreTimingOverride.Parse("", " 5 / 4 ").Apply(detected, notes)!;
        check(meterOnly.Tempo.SequenceEqual(detected.Tempo) && meterOnly.Meter.Single().Numerator == 5
            && new ScoreTimeline(meterOnly).Tempos[0].QuarterBpm == 150,
            "A manual meter preserves the tempo and the analyzed compound pulse unit");

        var manual = ScoreTimingOverride.Parse("90", "3/4").Apply(null, notes)!;
        var xml = XDocument.Parse(MusicXmlExporter.ExportWithRhythm(notes, "guitar", null, manual));
        var pdf = Encoding.ASCII.GetString(SheetMusicPdfExporter.ExportWithRhythm(notes, "guitar", null, manual));
        check(manual.DurationSeconds == 4 && (int?)xml.Descendants("beats").FirstOrDefault() == 3
            && (int?)xml.Descendants("sound").FirstOrDefault()?.Attribute("tempo") == 90 && pdf.Contains("(90 BPM)"),
            "Manual timing works without analysis and is reflected in MusicXML and PDF");

        foreach (var (bpm, meter) in new[] { ("29", ""), ("281", ""), ("96,5", ""), ("", "6/3"), ("", "0/4"), ("", "33/8"), ("", "3/4/4") })
        {
            try
            {
                ScoreTimingOverride.Parse(bpm, meter);
                throw new InvalidOperationException($"Invalid override accepted: '{bpm}', '{meter}'.");
            }
            catch (FormatException) { }
        }
        check(true, "Invalid tempo or meter overrides are rejected before export");
    }
}
