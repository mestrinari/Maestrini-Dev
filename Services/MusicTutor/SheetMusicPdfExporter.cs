using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace MaestriniDev.Services.MusicTutor;

/// <summary>
/// Gera partitura vetorial em PDF 1.4 (A4) diretamente a partir da transcrição polifônica,
/// sem dependências externas ou bibliotecas de terceiros.
/// </summary>
public static class SheetMusicPdfExporter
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

    // Índice diatônico (C=0..B=6) e flag de sustenido para cada semitom (0..11)
    private static readonly (int DiatonicStep, bool Sharp)[] ChromaticMap =
    [
        (0, false), (0, true), (1, false), (1, true),
        (2, false), (3, false), (3, true), (4, false),
        (4, true), (5, false), (5, true), (6, false)
    ];

    private sealed record PdfEvent(int TickInMeasure, int DurationTicks, int[] Midis, string? ChordSymbol);

    public static void ExportToFile(
        string outputPath,
        TranscriptionResult transcription,
        string instrumentName = "Violão / Guitarra",
        HarmonicSummary? harmony = null,
        int tempoBpm = 120)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        var bytes = ExportToBytes(transcription, instrumentName, harmony, tempoBpm);
        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllBytes(outputPath, bytes);
    }

    public static byte[] ExportToBytes(
        TranscriptionResult transcription,
        string instrumentName = "Violão / Guitarra",
        HarmonicSummary? harmony = null,
        int tempoBpm = 120)
    {
        ArgumentNullException.ThrowIfNull(transcription);
        if (tempoBpm is < 30 or > 280)
            throw new ArgumentOutOfRangeException(nameof(tempoBpm), "BPM deve estar entre 30 e 280.");

        var cleanInstrument = string.IsNullOrWhiteSpace(instrumentName) ? "Violão / Guitarra" : instrumentName.Trim();
        var isBass = cleanInstrument.Contains("bass", StringComparison.OrdinalIgnoreCase)
                  || cleanInstrument.Contains("baixo", StringComparison.OrdinalIgnoreCase);

        var measures = BuildMeasureEvents(transcription, harmony, tempoBpm);
        var pageStreams = RenderPages(measures, cleanInstrument, isBass, harmony, tempoBpm);
        return AssemblePdfDocument(pageStreams);
    }

    private static List<List<PdfEvent>> BuildMeasureEvents(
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

        return measures;
    }

    private static List<string> RenderPages(
        List<List<PdfEvent>> measures,
        string instrumentName,
        bool isBass,
        HarmonicSummary? harmony,
        int tempoBpm)
    {
        var pages = new List<string>();
        var measuresPerPage = MeasuresPerSystem * SystemsPerPage;
        var totalPages = Math.Max(1, (int)Math.Ceiling(measures.Count / (double)measuresPerPage));

        for (var pageIdx = 0; pageIdx < totalPages; pageIdx++)
        {
            var sb = new StringBuilder();
            DrawHeader(sb, instrumentName, harmony, tempoBpm, pageIdx + 1, totalPages);

            var startMeasure = pageIdx * measuresPerPage;
            var endMeasure = Math.Min(measures.Count, startMeasure + measuresPerPage);

            for (var sys = 0; sys < SystemsPerPage; sys++)
            {
                var sysStart = startMeasure + sys * MeasuresPerSystem;
                if (sysStart >= endMeasure)
                    break;

                var sysCount = Math.Min(MeasuresPerSystem, endMeasure - sysStart);
                var bottomLineY = PageHeight - 135.0 - sys * 112.0;
                DrawSystem(sb, measures, sysStart, sysCount, bottomLineY, isBass);
            }

            pages.Add(sb.ToString());
        }

        return pages;
    }

    private static void DrawHeader(
        StringBuilder sb,
        string instrumentName,
        HarmonicSummary? harmony,
        int tempoBpm,
        int pageNum,
        int totalPages)
    {
        DrawText(sb, "F2", 16, MarginLeft, PageHeight - 46, $"Maestrini Dev - Partitura ({instrumentName})");

        var keyLabel = harmony?.EstimatedKey is not null ? $" | Tonalidade: {harmony.EstimatedKey}" : "";
        var subtitle = string.Create(CultureInfo.InvariantCulture,
            $"Compasso: 4/4 | Andamento: {tempoBpm} BPM{keyLabel} | Pagina {pageNum}/{totalPages}");
        DrawText(sb, "F1", 10, MarginLeft, PageHeight - 64, subtitle);
    }

    private static void DrawSystem(
        StringBuilder sb,
        List<List<PdfEvent>> measures,
        int firstMeasureIndex,
        int countInSystem,
        double bottomLineY,
        bool isBass)
    {
        // 5 linhas da pauta
        sb.AppendLine("0.6 w 0 0 0 RG");
        for (var line = 0; line < 5; line++)
        {
            var y = bottomLineY + line * LineSpacing;
            AppendLine(sb, MarginLeft, y, MarginLeft + StaffWidth, y);
        }

        // Clave + fórmula 4/4 na abertura do sistema
        var clefLeft = MarginLeft + 6.0;
        DrawText(sb, "F2", 14, clefLeft, bottomLineY + 6.0, isBass ? "F" : "G");
        DrawText(sb, "F2", 9, clefLeft + 15.0, bottomLineY + 13.0, "4");
        DrawText(sb, "F2", 9, clefLeft + 15.0, bottomLineY + 2.0, "4");

        var usableLeft = MarginLeft + 34.0;
        var measureWidth = (MarginLeft + StaffWidth - usableLeft) / MeasuresPerSystem;

        // Barra inicial
        AppendLine(sb, MarginLeft, bottomLineY, MarginLeft, bottomLineY + 4 * LineSpacing);

        for (var m = 0; m < countInSystem; m++)
        {
            var measureLeft = usableLeft + m * measureWidth;
            var measureRight = measureLeft + measureWidth;
            var measureIndex = firstMeasureIndex + m;

            DrawText(sb, "F1", 8, measureLeft + 2.0, bottomLineY + 4 * LineSpacing + 6.0,
                (measureIndex + 1).ToString(CultureInfo.InvariantCulture));

            var events = measures[measureIndex];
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
                foreach (var ev in events)
                {
                    var x = measureLeft + 12.0 + (ev.TickInMeasure / (double)MeasureTicks) * (measureWidth - 22.0);
                    if (!string.IsNullOrWhiteSpace(ev.ChordSymbol))
                    {
                        DrawText(sb, "F2", 9, x - 4.0, bottomLineY + 4 * LineSpacing + 18.0, ev.ChordSymbol);
                    }
                    DrawChordOrNote(sb, x, bottomLineY, ev.Midis, ev.DurationTicks, isBass);
                }
            }

            // Barra de compasso
            var isFinal = measureIndex == measures.Count - 1;
            sb.AppendLine(isFinal ? "1.4 w" : "0.7 w");
            AppendLine(sb, measureRight, bottomLineY, measureRight, bottomLineY + 4 * LineSpacing);
        }
    }

    private static void DrawChordOrNote(
        StringBuilder sb,
        double x,
        double bottomLineY,
        int[] midis,
        int durationTicks,
        bool isBass)
    {
        // Referência diatônica da 1ª linha da pauta: E4 (28+2=30) em Sol; G2 (14+4=18) em Fá.
        var bottomStaffDiatonic = isBass ? 18 : 30;
        var stepHeight = LineSpacing / 2.0; // cada grau diatônico = meio espaço = 3 pt
        var isHollow = durationTicks >= 8;

        var minY = double.MaxValue;
        var maxY = double.MinValue;

        foreach (var midi in midis)
        {
            var octave = (midi / 12) - 1;
            var (diatonicInOctave, isSharp) = ChromaticMap[midi % 12];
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

            if (isSharp)
                DrawText(sb, "F1", 8, x - 9.5, y - 3.0, "#");

            DrawNoteHead(sb, x, y, isHollow);
        }

        // Haste (exceto semibreve >= 16 ticks)
        if (durationTicks < 16 && minY <= maxY)
        {
            var middleLineY = bottomLineY + 2 * LineSpacing;
            var stemUp = ((minY + maxY) * 0.5) < middleLineY;
            sb.AppendLine("0.75 w 0 0 0 RG");
            if (stemUp)
                AppendLine(sb, x + 3.2, minY, x + 3.2, maxY + 21.0);
            else
                AppendLine(sb, x - 3.2, maxY, x - 3.2, minY - 21.0);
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
        writer.Write("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n");

        BeginObj(4);
        writer.Write("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>\nendobj\n");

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
