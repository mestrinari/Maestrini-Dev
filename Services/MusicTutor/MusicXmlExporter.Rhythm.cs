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
        HarmonicSummary? harmony, RhythmAnalysis? rhythm) =>
        ExportConfigured(transcription, instrument, harmony, rhythm, null, 8);

    internal static string ExportConfigured(TranscriptionResult transcription, string instrument,
        HarmonicSummary? harmony, RhythmAnalysis? rhythm, int? totalSystems, int maximumMeasures)
    {
        if (totalSystems is null && !ScoreTimeline.HasScoreTiming(rhythm) && !HasNotation(transcription))
            return ExportToString(transcription, instrument, harmony);

        var timeline = CreateScoreTimeline(transcription, rhythm);
        var name = string.IsNullOrWhiteSpace(instrument) ? "Violão / Guitarra" : instrument.Trim();
        var bass = name.Contains("bass", StringComparison.OrdinalIgnoreCase)
            || name.Contains("baixo", StringComparison.OrdinalIgnoreCase);
        var measures = BuildRhythmMeasures(transcription, harmony, timeline, bass);
        if (totalSystems is not null)
        {
            var manualBreaks = measures.Select((measure, index) => (measure, index))
                .Where(item => (string?)item.measure.Element("print")?.Attribute("new-system") == "yes")
                .Select(item => item.index);
            foreach (var (start, _) in ScoreSystemLayout.Build(measures.Count, manualBreaks, maximumMeasures, totalSystems).Skip(1))
                if (measures[start].Element("print") is null)
                    measures[start].AddFirst(new XElement("print", new XAttribute("new-system", "yes")));
        }
        return SerializeScore(name, measures);
    }

    internal sealed class ExplicitRest;

    internal static TranscriptionResult ArrangePianoStaves(TranscriptionResult transcription, int splitMidi = 64)
    {
        if (transcription.Engine != TranscriptionResult.PianoEngine)
            return transcription;

        var pitched = transcription.Notes.Where(note => !note.IsRest).ToArray();
        if (pitched.Length == 0)
            return transcription;

        var hasMixedRegister = pitched.Any(note => note.Midi <= splitMidi) && pitched.Any(note => note.Midi > splitMidi);
        var isStrictlyBassRegister = pitched.Max(note => note.Midi) <= 59;
        if (!hasMixedRegister && !isStrictlyBassRegister)
            return transcription;

        var changed = false;
        var updatedNotes = transcription.Notes.Select(note =>
        {
            if (!note.IsRest && note.Midi <= splitMidi && note.Notation is not ({ Staff: > 1 } or { Voice: > 1 }))
            {
                changed = true;
                return note with { Notation = (note.Notation ?? new NoteNotation()) with { Staff = 2, Voice = 2 } };
            }
            return note;
        }).ToArray();

        var newVoiceCount = Math.Max(2, transcription.VoiceCount ?? 1);
        if (!changed && newVoiceCount == transcription.VoiceCount)
            return transcription;

        return transcription with
        {
            VoiceCount = newVoiceCount,
            Notes = updatedNotes
        };
    }

    internal static bool HasNotation(TranscriptionResult transcription) =>
        transcription.Notes.Count > 0 &&
        (transcription.Quantization is not null || transcription.Notes.Any(note => note.Notation is not null || note.IsRest));

    internal static ScoreTimeline CreateScoreTimeline(TranscriptionResult transcription, RhythmAnalysis? rhythm) =>
        new(rhythm ?? new RhythmAnalysis(RhythmAnalysis.CurrentVersion,
            Math.Max(1, transcription.Notes.Select(note => note.EndSeconds).DefaultIfEmpty(1).Max()), [], [], []),
            transcription.Quantization is >= 32 || transcription.Notes.Any(note => note.Notation?.Type is "32nd" or "64th") ? 16 : ScoreTimeline.DivisionsPerQuarter,
            alignDownbeat: transcription.Engine == TranscriptionResult.PianoEngine);

    internal static List<XElement> BuildRhythmMeasures(TranscriptionResult transcription, HarmonicSummary? harmony,
        ScoreTimeline timeline, bool bass)
    {
        if (!HasNotation(transcription))
        {
            var singleMeasures = BuildRhythmLane(transcription, harmony, timeline, bass);
            AppendRhythmPedals(singleMeasures, transcription.Pedals, timeline, 1);
            return singleMeasures;
        }

        var endTick = transcription.Notes.Max(note => Math.Max(timeline.TickAt(note.EndSeconds), timeline.TickAt(note.StartSeconds) + 1));
        var lanes = transcription.Notes.GroupBy(note => (Staff: note.Notation?.Staff ?? 1, Voice: note.Notation?.Voice ?? 1))
            .OrderBy(group => group.Key.Staff).ThenBy(group => group.Key.Voice)
            .Select(group => (group.Key.Staff, group.Key.Voice, Notes: group.ToArray()))
            .ToList();
        var staves = lanes.Max(lane => lane.Staff);
        if (staves > 1)
        {
            if (!lanes.Any(lane => lane.Staff == 1))
                lanes.Insert(0, (1, 1, []));
            if (!lanes.Any(lane => lane.Staff == 2))
                lanes.Add((2, 2, []));
        }
        var systems = transcription.Notes.Where(note => note.Notation?.System is > 1)
            .GroupBy(note => note.Notation!.System).Select(group => group.Min(note => timeline.TickAt(note.StartSeconds))).ToArray();
        List<XElement>? bars = null;
        foreach (var lane in lanes)
        {
            var primary = bars is null;
            var laneBars = BuildRhythmLane(transcription with { Notes = lane.Notes }, primary ? harmony : null,
                timeline, bass, endTick);
            var position = 0;
            for (var index = 0; index < laneBars.Count; index++)
            {
                var bar = laneBars[index];
                var ticks = bar.Elements("note").Where(note => note.Element("chord") is null)
                    .Sum(note => (int)note.Element("duration")!);
                if (primary && index > 0 && systems.Any(tick => tick >= position && tick < position + ticks))
                    bar.AddFirst(new XElement("print", new XAttribute("new-system", "yes")));
                position += ticks;
                foreach (var note in bar.Elements("note"))
                {
                    note.Element("type")!.AddBeforeSelf(new XElement("voice", lane.Voice));
                    if (staves > 1)
                    {
                        var after = note.Elements().Last(element => element.Name == "stem" || element.Name == "dot" || element.Name == "type");
                        after.AddAfterSelf(new XElement("staff", lane.Staff));
                    }
                }

                if (!primary)
                {
                    bars![index].Add(new XElement("backup", new XElement("duration", ticks)));
                    foreach (var note in bar.Elements("note").ToArray())
                    {
                        note.Remove();
                        bars[index].Add(note);
                    }
                }
            }
            bars ??= laneBars;
        }

        if (staves > 1)
        {
            var attributes = bars![0].Element("attributes")!;
            var clef = attributes.Element("clef")!;
            clef.AddBeforeSelf(new XElement("staves", staves));
            clef.SetAttributeValue("number", 1);
            clef.AddAfterSelf(new XElement("clef", new XAttribute("number", 2),
                new XElement("sign", "F"), new XElement("line", 4)));
        }
        AppendRhythmPedals(bars!, transcription.Pedals, timeline, staves);
        return bars!;
    }

    private static void AppendRhythmPedals(List<XElement> measures, IReadOnlyList<TranscribedPedal>? pedals,
        ScoreTimeline timeline, int staves)
    {
        if (pedals is not { Count: > 0 } || measures.Count == 0)
            return;

        var durations = measures.Select(bar => bar.Elements("note")
            .Where(note => note.Element("chord") is null && (int?)note.Element("staff") is null or 1)
            .GroupBy(note => (string?)note.Element("voice") ?? "1")
            .Select(group => group.Sum(note => (int)note.Element("duration")!))
            .DefaultIfEmpty(0)
            .Max()).ToArray();
        var maxTick = Math.Max(0, durations.Sum() - 1);
        foreach (var pedal in pedals)
        {
            if (!double.IsFinite(pedal.StartSeconds) || !double.IsFinite(pedal.EndSeconds) || pedal.EndSeconds <= pedal.StartSeconds)
                continue;

            var startTick = Math.Clamp(timeline.TickAt(Math.Max(0, pedal.StartSeconds)), 0, maxTick);
            var endTick = Math.Clamp(timeline.TickAt(Math.Max(0, pedal.EndSeconds)), startTick, maxTick);
            InsertPedalEvent(measures, startTick, true, staves, i => durations[i]);
            InsertPedalEvent(measures, endTick, false, staves, i => durations[i]);
        }
    }

    private static List<XElement> BuildRhythmLane(TranscriptionResult transcription, HarmonicSummary? harmony,
        ScoreTimeline timeline, bool bass, int requiredEndTick = 1)
    {
        var notes = transcription.Notes
            .Where(note => double.IsFinite(note.StartSeconds) && double.IsFinite(note.EndSeconds)
                && note.EndSeconds > note.StartSeconds && (note.IsRest || note.Midi is >= 0 and <= 127))
            .Select(note =>
            {
                var start = timeline.TickAt(Math.Max(0, note.StartSeconds));
                return new ScoreNote(start, Math.Max(start + 1, timeline.TickAt(note.EndSeconds)), note.Midi, note.Notation);
            })
            .GroupBy(note => note.Midi)
            .SelectMany(group => MergeOverlaps(group.OrderBy(note => note.Start)))
            .ToLookup(note => note.Start);
        var chords = (harmony?.Chords ?? []).ToLookup(chord => timeline.TickAt(Math.Max(0, chord.StartSeconds)));
        var lastNoteEnd = Math.Max(requiredEndTick, notes.SelectMany(group => group).Select(note => note.End).DefaultIfEmpty(1).Max());
        var meters = timeline.Meters;
        var tempoMarks = timeline.Tempos.ToLookup(change => timeline.TickAt(change.Seconds));
        var events = notes.Select(group => group.Key).Concat(notes.SelectMany(group => group).Select(note => note.End))
            .Concat(chords.Select(group => group.Key)).Where(tick => tick <= lastNoteEnd).Distinct().Order().ToArray();
        var tempoTicks = tempoMarks.Select(group => group.Key).Order().ToArray();
        var fifths = KeyFifthsFromEstimate(harmony?.EstimatedKey);
        var active = new SortedDictionary<int, ScoreNote>();
        var measures = new List<XElement>();
        var meterIndex = 0;
        var partPosition = 0;
        var eventIndex = 0;
        var tempoIndex = 0;

        while (partPosition < lastNoteEnd)
        {
            var meter = meters[meterIndex];
            var length = meter.Numerator * timeline.Divisions * 4 / meter.Denominator;
            var end = partPosition == 0 && timeline.PickupTicks > 0
                ? timeline.PickupTicks : partPosition + length;
            if (meterIndex + 1 < meters.Length)
                end = Math.Min(end, meters[meterIndex + 1].Tick);

            var measure = new XElement("measure", new XAttribute("number", measures.Count + 1));
            if (end - partPosition != length)
                measure.Add(new XAttribute("implicit", "yes"));
            if (measures.Count == 0 || partPosition == meter.Tick)
            {
                var attributes = new XElement("attributes");
                if (measures.Count == 0)
                    attributes.Add(new XElement("divisions", timeline.Divisions), new XElement("key", new XElement("fifths", fifths)));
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
                WriteSlice(measure, active.Values, partPosition, next, timeline.Divisions, fifths < 0);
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

    private static readonly (int Units, string Type, bool Dotted)[] SliceFigures =
    [
        (64, "whole", false), (48, "half", true), (32, "half", false),
        (24, "quarter", true), (16, "quarter", false), (12, "eighth", true),
        (8, "eighth", false), (4, "16th", false), (2, "32nd", false), (1, "64th", false)
    ];

    private static void WriteSlice(XElement measure, ICollection<ScoreNote> notes, int start, int end, int divisions, bool preferFlats = false)
    {
        while (start < end)
        {
            var figure = SliceFigures.First(figure => figure.Units * divisions % 16 == 0
                && figure.Units * divisions / 16 <= end - start);
            var (length, type, dotted) = (figure.Units * divisions / 16, figure.Type, figure.Dotted);
            var explicitRest = notes.FirstOrDefault(note => note.Midi == -1);
            if (notes.All(note => note.Midi == -1))
            {
                var rest = CreateRestElement(length);
                var isWholeRest = explicitRest.Midi == -1 && explicitRest.Start == start && explicitRest.End == start + length;
                rest.Element("type")!.Value = isWholeRest ? explicitRest.Notation?.Type ?? type : type;
                if (dotted && (!isWholeRest || explicitRest.Notation?.Type is null)) rest.Add(new XElement("dot"));
                if (explicitRest.Midi == -1) rest.AddAnnotation(new ExplicitRest());
                measure.Add(rest);
            }

            var chord = false;
            foreach (var active in notes.Where(note => note.Midi >= 0))
            {
                var element = CreateNoteElement(active.Midi, length, chord, preferFlats);
                var isWholeNote = active.Start == start && active.End == start + length;
                element.Element("type")!.Value = isWholeNote ? active.Notation?.Type ?? type : type;
                if (dotted && (!isWholeNote || active.Notation?.Type is null)) element.Add(new XElement("dot"));
                if (active.Notation?.Stem is { } stem) element.Add(new XElement("stem", stem));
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

    private readonly record struct ScoreNote(int Start, int End, int Midi, NoteNotation? Notation);
}
