using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Services.MusicTutor;

/// <summary>
/// Exporta a transcrição polifônica (Basic Pitch) em MusicXML 3.1 (.xml) compatível com MuseScore, Guitar Pro e Finale.
/// </summary>
public static partial class MusicXmlExporter
{
    private const int DivisionsPerQuarter = ScoreTimeline.DivisionsPerQuarter; // 16th-note grid
    private const int MeasureTicks = 16;       // 4/4 = 16 sixteenth notes

    private static readonly (string Step, int Alter)[] PitchClasses =
    [
        ("C", 0), ("C", 1), ("D", 0), ("D", 1),
        ("E", 0), ("F", 0), ("F", 1), ("G", 0),
        ("G", 1), ("A", 0), ("A", 1), ("B", 0)
    ];

    public static void ExportToFile(
        string outputPath,
        TranscriptionResult transcription,
        string instrumentName = "Violão / Guitarra",
        HarmonicSummary? harmony = null,
        int tempoBpm = 120)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        var xml = ExportToString(transcription, instrumentName, harmony, tempoBpm);
        WriteScore(outputPath, xml);
    }

    private static void WriteScore(string outputPath, string xml)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(outputPath, xml, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public static string ExportToString(
        TranscriptionResult transcription,
        string instrumentName = "Violão / Guitarra",
        HarmonicSummary? harmony = null,
        int tempoBpm = 120)
    {
        ArgumentNullException.ThrowIfNull(transcription);
        if (tempoBpm is < 30 or > 280)
            throw new ArgumentOutOfRangeException(nameof(tempoBpm), "BPM deve estar entre 30 e 280.");

        var cleanInstrument = string.IsNullOrWhiteSpace(instrumentName) ? "Violão / Guitarra" : instrumentName.Trim();
        var secondsPerTick = 60.0 / tempoBpm / DivisionsPerQuarter;

        var groupedOnsets = transcription.Notes
            .Where(n => n.EndSeconds > n.StartSeconds && n.Midi is >= 0 and <= 127)
            .Select(n => (
                StartTick: Math.Max(0, (int)Math.Round(n.StartSeconds / secondsPerTick)),
                DurationTicks: Math.Clamp((int)Math.Round((n.EndSeconds - n.StartSeconds) / secondsPerTick), 1, MeasureTicks),
                Midi: n.Midi))
            .GroupBy(item => item.StartTick)
            .OrderBy(g => g.Key)
            .ToList();

        var isBass = cleanInstrument.Contains("bass", StringComparison.OrdinalIgnoreCase)
                  || cleanInstrument.Contains("baixo", StringComparison.OrdinalIgnoreCase);

        var measures = BuildMeasures(groupedOnsets, isBass, harmony, secondsPerTick);

        return SerializeScore(cleanInstrument, measures);
    }

    private static string SerializeScore(string cleanInstrument, List<XElement> measures)
    {
        var doc = new XDocument(
            new XDeclaration("1.0", "UTF-8", "no"),
            new XElement("score-partwise",
                new XAttribute("version", "3.1"),
                new XElement("work", new XElement("work-title", $"Maestrini Dev · {cleanInstrument}")),
                new XElement("part-list",
                    new XElement("score-part",
                        new XAttribute("id", "P1"),
                        new XElement("part-name", cleanInstrument))),
                new XElement("part",
                    new XAttribute("id", "P1"),
                    measures)));

        using var writer = new Utf8StringWriter();
        doc.Save(writer);
        return writer.ToString();
    }

    private static List<XElement> BuildMeasures(
        List<IGrouping<int, (int StartTick, int DurationTicks, int Midi)>> groupedOnsets,
        bool isBass,
        HarmonicSummary? harmony,
        double secondsPerTick)
    {
        var measures = new List<XElement>();
        var measureNumber = 1;
        var currentMeasure = CreateMeasure(measureNumber, isFirst: true, isBass);
        var measureTick = 0;
        var globalTick = 0;

        void AdvanceMeasure()
        {
            measures.Add(currentMeasure);
            measureNumber++;
            currentMeasure = CreateMeasure(measureNumber, isFirst: false, isBass);
            measureTick = 0;
        }

        void EmitRest(int ticks)
        {
            while (ticks > 0)
            {
                var chunk = Math.Min(ticks, MeasureTicks - measureTick);
                currentMeasure.Add(CreateRestElement(chunk));
                measureTick += chunk;
                globalTick += chunk;
                ticks -= chunk;
                if (measureTick >= MeasureTicks)
                    AdvanceMeasure();
            }
        }

        foreach (var onset in groupedOnsets)
        {
            if (onset.Key > globalTick)
                EmitRest(onset.Key - globalTick);

            if (measureTick >= MeasureTicks)
                AdvanceMeasure();

            var orderedNotes = onset.Select(x => x.Midi).Distinct().OrderBy(m => m).ToArray();
            var rawDuration = onset.Max(x => x.DurationTicks);
            var stepDuration = Math.Clamp(rawDuration, 1, MeasureTicks - measureTick);

            if (harmony is not null)
            {
                var onsetSeconds = globalTick * secondsPerTick;
                var chord = harmony.Chords.FirstOrDefault(c =>
                    Math.Abs(c.StartSeconds - onsetSeconds) <= secondsPerTick * 2.0);
                if (chord is not null)
                    currentMeasure.Add(CreateHarmonyElement(chord.Chord));
            }

            for (var i = 0; i < orderedNotes.Length; i++)
            {
                currentMeasure.Add(CreateNoteElement(orderedNotes[i], stepDuration, isChordTone: i > 0));
            }

            measureTick += stepDuration;
            globalTick += stepDuration;
            if (measureTick >= MeasureTicks)
                AdvanceMeasure();
        }

        if (measureTick > 0 || measures.Count == 0)
        {
            if (measureTick < MeasureTicks)
                currentMeasure.Add(CreateRestElement(MeasureTicks - measureTick));
            measures.Add(currentMeasure);
        }

        return measures;
    }

    private static XElement CreateMeasure(int number, bool isFirst, bool isBass)
    {
        var measure = new XElement("measure", new XAttribute("number", number.ToString(CultureInfo.InvariantCulture)));
        if (isFirst)
        {
            measure.Add(new XElement("attributes",
                new XElement("divisions", DivisionsPerQuarter),
                new XElement("key", new XElement("fifths", 0)),
                new XElement("time",
                    new XElement("beats", 4),
                    new XElement("beat-type", 4)),
                new XElement("clef",
                    new XElement("sign", isBass ? "F" : "G"),
                    new XElement("line", isBass ? 4 : 2))));
        }
        return measure;
    }

    private static XElement CreateNoteElement(int midi, int durationTicks, bool isChordTone)
    {
        var (step, alter) = PitchClasses[midi % 12];
        var octave = (midi / 12) - 1;

        var pitch = new XElement("pitch",
            new XElement("step", step));
        if (alter != 0)
            pitch.Add(new XElement("alter", alter));
        pitch.Add(new XElement("octave", octave));

        var note = new XElement("note");
        if (isChordTone)
            note.Add(new XElement("chord"));
        note.Add(pitch);
        note.Add(new XElement("duration", durationTicks));
        note.Add(new XElement("type", DurationToNoteType(durationTicks)));
        return note;
    }

    private static XElement CreateRestElement(int durationTicks) =>
        new("note",
            new XElement("rest"),
            new XElement("duration", durationTicks),
            new XElement("type", DurationToNoteType(durationTicks)));

    private static XElement CreateHarmonyElement(string chordSymbol)
    {
        var rootStep = chordSymbol.Length > 0 && char.IsLetter(chordSymbol[0])
            ? char.ToUpperInvariant(chordSymbol[0]).ToString()
            : "C";
        var alter = chordSymbol.Length > 1 ? chordSymbol[1] switch { '#' => 1, 'b' => -1, _ => 0 } : 0;
        var isMinor = chordSymbol.Contains('m', StringComparison.Ordinal) &&
                      !chordSymbol.Contains("maj", StringComparison.OrdinalIgnoreCase);

        var root = new XElement("root", new XElement("root-step", rootStep));
        if (alter != 0)
            root.Add(new XElement("root-alter", alter));

        return new XElement("harmony",
            root,
            new XElement("kind", isMinor ? "minor" : "major"));
    }

    private static string DurationToNoteType(int ticks) => ticks switch
    {
        >= 16 => "whole",
        >= 8 => "half",
        >= 4 => "quarter",
        >= 2 => "eighth",
        _ => "16th"
    };

    private sealed class Utf8StringWriter : StringWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
    }
}

