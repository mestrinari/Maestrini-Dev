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

    private static readonly (string Step, int Alter)[] FlatPitchClasses =
    [
        ("C", 0), ("D", -1), ("D", 0), ("E", -1),
        ("E", 0), ("F", 0), ("G", -1), ("G", 0),
        ("A", -1), ("A", 0), ("B", -1), ("B", 0)
    ];

    internal static int KeyFifthsFromEstimate(string? estimatedKey)
    {
        if (string.IsNullOrWhiteSpace(estimatedKey))
            return 0;

        var tokens = estimatedKey.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
            return 0;

        var tonic = tokens[0].Trim();
        if (tonic.Length >= 1)
            tonic = char.ToUpperInvariant(tonic[0]) + tonic[1..];
        var isMinor = tokens.Length > 1 && tokens[1].StartsWith("min", StringComparison.OrdinalIgnoreCase);

        if (!isMinor)
        {
            return tonic switch
            {
                "C" => 0,
                "G" => 1,
                "D" => 2,
                "A" => 3,
                "E" => 4,
                "B" => 5,
                "F#" => 6,
                "Gb" => -6,
                "F" => -1,
                "Bb" or "A#" => -2,
                "Eb" or "D#" => -3,
                "Ab" or "G#" => -4,
                "Db" or "C#" => -5,
                _ => 0
            };
        }

        return tonic switch
        {
            "A" => 0,
            "E" => 1,
            "B" => 2,
            "F#" => 3,
            "C#" => 4,
            "G#" => 5,
            "D#" => 6,
            "Eb" => -6,
            "D" => -1,
            "G" => -2,
            "C" => -3,
            "F" => -4,
            "Bb" or "A#" => -5,
            _ => 0
        };
    }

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

        var fifths = KeyFifthsFromEstimate(harmony?.EstimatedKey);
        var measures = BuildMeasures(groupedOnsets, isBass, harmony, secondsPerTick, fifths);
        AppendLegacyPedalDirections(measures, transcription.Pedals, secondsPerTick);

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
        double secondsPerTick,
        int fifths)
    {
        var preferFlats = fifths < 0;
        var measures = new List<XElement>();
        var measureNumber = 1;
        var currentMeasure = CreateMeasure(measureNumber, isFirst: true, isBass, fifths);
        var measureTick = 0;
        var globalTick = 0;

        void AdvanceMeasure()
        {
            measures.Add(currentMeasure);
            measureNumber++;
            currentMeasure = CreateMeasure(measureNumber, isFirst: false, isBass, fifths);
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
                currentMeasure.Add(CreateNoteElement(orderedNotes[i], stepDuration, isChordTone: i > 0, preferFlats: preferFlats));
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

    private static XElement CreateMeasure(int number, bool isFirst, bool isBass, int fifths = 0)
    {
        var measure = new XElement("measure", new XAttribute("number", number.ToString(CultureInfo.InvariantCulture)));
        if (isFirst)
        {
            measure.Add(new XElement("attributes",
                new XElement("divisions", DivisionsPerQuarter),
                new XElement("key", new XElement("fifths", fifths)),
                new XElement("time",
                    new XElement("beats", 4),
                    new XElement("beat-type", 4)),
                new XElement("clef",
                    new XElement("sign", isBass ? "F" : "G"),
                    new XElement("line", isBass ? 4 : 2))));
        }
        return measure;
    }

    private static XElement CreateNoteElement(int midi, int durationTicks, bool isChordTone, bool preferFlats = false)
    {
        var table = preferFlats ? FlatPitchClasses : PitchClasses;
        var (step, alter) = table[midi % 12];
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
        var trimmed = chordSymbol.Trim();
        var slashIndex = trimmed.IndexOf('/');
        var bassPart = slashIndex >= 0 ? trimmed[(slashIndex + 1)..].Trim() : null;
        var mainPart = slashIndex >= 0 ? trimmed[..slashIndex].Trim() : trimmed;

        var rootStep = mainPart.Length > 0 && char.IsLetter(mainPart[0])
            ? char.ToUpperInvariant(mainPart[0]).ToString()
            : "C";
        var alter = mainPart.Length > 1 ? mainPart[1] switch { '#' => 1, 'b' => -1, _ => 0 } : 0;
        var suffixIndex = mainPart.Length > 0 ? (alter != 0 ? 2 : 1) : 0;
        var suffix = suffixIndex <= mainPart.Length ? mainPart[suffixIndex..].Trim() : "";

        var (kindValue, kindText) = suffix.ToLowerInvariant() switch
        {
            "" => ("major", (string?)null),
            "m" or "min" => ("minor", (string?)null),
            "7" => ("dominant", "7"),
            "m7" or "min7" => ("minor-seventh", "m7"),
            "maj7" => ("major-seventh", "maj7"),
            "sus4" => ("suspended-fourth", "sus4"),
            "sus2" => ("suspended-second", "sus2"),
            "dim" => ("diminished", "dim"),
            "dim7" => ("diminished-seventh", "dim7"),
            "aug" or "+" => ("augmented", "aug"),
            "m7b5" => ("half-diminished", "m7b5"),
            var other when other.StartsWith("m", StringComparison.Ordinal) && !other.StartsWith("maj", StringComparison.Ordinal) => ("minor", suffix),
            _ => ("major", suffix)
        };

        var root = new XElement("root", new XElement("root-step", rootStep));
        if (alter != 0)
            root.Add(new XElement("root-alter", alter));

        var kind = kindText is null
            ? new XElement("kind", kindValue)
            : new XElement("kind", new XAttribute("text", kindText), kindValue);

        var harmony = new XElement("harmony", root, kind);
        if (!string.IsNullOrEmpty(bassPart) && char.ToUpperInvariant(bassPart[0]) is >= 'A' and <= 'G')
        {
            var bass = new XElement("bass", new XElement("bass-step", char.ToUpperInvariant(bassPart[0]).ToString()));
            if (bassPart.Length > 1 && bassPart[1] is '#' or 'b')
                bass.Add(new XElement("bass-alter", bassPart[1] == '#' ? 1 : -1));
            harmony.Add(bass);
        }
        return harmony;
    }

    private static void AppendLegacyPedalDirections(List<XElement> measures, IReadOnlyList<TranscribedPedal>? pedals, double secondsPerTick)
    {
        if (pedals is not { Count: > 0 } || measures.Count == 0)
            return;

        var maxTick = measures.Count * MeasureTicks - 1;
        foreach (var pedal in pedals)
        {
            if (!double.IsFinite(pedal.StartSeconds) || !double.IsFinite(pedal.EndSeconds) || pedal.EndSeconds <= pedal.StartSeconds)
                continue;

            var startTick = Math.Clamp((int)Math.Round(Math.Max(0, pedal.StartSeconds) / secondsPerTick), 0, maxTick);
            var endTick = Math.Clamp((int)Math.Round(Math.Max(0, pedal.EndSeconds) / secondsPerTick), startTick + 1, measures.Count * MeasureTicks);
            InsertPedalEvent(measures, startTick, true, 1, _ => MeasureTicks);
            InsertPedalEvent(measures, Math.Min(endTick, maxTick), false, 1, _ => MeasureTicks);
        }
    }

    private static void InsertPedalEvent(List<XElement> measures, int tick, bool isStart, int staves, Func<int, int> measureDuration)
    {
        var position = 0;
        for (var i = 0; i < measures.Count; i++)
        {
            var length = measureDuration(i);
            if (tick >= position && (tick < position + length || i == measures.Count - 1))
            {
                var offset = Math.Clamp(tick - position, 0, Math.Max(0, length - 1));
                var direction = new XElement("direction", new XAttribute("placement", "below"),
                    new XElement("direction-type", new XElement("pedal", new XAttribute("type", isStart ? "start" : "stop"), new XAttribute("line", "yes"))),
                    offset == 0 ? null : new XElement("offset", offset),
                    staves > 1 ? new XElement("staff", 2) : null);

                var anchor = measures[i].Elements().LastOrDefault(e =>
                    e.Name.LocalName is "print" or "attributes"
                    || (e.Name.LocalName == "direction" && e.Descendants("pedal").Any()));
                if (anchor is not null)
                    anchor.AddAfterSelf(direction);
                else
                    measures[i].AddFirst(direction);
                return;
            }
            position += length;
        }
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

