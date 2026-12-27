using System.Xml.Linq;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class MusicXmlRhythmChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var notes = new TranscriptionResult("basic_pitch", 12,
        [
            new(0, 0.5, 60, "C4", 0.8),
            new(1.25, 2.25, 64, "E4", 0.8),
            new(1.75, 2, 67, "G4", 0.8)
        ]);
        var rhythm = new RhythmAnalysis(2, 3, [],
            [new(0, 1.5, 120, 120, 1, 4, TempoTrend.Stable),
             new(1.5, 3, 100, 100, 3, 8, TempoTrend.AbruptChange)],
            [new(0, 1.5, 3, 4, 0.75), new(1.5, 2.7, 6, 8, 0.75), new(2.7, 3, null, null, 0)]);
        var harmony = new HarmonicSummary("C major", 1, "btc", [new("C", "I", 1.5, 2.25)]);
        var doc = XDocument.Parse(MusicXmlExporter.ExportWithRhythm(notes, "Violão", harmony, rhythm));
        var measures = doc.Descendants("measure").ToArray();
        var meters = doc.Descendants("time").Select(time => $"{(int?)time.Element("beats")}/{(int?)time.Element("beat-type")}");
        check(meters.SequenceEqual(["3/4", "6/8"]), "MusicXML records meter changes without reverting on an unknown tail");
        check(doc.Descendants("sound").Select(sound => (double)sound.Attribute("tempo")!).SequenceEqual([120, 150]),
            "A dotted-quarter pulse at 100 BPM becomes 150 quarter notes per minute in MusicXML");
        check(measures.All(measure => measure.Elements("note").Where(note => note.Element("chord") is null)
            .Sum(note => (int)note.Element("duration")!) == 12), "Each 3/4 or 6/8 measure has the correct duration");
        var eBefore = measures[0].Elements("note").Last();
        var eAfter = measures[1].Elements("note").First();
        check((string?)eBefore.Element("pitch")?.Element("step") == "E"
            && (string?)eBefore.Element("tie")?.Attribute("type") == "start"
            && (string?)eAfter.Element("pitch")?.Element("step") == "E"
            && (string?)eAfter.Element("tie")?.Attribute("type") == "stop",
            "A note crossing the change of meter is tied across the barline");
        check(measures[1].Element("harmony") is not null && measures[1].Descendants("chord").Any(),
            "Harmony and overlapping notes remain present after the meter change");

        var ramp = rhythm with
        {
            Tempo = [new(0, 2, 120, 144, 1, 4, TempoTrend.Accelerando)],
            Meter = [new(0, 0.75, 3, 4, 0.75), new(0.75, 3, 4, 4, 0.75)]
        };
        var rampXml = XDocument.Parse(MusicXmlExporter.ExportWithRhythm(notes, "Violão", null, ramp));
        check((string?)rampXml.Descendants("measure").First().Attribute("implicit") == "yes",
            "A meter change within a measure creates a shorter transition measure");
        check(rampXml.Descendants("sound").Select(sound => (int)sound.Attribute("tempo")!).SequenceEqual([120, 132, 144])
            && rampXml.Descendants("offset").All(offset => (int)offset > 0),
            "Tempo ramps generate increasing metronome marks with valid measure offsets");

        var unknown = new RhythmAnalysis(2, 3, [], [new(0, 3, 114, 114, null, null, TempoTrend.Stable)], [new(0, 3, null, null, 0)]);
        var legacy = MusicXmlExporter.ExportToString(notes, "Violão");
        check(MusicXmlExporter.ExportWithRhythm(notes, "Violão", null, null) == legacy
            && MusicXmlExporter.ExportWithRhythm(notes, "Violão", null, unknown) == legacy,
            "Absent or indeterminate rhythm keeps the existing MusicXML export");
    }
}
