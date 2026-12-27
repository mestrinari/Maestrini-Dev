using System.Text;
namespace MaestriniDev.Services.MusicTutor;
public static partial class SheetMusicPdfExporter
{
    internal static byte[] CreateReviewReport(string title, TrackEventReview review, StemWaveform? wave, KaraokeLyricsDocument? lyrics)
    {
        MusicEventReview.Validate(review);
        var pages = new List<string>(); var page = new StringBuilder(); double y = 0;
        void Text(string text, double x, double at, int size = 9, bool bold = false)
        {
            var escaped = new StringBuilder();
            foreach (var c in text.Replace('\n', ' ').Replace('\r', ' '))
            {
                if (c is '(' or ')' or '\\') escaped.Append('\\').Append(c);
                else if (c is >= ' ' and <= '~') escaped.Append(c);
                else if (c is >= '\u00A0' and <= '\u00FF') escaped.Append('\\').Append(Convert.ToString(c, 8)!.PadLeft(3, '0'));
                else escaped.Append('?');
            }
            page.AppendLine(FormattableString.Invariant($"0 0 0 rg BT /{(bold ? "F2" : "F1")} {size} Tf {x:0.##} {at:0.##} Td ({escaped}) Tj ET"));
        }
        void NewPage(string section)
        {
            if (page.Length > 0) { Text($"Panda | Revisão musical | {pages.Count + 1}", 42, 30, 8); pages.Add(page.ToString()); }
            page = new StringBuilder(); double headingY = 800;
            foreach (var heading in Wrap(title.Length > 144 ? title[..141] + "..." : title, 36)) { Text(heading, 42, headingY, 14, true); headingY -= 18; }
            Text(section, 42, headingY - 4, 10, true); Text($"Relógio: {review.TimeBase} | {review.Events.Count} eventos visíveis", 42, headingY - 20, 8); y = headingY - 45;
        }
        IEnumerable<string> Wrap(string text, int width)
        {
            text = text.Replace('\n', ' ').Replace('\r', ' '); if (text.Length == 0) { yield return ""; yield break; }
            while (text.Length > width) { var cut = text.LastIndexOf(' ', width - 1, width); if (cut < width / 2) cut = width; yield return text[..cut]; text = text[cut..].TrimStart(); } yield return text;
        }
        NewPage("Eventos e referência de áudio");
        var duration = Math.Max(0.001, wave?.Duration ?? review.Events.Select(e => e.End).DefaultIfEmpty(1).Max());
        for (double start = 0; start < duration; start += 15)
        {
            if (y < 240) NewPage("Eventos e referência de áudio (continuação)");
            var end = Math.Min(duration, start + 15); var span = Math.Max(0.001, end - start); var top = y;
            Text(FormattableString.Invariant($"{start:0.000} - {end:0.000} s"), 42, top, 10, true);
            double X(double time) => 42 + Math.Clamp((time - start) / span, 0, 1) * 511;
            page.AppendLine(FormattableString.Invariant($"0.85 0.88 0.92 RG 0.5 w 42 {top - 62:0.##} m 553 {top - 62:0.##} l S"));
            var visible = review.Events.Where(e => e.Start < end && e.End > start).ToArray();
            var notes = visible.Where(e => e.Kind == "note").ToArray(); var min = notes.Select(n => n.Midi ?? 60).DefaultIfEmpty(48).Min() - 1; var max = notes.Select(n => n.Midi ?? 60).DefaultIfEmpty(72).Max() + 1;
            foreach (var item in visible)
            {
                var x = X(item.Start); var width = Math.Max(1, X(item.End) - x);
                var at = item.Kind switch { "note" => top - 55 + ((item.Midi ?? 60) - min) / Math.Max(1, max - min) * 32, "chord" => top - 82, "word" => top - 103, _ => top - 60 };
                var color = item.Kind switch { "chord" => "0.9 0.77 0.4", "word" => "0.75 0.86 0.96", "beat" => "0.95 0.6 0.45", _ => "0.6 0.8 0.94" };
                page.AppendLine(FormattableString.Invariant($"{color} rg {x:0.##} {at:0.##} {width:0.##} {(item.Kind == "beat" ? 44 : 13)} re f"));
                var chars = Math.Max(0, (int)(width / 4.5) - 1); if (chars > 0 && item.Kind != "beat") Text(item.Label.Length > chars ? item.Label[..chars] : item.Label, x + 1, at + 3, 7);
            }
            if (wave is not null)
            {
                page.AppendLine("0.25 0.45 0.65 RG 0.6 w");
                var from = (int)(start / duration * wave.Peaks.Length); var to = Math.Min(wave.Peaks.Length, (int)Math.Ceiling(end / duration * wave.Peaks.Length));
                for (var i = from; i < to; i += Math.Max(1, (to - from) / 511))
                {
                    var x = X((i + 0.5) / wave.Peaks.Length * duration); var peak = wave.Peaks[i];
                    page.AppendLine(FormattableString.Invariant($"{x:0.##} {top - 132 + peak.Minimum * 11:0.##} m {x:0.##} {top - 132 + peak.Maximum * 11:0.##} l S"));
                }
            }
            Text("Notas: azul | Acordes: ocre | Palavras: azul-claro | Batidas: coral", 42, top - 159, 7); y -= 189;
        }
        void TablePage(bool fresh = true) { if (fresh) NewPage("Tabela dos eventos visíveis"); else { Text("Tabela dos eventos visíveis", 42, y, 11, true); y -= 22; } Text("Início / fim (s)", 42, y, 9, true); Text("Tipo", 132, y, 9, true); Text("Conteúdo", 192, y, 9, true); Text("Referência / revisão", 365, y, 9, true); y -= 20; }
        TablePage(y < 200);
        foreach (var item in review.Events)
        {
            var labels = Wrap(item.Label, 20).ToArray(); var refs = Wrap((string.IsNullOrWhiteSpace(item.LyricText) ? "" : item.LyricText + " | ") + (item.Reviewed ? "Revisado" : "Pendente"), 22).ToArray();
            for (var i = 0; i < Math.Max(labels.Length, refs.Length); i++)
            {
                if (y < 65) TablePage();
                if (i == 0) { Text(FormattableString.Invariant($"{item.Start:0.000} / {item.End:0.000}"), 42, y, 8); Text(item.Kind switch { "note" => "Nota", "chord" => "Acorde", "word" => "Palavra", _ => "Batida" }, 132, y, 8); }
                if (i < labels.Length) Text(labels[i], 192, y); if (i < refs.Length) Text(refs[i], 365, y); y -= 14;
            }
            y -= 5;
        }
        if (lyrics is not null)
        {
            if (y < 140) NewPage("Letra de referência"); else { y -= 15; Text("Letra de referência", 42, y, 11, true); y -= 25; }
            foreach (var line in lyrics.Lines) foreach (var text in Wrap(line.Text, 48)) { if (y < 65) NewPage("Letra de referência (continuação)"); Text(text, 42, y, 11); y -= 20; }
        }
        Text($"Panda | Revisão musical | {pages.Count + 1}", 42, 30, 8); pages.Add(page.ToString()); return AssemblePdfDocument(pages);
    }
}
