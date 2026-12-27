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
/// Gera partitura vetorial em PDF 1.4 (A4) diretamente a partir da transcrição polifônica,
/// sem dependências externas ou bibliotecas de terceiros.
/// </summary>
public static partial class SheetMusicPdfExporter
{
    private const double PageWidth = 595.0;
    private const double PageHeight = 842.0;
    private const double MarginLeft = 42.0;
    private const double MarginRight = 42.0;
    private const double StaffWidth = PageWidth - MarginLeft - MarginRight;
    private const double LineSpacing = 6.0; // espaço entre linhas da pauta (5 linhas = 24 pt)
    private const int MeasuresPerSystem = 4;
    private const int SystemsPerPage = 6;
    private const int DivisionsPerQuarter = 4;
    private const int MeasureTicks = 16;

    // Índice diatônico (C=0..B=6) e alteração cromática (0=natural, +1=#, -1=b) para cada semitom (0..11)
    private static readonly (int DiatonicStep, bool Sharp)[] ChromaticMap =
    [
        (0, false), (0, true), (1, false), (1, true),
        (2, false), (3, false), (3, true), (4, false),
        (4, true), (5, false), (5, true), (6, false)
    ];

    private static readonly (int DiatonicStep, int Alter)[] FlatChromaticMap =
    [
        (0, 0), (1, -1), (1, 0), (2, -1),
        (2, 0), (3, 0), (4, -1), (4, 0),
        (5, -1), (5, 0), (6, -1), (6, 0)
    ];

    private static readonly int[] SharpOrderDiatonic = [3, 0, 4, 1, 5, 2, 6]; // F C G D A E B
    private static readonly int[] FlatOrderDiatonic = [6, 2, 5, 1, 4, 0, 3];  // B E A D G C F

    internal sealed record Settings(string Title = "", string Author = "", string Instrument = "", bool ShowChords = true,
        int MeasuresInSystem = MeasuresPerSystem, int SystemsOnPage = SystemsPerPage, int? TotalSystems = null);

    private sealed record PdfEvent(int TickInMeasure, int DurationTicks, int[] Midis, string? ChordSymbol,
        bool Dotted = false, int Flags = 0, int[]? TiesStarting = null, int[]? TiesEnding = null, int Staff = 1, string? Figure = null, string? Stem = null, bool IsRest = false, bool IsAutoRest = false);
    private sealed record PdfPedal(int TickInMeasure, bool IsStart, int Staff = 1);
    private sealed record PdfMeasure(int Ticks, int Numerator, int Denominator, List<PdfEvent> Events, double[] Tempos, bool NewSystem = false, int Fifths = 0, IReadOnlyList<PdfPedal>? Pedals = null);

