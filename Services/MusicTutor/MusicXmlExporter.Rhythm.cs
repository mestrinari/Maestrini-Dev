using System.Xml.Linq;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Services.MusicTutor;

public static partial class MusicXmlExporter
{
    internal static void ExportWithRhythm(string path, TranscriptionResult transcription, string instrument,
        HarmonicSummary? harmony, RhythmAnalysis? rhythm)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        WriteScore(path, ExportWithRhythm(transcription, instrument, harmony, rhythm));
    }

    internal static string ExportWithRhythm(TranscriptionResult transcription, string instrument,
        HarmonicSummary? harmony, RhythmAnalysis? rhythm)
    {
        if (rhythm is null || !rhythm.Tempo.Any(segment => segment.PulseNumerator.HasValue)
            && !rhythm.Meter.Any(section => section.Numerator.HasValue))
            return ExportToString(transcription, instrument, harmony);

        var timeline = new ScoreTimeline(rhythm);
        var name = string.IsNullOrWhiteSpace(instrument) ? "Violão / Guitarra" : instrument.Trim();
        var bass = name.Contains("bass", StringComparison.OrdinalIgnoreCase)
            || name.Contains("baixo", StringComparison.OrdinalIgnoreCase);
        return SerializeScore(name, BuildRhythmMeasures(transcription, harmony, timeline, bass));
    }

    private static List<XElement> BuildRhythmMeasures(TranscriptionResult transcription, HarmonicSummary? harmony,
        ScoreTimeline timeline, bool bass)
    {
        var notes = transcription.Notes
            .Where(note => double.IsFinite(note.StartSeconds) && double.IsFinite(note.EndSeconds)
                && note.EndSeconds > note.StartSeconds && note.Midi is >= 0 and <= 127)
            .Select(note =>
            {
                var start = timeline.TickAt(Math.Max(0, note.StartSeconds));
                return new ScoreNote(start, Math.Max(start + 1, timeline.TickAt(note.EndSeconds)), note.Midi);
            })
            .GroupBy(note => note.Midi)
            .SelectMany(group => MergeOverlaps(group.OrderBy(note => note.Start)))
            .ToLookup(note => note.Start);
        var chords = (harmony?.Chords ?? []).ToLookup(chord => timeline.TickAt(Math.Max(0, chord.StartSeconds)));
        var lastNoteEnd = notes.SelectMany(group => group).Select(note => note.End).DefaultIfEmpty(1).Max();
        var meters = timeline.Meters;
        var tempoMarks = timeline.Tempos.ToLookup(change => timeline.TickAt(change.Seconds));
        var events = notes.Select(group => group.Key).Concat(notes.SelectMany(group => group).Select(note => note.End))
            .Concat(chords.Select(group => group.Key)).Where(tick => tick < lastNoteEnd).Distinct().Order().ToArray();
        var tempoTicks = tempoMarks.Select(group => group.Key).Order().ToArray();
        var active = new SortedDictionary<int, ScoreNote>();
        var measures = new List<XElement>();
        var meterIndex = 0;
        var partPosition = 0;
        var eventIndex = 0;
        var tempoIndex = 0;

        while (partPosition < lastNoteEnd)
        {
            var meter = meters[meterIndex];
            var length = meter.Numerator * DivisionsPerQuarter * 4 / meter.Denominator;
            var end = partPosition + length;
            if (meterIndex + 1 < meters.Length)
                end = Math.Min(end, meters[meterIndex + 1].Tick);

            var measure = new XElement("measure", new XAttribute("number", measures.Count + 1));
            if (end - partPosition != length)
                measure.Add(new XAttribute("implicit", "yes"));
            if (measures.Count == 0 || partPosition == meter.Tick)
            {
                var attributes = new XElement("attributes");
                if (measures.Count == 0)
                    attributes.Add(new XElement("divisions", DivisionsPerQuarter), new XElement("key", new XElement("fifths", 0)));
                attributes.Add(new XElement("time", new XElement("beats", meter.Numerator),
                    new XElement("beat-type", meter.Denominator)));
                if (measures.Count == 0)
                    attributes.Add(new XElement("clef", new XElement("sign", bass ? "F" : "G"),
                        new XElement("line", bass ? 4 : 2)));
                measure.Add(attributes);
            }

            while (tempoIndex < tempoTicks.Length && tempoTicks[tempoIndex] < end)
            {
                var tick = tempoTicks[tempoIndex++];
                var bpm = Math.Round(tempoMarks[tick].Last().QuarterBpm, 2);
                var offset = tick - partPosition;
                measure.Add(new XElement("direction",
                    new XElement("direction-type", new XElement("metronome",
                        new XElement("beat-unit", "quarter"), new XElement("per-minute", bpm))),
                    offset == 0 ? null : new XElement("offset", new XAttribute("sound", "yes"), offset),
                    new XElement("sound", new XAttribute("tempo", bpm))));
            }

            while (partPosition < end)
            {
                while (eventIndex < events.Length && events[eventIndex] <= partPosition) eventIndex++;
                foreach (var finished in active.Values.Where(note => note.End <= partPosition).ToArray())
                    active.Remove(finished.Midi);
                foreach (var starting in notes[partPosition])
                    active[starting.Midi] = starting;
                foreach (var chord in chords[partPosition])
                    measure.Add(CreateHarmonyElement(chord.Chord));
                var next = eventIndex < events.Length ? Math.Min(end, events[eventIndex]) : end;
                WriteSlice(measure, active.Values, partPosition, next);
                partPosition = next;
            }

            measures.Add(measure);
            if (meterIndex + 1 < meters.Length && partPosition == meters[meterIndex + 1].Tick)
                meterIndex++;
        }

        return measures;
    }

    private static IEnumerable<ScoreNote> MergeOverlaps(IEnumerable<ScoreNote> source)
    {
        ScoreNote? pending = null;
        foreach (var note in source)
        {
            if (pending is { } previous)
            {
                if (note.Start < previous.End)
                {
                    pending = previous with { End = Math.Max(previous.End, note.End) };
                    continue;
                }

                yield return previous;
            }

            pending = note;
        }

        if (pending is { } last) yield return last;
    }

    private static void WriteSlice(XElement measure, ICollection<ScoreNote> notes, int start, int end)
    {
        while (start < end)
        {
            var (length, type, dotted) = (end - start) switch
            {
                >= 16 => (16, "whole", false),
                >= 12 => (12, "half", true),
                >= 8 => (8, "half", false),
                >= 6 => (6, "quarter", true),
                >= 4 => (4, "quarter", false),
                >= 3 => (3, "eighth", true),
                >= 2 => (2, "eighth", false),
                _ => (1, "16th", false)
            };
            if (notes.Count == 0)
            {
                var rest = CreateRestElement(length);
                rest.Element("type")!.Value = type;
                if (dotted) rest.Add(new XElement("dot"));
                measure.Add(rest);
            }

            var chord = false;
            foreach (var active in notes)
            {
                var element = CreateNoteElement(active.Midi, length, chord);
                element.Element("type")!.Value = type;
                if (dotted) element.Add(new XElement("dot"));
                var ties = new List<string>();
                if (active.Start < start) ties.Add("stop");
                if (active.End > start + length) ties.Add("start");
                element.Element("duration")!.AddAfterSelf(ties.Select(tie => new XElement("tie", new XAttribute("type", tie))));
                if (ties.Count > 0)
                    element.Add(new XElement("notations", ties.Select(tie => new XElement("tied", new XAttribute("type", tie)))));
                measure.Add(element);
                chord = true;
            }

            start += length;
        }
    }

    private readonly record struct ScoreNote(int Start, int End, int Midi);
}