    public static void ExportToFile(
        string outputPath,
        TranscriptionResult transcription,
        string instrumentName = "Violão / Guitarra",
        HarmonicSummary? harmony = null,
        int tempoBpm = 120)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        var bytes = ExportToBytes(transcription, instrumentName, harmony, tempoBpm);
        WriteScore(outputPath, bytes);
    }

    private static void WriteScore(string outputPath, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllBytes(outputPath, bytes);
    }

    public static byte[] ExportToBytes(
        TranscriptionResult transcription,
        string instrumentName = "Violão / Guitarra",
        HarmonicSummary? harmony = null,
        int tempoBpm = 120) =>
        ExportFixedTempo(transcription, instrumentName, harmony, tempoBpm, null);

    private static byte[] ExportFixedTempo(TranscriptionResult transcription, string instrumentName,
        HarmonicSummary? harmony, int tempoBpm, Settings? settings)
    {
        ArgumentNullException.ThrowIfNull(transcription);
        if (tempoBpm is < 30 or > 280)
            throw new ArgumentOutOfRangeException(nameof(tempoBpm), "BPM deve estar entre 30 e 280.");

        var cleanInstrument = string.IsNullOrWhiteSpace(instrumentName) ? "Violão / Guitarra" : instrumentName.Trim();
        var isBass = cleanInstrument.Contains("bass", StringComparison.OrdinalIgnoreCase)
                  || cleanInstrument.Contains("baixo", StringComparison.OrdinalIgnoreCase);

        var measures = BuildMeasureEvents(transcription, harmony, tempoBpm);
        var pageStreams = RenderPages(measures, cleanInstrument, isBass, harmony, tempoBpm, settings);
        return AssemblePdfDocument(pageStreams);
    }

    internal static void ExportWithRhythm(string path, TranscriptionResult transcription, string instrument,
        HarmonicSummary? harmony, RhythmAnalysis? rhythm)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        WriteScore(path, ExportWithRhythm(transcription, instrument, harmony, rhythm));
    }

    internal static byte[] ExportWithRhythm(TranscriptionResult transcription, string instrument,
        HarmonicSummary? harmony, RhythmAnalysis? rhythm) =>
        ExportConfigured(transcription, instrument, harmony, rhythm, null);

    internal static void ExportConfigured(string path, TranscriptionResult transcription, string instrument,
        HarmonicSummary? harmony, RhythmAnalysis? rhythm, Settings settings) =>
        WriteScore(path, ExportConfigured(transcription, instrument, harmony, rhythm, settings));

    internal static byte[] ExportConfigured(TranscriptionResult transcription, string instrument,
        HarmonicSummary? harmony, RhythmAnalysis? rhythm, Settings? settings)
    {
        if (!string.IsNullOrWhiteSpace(settings?.Instrument)) instrument = settings.Instrument;
        if (settings is { ShowChords: false } && harmony is not null) harmony = harmony with { Chords = [] };
        if (settings?.TotalSystems is null && !ScoreTimeline.HasScoreTiming(rhythm) && !MusicXmlExporter.HasNotation(transcription))
            return ExportFixedTempo(transcription, instrument, harmony, 120, settings);

        var name = string.IsNullOrWhiteSpace(instrument) ? "Violão / Guitarra" : instrument.Trim();
        var bass = name.Contains("bass", StringComparison.OrdinalIgnoreCase)
            || name.Contains("baixo", StringComparison.OrdinalIgnoreCase);
        var timeline = MusicXmlExporter.CreateScoreTimeline(transcription, rhythm);
        var score = MusicXmlExporter.BuildRhythmMeasures(transcription, harmony, timeline, bass);
        return AssemblePdfDocument(RenderPages(ReadRhythmMeasures(score), name, bass, harmony, settings: settings));
    }

    private static List<PdfMeasure> ReadRhythmMeasures(List<XElement> score)
    {
        var measures = new List<PdfMeasure>();
        var numerator = 4;
        var denominator = 4;
        var fifths = 0;
        foreach (var bar in score)
        {
            if (bar.Element("attributes")?.Element("key")?.Element("fifths") is { } fifthsEl)
                fifths = (int)fifthsEl;
            if (bar.Element("attributes")?.Element("time") is { } time)
            {
                numerator = (int)time.Element("beats")!;
                denominator = (int)time.Element("beat-type")!;
            }

            var position = 0;
            var ticks = 0;
            var events = new List<PdfEvent>();
            var pedals = new List<PdfPedal>();
            var harmony = (string?)null;
            var primaryVoiceByStaff = bar.Elements("note")
                .GroupBy(note => (int?)note.Element("staff") ?? 1)
                .ToDictionary(group => group.Key, group => group.Min(note => (int?)note.Element("voice") ?? 1));
            foreach (var element in bar.Elements())
            {
                if (element.Name == "harmony" && element.Element("root") is { } root)
                {
                    var accidental = (int?)root.Element("root-alter") switch { 1 => "#", -1 => "b", _ => "" };
                    var kindEl = element.Element("kind");
                    var quality = (string?)kindEl?.Attribute("text") ?? ((string?)kindEl == "minor" ? "m" : "");
                    var bassSuffix = element.Element("bass") is { } bass && bass.Element("bass-step") is { } bassStep
                        ? "/" + (string)bassStep + ((int?)bass.Element("bass-alter") switch { 1 => "#", -1 => "b", _ => "" })
                        : "";
                    harmony = (string?)root.Element("root-step") + accidental + quality + bassSuffix;
                }
                if (element.Name == "direction" && element.Element("direction-type")?.Element("pedal") is { } pedalEl)
                {
                    var pedalType = (string?)pedalEl.Attribute("type");
                    if (pedalType is "start" or "stop")
                    {
                        var pedalTick = Math.Max(0, position + ((int?)element.Element("offset") ?? 0));
                        var pedalStaff = (int?)element.Element("staff") ?? 1;
                        pedals.Add(new PdfPedal(pedalTick, pedalType == "start", pedalStaff));
                    }
                    continue;
                }
                if (element.Name == "backup")
                {
                    position -= (int)element.Element("duration")!;
                    harmony = null;
                    continue;
                }
                if (element.Name != "note") continue;

                var duration = (int)element.Element("duration")!;
                var staff = (int?)element.Element("staff") ?? 1;
                var voice = (int?)element.Element("voice") ?? 1;
                if (element.Element("pitch") is { } pitch)
                {
                    var step = (string)pitch.Element("step")!;
                    var pc = Array.FindIndex(ChromaticMap, item => item.DiatonicStep == "CDEFGAB".IndexOf(step)
                        && !item.Sharp);
                    var midi = ((int)pitch.Element("octave")! + 1) * 12 + pc + ((int?)pitch.Element("alter") ?? 0);
                    var tiesStart = element.Elements("tie").Any(tie => (string?)tie.Attribute("type") == "start");
                    var tiesEnd = element.Elements("tie").Any(tie => (string?)tie.Attribute("type") == "stop");
                    if (element.Element("chord") is not null)
                    {
                        var previous = events[^1];
                        events[^1] = previous with
                        {
                            Midis = [.. previous.Midis, midi],
                            TiesStarting = tiesStart ? [.. previous.TiesStarting ?? [], midi] : previous.TiesStarting,
                            TiesEnding = tiesEnd ? [.. previous.TiesEnding ?? [], midi] : previous.TiesEnding
                        };
                        continue;
                    }
                    var figure = (string?)element.Element("type");
                    var flags = figure switch { "eighth" => 1, "16th" => 2, "32nd" => 3, "64th" => 4, _ => 0 };
                    events.Add(new PdfEvent(position, duration, [midi], harmony, element.Element("dot") is not null, flags,
                        tiesStart ? [midi] : null, tiesEnd ? [midi] : null, staff,
                        figure, (string?)element.Element("stem")));
                    harmony = null;
                }
                else
                {
                    var isExplicitRest = element.Annotation<MusicXmlExporter.ExplicitRest>() is not null;
                    var isAutoRest = !isExplicitRest && element.Element("rest") is not null
                        && primaryVoiceByStaff.TryGetValue(staff, out var primaryVoice) && voice == primaryVoice;
                    if (isExplicitRest || isAutoRest)
                    {
                        var figure = (string?)element.Element("type");
                        var flags = figure switch { "eighth" => 1, "16th" => 2, "32nd" => 3, "64th" => 4, _ => 0 };
                        events.Add(new PdfEvent(position, duration, [], null, element.Element("dot") is not null, flags,
                            Staff: staff, Figure: figure, IsRest: true, IsAutoRest: isAutoRest));
                    }
                }
                position += duration;
                ticks = Math.Max(ticks, position);
            }

            var visibleEvents = new List<PdfEvent>(events.Count);
            foreach (var staffGroup in events.GroupBy(ev => ev.Staff))
            {
                var nonAuto = staffGroup.Where(ev => !ev.IsAutoRest).ToArray();
                if (nonAuto.Length == 0)
                    continue;
                visibleEvents.AddRange(nonAuto);
                visibleEvents.AddRange(staffGroup.Where(ev => ev.IsAutoRest
                    && !nonAuto.Any(other => other.TickInMeasure < ev.TickInMeasure + ev.DurationTicks
                        && ev.TickInMeasure < other.TickInMeasure + other.DurationTicks)));
            }

            var tempos = bar.Elements("direction")
                .Select(direction => (double?)direction.Element("sound")?.Attribute("tempo"))
                .OfType<double>()
                .ToArray();
            measures.Add(new PdfMeasure(ticks, numerator, denominator,
                visibleEvents.OrderBy(note => note.TickInMeasure).ToList(), tempos,
                (string?)bar.Element("print")?.Attribute("new-system") == "yes", fifths, pedals));
        }
        return measures;
    }

    private static List<PdfMeasure> BuildMeasureEvents(
        TranscriptionResult transcription,
        HarmonicSummary? harmony,
        int tempoBpm)
    {
        var secondsPerTick = 60.0 / tempoBpm / DivisionsPerQuarter;
        var grouped = transcription.Notes
            .Where(n => n.EndSeconds > n.StartSeconds && n.Midi is >= 0 and <= 127)
            .Select(n => (
                StartTick: Math.Max(0, (int)Math.Round(n.StartSeconds / secondsPerTick)),
                DurationTicks: Math.Clamp((int)Math.Round((n.EndSeconds - n.StartSeconds) / secondsPerTick), 1, MeasureTicks),
                Midi: n.Midi))
            .GroupBy(item => item.StartTick)
            .OrderBy(g => g.Key)
            .ToList();

        var totalTicks = grouped.Count > 0 ? grouped.Max(g => g.Key + g.Max(x => x.DurationTicks)) : MeasureTicks;
        var measureCount = Math.Max(1, (int)Math.Ceiling(totalTicks / (double)MeasureTicks));
        var measures = Enumerable.Range(0, measureCount).Select(_ => new List<PdfEvent>()).ToList();

        foreach (var onset in grouped)
        {
            var mIdx = onset.Key / MeasureTicks;
            if (mIdx >= measures.Count)
                continue;

            var tickInMeasure = onset.Key % MeasureTicks;
            var dur = Math.Clamp(onset.Max(x => x.DurationTicks), 1, MeasureTicks - tickInMeasure);
            var midis = onset.Select(x => x.Midi).Distinct().OrderBy(m => m).ToArray();

            string? chord = null;
            if (harmony is not null)
            {
                var onsetSec = onset.Key * secondsPerTick;
                chord = harmony.Chords
                    .FirstOrDefault(c => Math.Abs(c.StartSeconds - onsetSec) <= secondsPerTick * 2.0)
                    ?.Chord;
            }

            measures[mIdx].Add(new PdfEvent(tickInMeasure, dur, midis, chord));
        }

        var fifths = MusicXmlExporter.KeyFifthsFromEstimate(harmony?.EstimatedKey);
        var measurePedals = Enumerable.Range(0, measureCount).Select(_ => new List<PdfPedal>()).ToList();
        if (transcription.Pedals is { Count: > 0 })
        {
            foreach (var pedal in transcription.Pedals)
            {
                if (!double.IsFinite(pedal.StartSeconds) || !double.IsFinite(pedal.EndSeconds) || pedal.EndSeconds <= pedal.StartSeconds)
                    continue;

                var startTick = Math.Clamp((int)Math.Round(Math.Max(0, pedal.StartSeconds) / secondsPerTick), 0, measureCount * MeasureTicks - 1);
                var endTick = Math.Clamp((int)Math.Round(Math.Max(0, pedal.EndSeconds) / secondsPerTick), startTick, measureCount * MeasureTicks - 1);
                measurePedals[startTick / MeasureTicks].Add(new PdfPedal(startTick % MeasureTicks, true));
                measurePedals[endTick / MeasureTicks].Add(new PdfPedal(endTick % MeasureTicks, false));
            }
        }

        return measures.Select((events, idx) => new PdfMeasure(MeasureTicks, 4, 4, events, [], Fifths: fifths, Pedals: measurePedals[idx])).ToList();
    }

    private static List<string> RenderPages(
        List<PdfMeasure> measures,
        string instrumentName,
        bool isBass,
        HarmonicSummary? harmony,
        int? tempoBpm = null,
        Settings? settings = null)
    {
        var pages = new List<string>();
        var systemLength = settings?.TotalSystems is not null
            ? ScoreSystemLayout.MaximumAutomaticMeasures
            : Math.Clamp(settings?.MeasuresInSystem ?? MeasuresPerSystem, 1, 8);
        var twoStaves = measures.Any(measure => measure.Events.Any(note => note.Staff == 2));
        var systemsOnPage = Math.Clamp(settings?.SystemsOnPage ?? SystemsPerPage, 1, twoStaves ? 3 : 6);
        var manualBreaks = measures.Select((measure, index) => (measure, index))
            .Where(item => item.measure.NewSystem).Select(item => item.index);
        var systems = ScoreSystemLayout.Build(measures.Count, manualBreaks, systemLength, settings?.TotalSystems);

        var upper = twoStaves ? SelectStaff(measures, 1) : measures;
        var lower = twoStaves ? SelectStaff(measures, 2) : null;
        var totalPages = Math.Max(1, (int)Math.Ceiling(systems.Count / (double)systemsOnPage));
        for (var page = 0; page < totalPages; page++)
        {
            var sb = new StringBuilder();
            DrawHeader(sb, instrumentName, harmony, tempoBpm, page + 1, totalPages, settings);

            for (var row = 0; row < systemsOnPage && page * systemsOnPage + row < systems.Count; row++)
            {
                var (start, count) = systems[page * systemsOnPage + row];
                var bottom = PageHeight - 135.0 - row * (twoStaves ? 214.0 : 112.0);
                DrawSystem(sb, upper, start, count, bottom, isBass && !twoStaves, grandStaffBottomY: lower is not null ? bottom - 92 : null);
                if (lower is not null)
                {
                    DrawSystem(sb, lower, start, count, bottom - 92, true, showMeasureNumbers: false, drawMeasureBars: false);
                    AppendLine(sb, MarginLeft, bottom - 92, MarginLeft, bottom + 4 * LineSpacing);
                }
            }

            pages.Add(sb.ToString());
        }

        return pages;
    }

    private static List<PdfMeasure> SelectStaff(IEnumerable<PdfMeasure> measures, int staff) =>
        measures.Select(measure => measure with
        {
            Events = measure.Events.Where(note => note.Staff == staff).ToList(),
            Tempos = staff == 1 ? measure.Tempos : [],
            Pedals = measure.Pedals?.Where(p => p.Staff == staff).ToList()
        }).ToList();

    private static void DrawHeader(
        StringBuilder sb,
        string instrumentName,
        HarmonicSummary? harmony,
        int? tempoBpm,
        int pageNum,
        int totalPages,
        Settings? settings)
    {
        var title = string.IsNullOrWhiteSpace(settings?.Title)
            ? $"Maestrini Dev - Partitura ({instrumentName})" : settings.Title.Trim();
        var titleSize = Math.Clamp((int)(StaffWidth / Math.Max(1, title.Length)), 8, 16);
        DrawText(sb, "F2", titleSize, MarginLeft, PageHeight - 46, title);

        if (!string.IsNullOrWhiteSpace(settings?.Title) || !string.IsNullOrWhiteSpace(settings?.Author))
        {
            var credit = string.IsNullOrWhiteSpace(settings?.Author)
                ? instrumentName : $"{instrumentName} | {settings.Author.Trim()}";
            DrawText(sb, "F1", 9, MarginLeft, PageHeight - 77, credit);
        }

        var keyLabel = harmony?.EstimatedKey is not null ? $" | Tonalidade: {harmony.EstimatedKey}" : "";
        var timing = tempoBpm is int fixedTempo
            ? $"Compasso: 4/4 | Andamento: {fixedTempo} BPM"
            : "Andamento e compasso por trecho";
        var subtitle = $"{timing}{keyLabel} | Pagina {pageNum}/{totalPages}";
        DrawText(sb, "F1", 10, MarginLeft, PageHeight - 64, subtitle);
    }

    private static void DrawSystem(
        StringBuilder sb,
        List<PdfMeasure> measures,
        int firstMeasureIndex,
        int countInSystem,
        double bottomLineY,
        bool isBass,
        bool showMeasureNumbers = true,
        double? grandStaffBottomY = null,
        bool drawMeasureBars = true)
    {
        // 5 linhas da pauta
        sb.AppendLine("0.6 w 0 0 0 RG");
        for (var line = 0; line < 5; line++)
        {
            var y = bottomLineY + line * LineSpacing;
            AppendLine(sb, MarginLeft, y, MarginLeft + StaffWidth, y);
        }

        // Clave + armadura + fórmula de compasso na abertura do sistema
        var fifths = measures[firstMeasureIndex].Fifths;
        var clefLeft = MarginLeft + 6.0;
        DrawText(sb, "F2", 14, clefLeft, bottomLineY + 6.0, isBass ? "F" : "G");
        var keyWidth = DrawKeySignature(sb, clefLeft + 11.0, bottomLineY, fifths, isBass);
        DrawMeter(measures[firstMeasureIndex], clefLeft + 15.0 + keyWidth);

        var usableLeft = MarginLeft + 34.0 + keyWidth;
        var measureWidth = (MarginLeft + StaffWidth - usableLeft) / countInSystem;

        // Barra inicial
        AppendLine(sb, MarginLeft, bottomLineY, MarginLeft, bottomLineY + 4 * LineSpacing);

        for (var m = 0; m < countInSystem; m++)
        {
            var measureLeft = usableLeft + m * measureWidth;
            var measureRight = measureLeft + measureWidth;
            var measureIndex = firstMeasureIndex + m;

            if (showMeasureNumbers)
                DrawText(sb, "F1", 8, measureLeft + 2.0, bottomLineY + 4 * LineSpacing + 6.0,
                    (measureIndex + 1).ToString(CultureInfo.InvariantCulture));

            var measure = measures[measureIndex];
            var meterChanged = m > 0 && (measure.Numerator != measures[measureIndex - 1].Numerator
                || measure.Denominator != measures[measureIndex - 1].Denominator);
            if (meterChanged) DrawMeter(measure, measureLeft + 3.0);
            if (measure.Tempos.Length > 0)
            {
                var firstTempo = measure.Tempos[0];
                var lastTempo = measure.Tempos[^1];
                var label = firstTempo == lastTempo ? FormattableString.Invariant($"{firstTempo:0.##} BPM")
                    : FormattableString.Invariant($"{firstTempo:0.##}-{lastTempo:0.##} BPM");
                DrawText(sb, "F1", 7, measureLeft + 2.0, bottomLineY + 4 * LineSpacing + 27.0, label);
            }

            var events = measure.Events;
            var inset = meterChanged ? Math.Min(24.0, measureWidth * 0.34) : Math.Min(12.0, measureWidth * 0.20);
            var rightPad = Math.Min(10.0, measureWidth * 0.16);
            double Position(int tick) => measureLeft + inset
                + (tick / (double)Math.Max(1, measure.Ticks)) * Math.Max(4.0, measureWidth - inset - rightPad);

            if (events.Count == 0)
            {
                // Pausa de compasso inteiro
                sb.AppendLine("0 0 0 rg");
                var restY = bottomLineY + 3 * LineSpacing - 3.0;
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"{measureLeft + measureWidth * 0.45:F2} {restY:F2} 8 3 re f"));
            }
            else
            {
                var keyAccidentals = BuildKeyAccidentalMap(measure.Fifths);
                var octaveAccidentals = new Dictionary<int, int>();
                for (var index = 0; index < events.Count; index++)
                {
                    var ev = events[index];
                    var x = Position(ev.TickInMeasure);
                    if (!string.IsNullOrWhiteSpace(ev.ChordSymbol))
                    {
                        DrawText(sb, "F2", 9, x - 4.0, bottomLineY + 4 * LineSpacing + 16.0, ev.ChordSymbol);
                    }
                    if (ev.IsRest) DrawRest(sb, x, bottomLineY, ev);
                    else DrawChordOrNote(sb, x, bottomLineY, ev, isBass, measure.Fifths, keyAccidentals, octaveAccidentals);
                    if (ev.TiesStarting is { } tiesStarting)
                    {
                        var tieEnd = index + 1 < events.Count ? Position(events[index + 1].TickInMeasure) - 3 : measureRight;
                        foreach (var midi in tiesStarting) DrawTie(sb, x + 3, tieEnd, NoteY(midi, bottomLineY, isBass, measure.Fifths < 0));
                    }
                    if (ev.TickInMeasure == 0 && ev.TiesEnding is { } tiesEnding)
                        foreach (var midi in tiesEnding) DrawTie(sb, measureLeft + (meterChanged ? 12 : 0), x - 3,
                            NoteY(midi, bottomLineY, isBass, measure.Fifths < 0));
                }
            }

            if (measure.Pedals is { Count: > 0 } pedals)
            {
                foreach (var pedal in pedals)
                {
                    var px = Position(pedal.TickInMeasure);
                    DrawText(sb, "F1", 7, px - 3.0, bottomLineY - 20.0, pedal.IsStart ? "Ped." : "*");
                }
            }

            // Barra de compasso
            if (drawMeasureBars)
            {
                var isFinal = measureIndex == measures.Count - 1;
                sb.AppendLine(isFinal ? "1.4 w" : "0.7 w");
                var barBottom = grandStaffBottomY ?? bottomLineY;
                AppendLine(sb, measureRight, barBottom, measureRight, bottomLineY + 4 * LineSpacing);
            }
        }
        void DrawMeter(PdfMeasure measure, double x)
        {
            DrawText(sb, "F2", 9, x, bottomLineY + 13.0, measure.Numerator.ToString(CultureInfo.InvariantCulture));
            DrawText(sb, "F2", 9, x, bottomLineY + 2.0, measure.Denominator.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static double NoteY(int midi, double bottom, bool bass, bool preferFlats = false)
    {
        var octave = (midi / 12) - 1;
        var diatonic = preferFlats ? FlatChromaticMap[midi % 12].DiatonicStep : ChromaticMap[midi % 12].DiatonicStep;
        var step = octave * 7 + diatonic;
        return bottom + (step - (bass ? 18 : 30)) * (LineSpacing / 2);
    }

    private static Dictionary<int, int> BuildKeyAccidentalMap(int fifths)
    {
        var map = new Dictionary<int, int>(7);
        for (var i = 0; i < Math.Min(7, fifths); i++)
            map[SharpOrderDiatonic[i]] = 1;
        for (var i = 0; i < Math.Min(7, -fifths); i++)
            map[FlatOrderDiatonic[i]] = -1;
        return map;
    }

    private static double DrawKeySignature(StringBuilder sb, double startX, double bottomLineY, int fifths, bool isBass)
    {
        if (fifths == 0)
            return 0.0;

        var stepHeight = LineSpacing / 2.0;
        var bottomStaffDiatonic = isBass ? 18 : 30;
        var count = Math.Min(7, Math.Abs(fifths));
        var symbol = fifths > 0 ? "#" : "b";
        int[] diatonics = fifths > 0
            ? (isBass ? [24, 21, 25, 22, 19, 23, 20] : [38, 35, 39, 36, 33, 37, 34])
            : (isBass ? [20, 23, 19, 22, 18, 21, 17] : [34, 37, 33, 36, 32, 35, 31]);

        for (var i = 0; i < count; i++)
        {
            var y = bottomLineY + (diatonics[i] - bottomStaffDiatonic) * stepHeight;
            DrawText(sb, "F1", 7, startX + i * 4.5, y - 2.5, symbol);
        }

        return count * 4.5 + 3.0;
    }

    private static void DrawTie(StringBuilder sb, double left, double right, double noteY)
    {
        if (right <= left) return;
        var y = noteY - 4;
        var third = (right - left) / 3;
        sb.AppendLine("0.6 w 0 0 0 RG");
        sb.AppendLine(FormattableString.Invariant(
            $"{left:F2} {y:F2} m {left + third:F2} {y - 4:F2} {right - third:F2} {y - 4:F2} {right:F2} {y:F2} c S"));
    }

    private static void DrawRest(StringBuilder sb, double x, double bottom, PdfEvent rest)
    {
        sb.AppendLine("0 0 0 rg 0 0 0 RG 0.9 w");
        var middle = bottom + 2 * LineSpacing;
        if (rest.Figure is "whole" or "half")
        {
            var y = rest.Figure == "whole" ? middle + LineSpacing - 3 : middle;
            sb.AppendLine(FormattableString.Invariant($"{x - 3:F2} {y:F2} 6 3 re f"));
        }
        else if (rest.Flags > 0)
        {
            AppendLine(sb, x + 2, middle + 7, x - 2, middle - 2 - 3 * rest.Flags);
            for (var index = 0; index < rest.Flags; index++)
                DrawNoteHead(sb, x - index, middle + 6 - 4 * index, false);
        }
        else
        {
            AppendLine(sb, x - 1, middle + 8, x + 3, middle + 2);
            AppendLine(sb, x + 3, middle + 2, x - 2, middle - 2);
            AppendLine(sb, x - 2, middle - 2, x + 2, middle - 7);
        }
        if (rest.Dotted) DrawText(sb, "F1", 9, x + 5, middle, ".");
    }

    private static void DrawChordOrNote(
        StringBuilder sb,
        double x,
        double bottomLineY,
        PdfEvent note,
        bool isBass,
        int fifths = 0,
        IReadOnlyDictionary<int, int>? keyAccidentals = null,
        Dictionary<int, int>? octaveAccidentals = null)
    {
        // Referência diatônica da 1ª linha da pauta: E4 (28+2=30) em Sol; G2 (14+4=18) em Fá.
        var bottomStaffDiatonic = isBass ? 18 : 30;
        var stepHeight = LineSpacing / 2.0; // cada grau diatônico = meio espaço = 3 pt
        var isHollow = note.Figure is null ? note.DurationTicks >= 8 : note.Figure is "whole" or "half";
        var preferFlats = fifths < 0;

        var minY = double.MaxValue;
        var maxY = double.MinValue;

        foreach (var midi in note.Midis)
        {
            var octave = (midi / 12) - 1;
            var (diatonicInOctave, alter) = preferFlats
                ? FlatChromaticMap[midi % 12]
                : (ChromaticMap[midi % 12].DiatonicStep, ChromaticMap[midi % 12].Sharp ? 1 : 0);
            var absDiatonic = (octave * 7) + diatonicInOctave;
            var offsetSteps = absDiatonic - bottomStaffDiatonic;
            var y = bottomLineY + offsetSteps * stepHeight;

            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);

            // Linhas suplementares abaixo ou acima da pauta
            if (offsetSteps <= -2)
            {
                sb.AppendLine("0.6 w 0 0 0 RG");
                for (var s = -2; s >= offsetSteps; s -= 2)
                {
                    var ly = bottomLineY + s * stepHeight;
                    AppendLine(sb, x - 6.0, ly, x + 6.0, ly);
                }
            }
            else if (offsetSteps >= 10)
            {
                sb.AppendLine("0.6 w 0 0 0 RG");
                for (var s = 10; s <= offsetSteps; s += 2)
                {
                    var ly = bottomLineY + s * stepHeight;
                    AppendLine(sb, x - 6.0, ly, x + 6.0, ly);
                }
            }

            var expectedAlter = octaveAccidentals is not null && octaveAccidentals.TryGetValue(absDiatonic, out var octaveAlter)
                ? octaveAlter
                : keyAccidentals is not null && keyAccidentals.TryGetValue(diatonicInOctave, out var keyAlter)
                    ? keyAlter
                    : 0;
            if (alter != expectedAlter)
            {
                if (octaveAccidentals is not null)
                    octaveAccidentals[absDiatonic] = alter;
                if (alter == 1)
                    DrawText(sb, "F1", 8, x - 9.5, y - 3.0, "#");
                else if (alter == -1)
                    DrawText(sb, "F1", 8, x - 9.5, y - 3.0, "b");
                else
                {
                    sb.AppendLine("0.6 w 0 0 0 RG");
                    AppendLine(sb, x - 8.5, y - 2.0, x - 8.5, y + 4.0);
                    AppendLine(sb, x - 6.0, y - 4.0, x - 6.0, y + 2.0);
                    AppendLine(sb, x - 8.5, y + 1.5, x - 6.0, y + 2.0);
                    AppendLine(sb, x - 8.5, y - 2.0, x - 6.0, y - 1.5);
                }
            }

            DrawNoteHead(sb, x, y, isHollow);
            if (note.Dotted) DrawText(sb, "F1", 9, x + 5.0, y - 1.0, ".");
        }

        // Haste (exceto semibreve >= 16 ticks)
        if (note.Stem != "none" && (note.Figure is null ? note.DurationTicks < 16 : note.Figure != "whole") && minY <= maxY)
        {
            var middleLineY = bottomLineY + 2 * LineSpacing;
            var stemUp = note.Stem is "up" || (note.Stem is null && ((minY + maxY) * 0.5) < middleLineY);
            sb.AppendLine("0.75 w 0 0 0 RG");
            if (stemUp)
                AppendLine(sb, x + 3.2, minY, x + 3.2, maxY + 21.0);
            else
                AppendLine(sb, x - 3.2, maxY, x - 3.2, minY - 21.0);
            for (var flag = 0; flag < note.Flags; flag++)
            {
                var stemX = x + (stemUp ? 3.2 : -3.2);
                var tip = stemUp ? maxY + 21.0 - 4.0 * flag : minY - 21.0 + 4.0 * flag;
                AppendLine(sb, stemX, tip, stemX + 5, tip + (stemUp ? -6 : 6));
            }
        }
    }

    private static void DrawNoteHead(StringBuilder sb, double cx, double cy, bool hollow)
    {
        const double rx = 3.4;
        const double ry = 2.4;
        const double k = 0.55228475;
        var ox = rx * k;
        var oy = ry * k;

        sb.AppendLine(hollow ? "0.9 w 0 0 0 RG" : "0 0 0 rg");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{cx + rx:F2} {cy:F2} m"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{cx + rx:F2} {cy + oy:F2} {cx + ox:F2} {cy + ry:F2} {cx:F2} {cy + ry:F2} c"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{cx - ox:F2} {cy + ry:F2} {cx - rx:F2} {cy + oy:F2} {cx - rx:F2} {cy:F2} c"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{cx - rx:F2} {cy - oy:F2} {cx - ox:F2} {cy - ry:F2} {cx:F2} {cy - ry:F2} c"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{cx + ox:F2} {cy - ry:F2} {cx + rx:F2} {cy - oy:F2} {cx + rx:F2} {cy:F2} c"));
        sb.AppendLine(hollow ? "S" : "f");
    }

    private static void AppendLine(StringBuilder sb, double x1, double y1, double x2, double y2) =>
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{x1:F2} {y1:F2} m {x2:F2} {y2:F2} l S"));

    private static void DrawText(StringBuilder sb, string fontAlias, int size, double x, double y, string text)
    {
        sb.AppendLine("0 0 0 rg");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"BT /{fontAlias} {size} Tf {x:F2} {y:F2} Td ({EscapePdfText(text)}) Tj ET"));
    }

    private static string EscapePdfText(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            var ascii = ch switch
            {
                'á' or 'à' or 'ã' or 'â' => 'a',
                'Á' or 'À' or 'Ã' or 'Â' => 'A',
                'é' or 'ê' => 'e',
                'É' or 'Ê' => 'E',
                'í' => 'i',
                'Í' => 'I',
                'ó' or 'ô' or 'õ' => 'o',
                'Ó' or 'Ô' or 'Õ' => 'O',
                'ú' => 'u',
                'Ú' => 'U',
                'ç' => 'c',
                'Ç' => 'C',
                _ => ch <= 126 && ch >= 32 ? ch : '?'
            };

            if (ascii is '(' or ')' or '\\')
                sb.Append('\\');
            sb.Append(ascii);
        }
        return sb.ToString();
    }

    private static byte[] AssemblePdfDocument(List<string> pageStreams)
    {
        using var ms = new MemoryStream();
        using var writer = new StreamWriter(ms, Encoding.ASCII, leaveOpen: true);

        // Objetos: 1=Catalog, 2=Pages, 3=Helvetica, 4=Helvetica-Bold, 5..=Pages + Contents
        var offsets = new List<long> { 0 };
        writer.Write("%PDF-1.4\n");
        writer.Flush();
        ms.Write(new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' });

        void BeginObj(int id)
        {
            writer.Flush();
            offsets.Add(ms.Position);
            writer.Write($"{id} 0 obj\n");
        }

        var pageIds = Enumerable.Range(0, pageStreams.Count).Select(i => 5 + i * 2).ToArray();

        BeginObj(1);
        writer.Write("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        BeginObj(2);
        var kids = string.Join(" ", pageIds.Select(id => $"{id} 0 R"));
        writer.Write($"<< /Type /Pages /Kids [ {kids} ] /Count {pageIds.Length} >>\nendobj\n");

        BeginObj(3);
        writer.Write("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj\n");

        BeginObj(4);
        writer.Write("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>\nendobj\n");

        for (var i = 0; i < pageStreams.Count; i++)
        {
            var pageObjId = 5 + i * 2;
            var contentObjId = pageObjId + 1;
            var streamData = pageStreams[i];
            var byteLen = Encoding.ASCII.GetByteCount(streamData);

            BeginObj(pageObjId);
            writer.Write(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth:F0} {PageHeight:F0}] " +
                $"/Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {contentObjId} 0 R >>\nendobj\n"));

            BeginObj(contentObjId);
            writer.Write($"<< /Length {byteLen} >>\nstream\n{streamData}endstream\nendobj\n");
        }

        writer.Flush();
        var xrefPos = ms.Position;
        writer.Write($"xref\n0 {offsets.Count}\n");
        writer.Write("0000000000 65535 f \n");
        for (var i = 1; i < offsets.Count; i++)
            writer.Write($"{offsets[i]:D10} 00000 n \n");

        writer.Write($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
        writer.Flush();
        return ms.ToArray();
    }
}
