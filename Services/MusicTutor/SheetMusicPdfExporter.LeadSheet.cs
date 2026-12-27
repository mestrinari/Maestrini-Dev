using System.Globalization;
using System.Text;

namespace MaestriniDev.Services.MusicTutor;

internal sealed record LeadPrintLayout(IReadOnlyDictionary<int, double> Positions, double RequiredWidth);
public static partial class SheetMusicPdfExporter
{
    private static double LeadWidth(string text, double size)
    {
        const string upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ", lower = "abcdefghijklmnopqrstuvwxyz";
        double[] uw = [722,722,722,722,667,611,778,778,278,556,722,611,833,722,778,667,778,722,667,611,722,667,944,667,667,611];
        double[] lw = [556,611,556,611,556,333,611,611,278,278,556,278,889,611,611,611,611,389,556,333,611,556,778,556,556,500];
        double width = 0;
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            var ui = upper.IndexOf(c); var li = lower.IndexOf(c);
            width += ui >= 0 ? uw[ui] : li >= 0 ? lw[li] : char.IsDigit(c) ? 556 : " .,:;!'|/".Contains(c) ? 278 : "-()".Contains(c) ? 333 : c is 'æ' or 'Æ' or 'œ' or 'Œ' ? 1000 : 600;
        }
        return width / 1000 * size;
    }
    private static void LeadText(StringBuilder sb, string text, double x, double y, int size = 9, bool bold = false)
    {
        var escaped = new StringBuilder();
        foreach (var c in text.Replace('\n', ' ').Replace('\r', ' '))
        {
            if (c is '(' or ')' or '\\') escaped.Append('\\').Append(c);
            else if (c is >= ' ' and <= '~') escaped.Append(c);
            else if (c is >= '\u00A0' and <= '\u00FF') escaped.Append('\\').Append(Convert.ToString(c, 8)!.PadLeft(3, '0'));
            else escaped.Append('?');
        }
        sb.AppendLine(FormattableString.Invariant($"0 0 0 rg BT /{(bold ? "F2" : "F1")} {size} Tf {x:0.##} {y:0.##} Td ({escaped}) Tj ET"));
    }
    internal static LeadPrintLayout LayoutTimedLabels(int start, int end, IEnumerable<(int Tick, string Text, int Size)> labels, double left, double width, double minimumGap = 6)
    {
        var columns = labels.Where(l => l.Tick >= start && l.Tick < end).GroupBy(l => l.Tick)
            .Select(g => (Tick: g.Key, Width: Math.Max(9, g.Max(v => LeadWidth(v.Text, v.Size))))).OrderBy(v => v.Tick).ToArray();
        if (columns.Length == 0) return new(new Dictionary<int, double>(), 24);
        var gaps = columns.Zip(columns.Skip(1), (a, b) => (a.Width + b.Width) / 2 + minimumGap).ToArray();
        var firstPad = Math.Max(9, columns[0].Width / 2 + 2); var lastPad = Math.Max(9, columns[^1].Width / 2 + 2);
        var required = firstPad + lastPad + gaps.Sum(); var slack = Math.Max(0, width - required);
        var result = new Dictionary<int, double>(); var at = left + firstPad + slack * (columns[0].Tick - start) / Math.Max(1, end - start);
        result[columns[0].Tick] = at;
        for (var i = 1; i < columns.Length; i++)
        { at += gaps[i - 1] + slack * (columns[i].Tick - columns[i - 1].Tick) / Math.Max(1, end - start); result[columns[i].Tick] = at; }
        return new(result, required);
    }
    private static IEnumerable<(int Tick, string Text, int Size)> LeadLabels(LeadBar bar, int font)
    {
        foreach (var group in bar.Symbols.GroupBy(s=>s.Tick)) yield return (group.Key, new string(' ',Math.Max(2,group.Count()*2)), 10);
        foreach (var chord in bar.Chords) yield return (chord.Tick, chord.Text, 11);
        foreach (var group in bar.Lyrics.GroupBy(l=>l.Tick)) yield return (group.Key, string.Join(" ",group.Select(l=>l.Text)), font);
    }
    private static IReadOnlyList<LeadBar> PrintableLeadBars(ReviewedLeadSheet sheet)
    {
        var output = new List<LeadBar>();
        IEnumerable<LeadSymbol> Clip(LeadSymbol symbol, int start, int end)
        {
            var at = Math.Max(start, symbol.Tick); var until = Math.Min(end, symbol.Tick + symbol.Duration);
            var parts = new List<(int Tick, int Duration, string Figure, int Flags, bool Dot, bool Triplet)>();
            while (at < until)
            {
                var available = until - at;
                var normal = new[] { (96,"whole",0,false,false),(72,"half",0,true,false),(48,"half",0,false,false),(36,"quarter",0,true,false),(24,"quarter",0,false,false),(18,"eighth",1,true,false),(12,"eighth",1,false,false),(9,"16th",2,true,false),(6,"16th",2,false,false),(3,"32nd",3,false,false) };
                var value = normal.FirstOrDefault(v => v.Item1 <= available && (available % 3 == 0 || v.Item1 % 24 == 0));
                if (value.Item1 == 0) value = new[] { (64,"whole",0,false,true),(32,"half",0,false,true),(16,"quarter",0,false,true),(8,"eighth",1,false,true),(4,"16th",2,false,true),(2,"32nd",3,false,true),(1,"64th",4,false,true) }.First(v => v.Item1 <= available);
                parts.Add((at,value.Item1,value.Item2,value.Item3,value.Item4,value.Item5)); at += value.Item1;
            }
            for (var i = 0; i < parts.Count; i++) { var part = parts[i]; yield return symbol with { Tick = part.Tick, Duration = part.Duration, Figure = part.Figure, Flags = part.Flags, Dotted = part.Dot, Triplet = part.Triplet,
                TieIn = symbol.Midi is not null && (symbol.TieIn || symbol.Tick < start || i > 0), TieOut = symbol.Midi is not null && (symbol.TieOut || symbol.Tick + symbol.Duration > end || i + 1 < parts.Count) }; }
        }
        void Add(LeadBar bar, int depth)
        {
            if (LayoutTimedLabels(bar.StartTick, bar.StartTick + bar.Ticks, LeadLabels(bar, 6), 0, 0, minimumGap: 2).RequiredWidth <= StaffWidth - 59 || depth >= 16) { output.Add(bar); return; }
            var times = LeadLabels(bar, 6).Select(l => l.Tick).Distinct().Order().ToArray();
            if (times.Length < 2) { output.Add(bar); return; }
            var cut = times[times.Length / 2];
            if (cut <= bar.StartTick || cut >= bar.StartTick + bar.Ticks) { output.Add(bar); return; }
            LeadBar Part(int start, int end, bool continuation) => new(bar.Number, start, end - start,
                bar.Symbols.Where(n => n.Tick < end && n.Tick + n.Duration > start).SelectMany(n => Clip(n,start,end)).ToArray(),
                bar.Chords.Where(c => c.Tick >= start && c.Tick < end).ToArray(), bar.Lyrics.Where(l => l.Tick >= start && l.Tick < end).ToArray(), continuation);
            Add(Part(bar.StartTick,cut,bar.Continuation),depth+1); Add(Part(cut,bar.StartTick+bar.Ticks,true),depth+1);
        }
        foreach (var bar in sheet.Bars) Add(bar,0);
        return output;
    }
    internal static IReadOnlyList<LeadSymbol[]> LeadBeamGroups(LeadBar bar,int numerator,int denominator)
    {
        var groups=new List<LeadSymbol[]>();var run=new List<LeadSymbol>();var beat=denominator==8&&numerator%3==0?36:24;
        var singleTicks=bar.Symbols.Where(n=>n.Midi is not null).GroupBy(n=>n.Tick).Where(g=>g.Count()==1).Select(g=>g.Key).ToHashSet();
        void Flush(){if(run.Count>1)groups.Add(run.ToArray());run.Clear();}
        foreach(var note in bar.Symbols.OrderBy(n=>n.Tick))
        {
            if(note.Midi is null||note.Flags<1||note.Duration>12||!singleTicks.Contains(note.Tick)){Flush();continue;}
            if(run.Count>0&&(run[^1].Tick+run[^1].Duration!=note.Tick||(run[^1].Tick-bar.StartTick)/beat!=(note.Tick-bar.StartTick)/beat))Flush();
            run.Add(note);
        }
        Flush();return groups;
    }
    internal static byte[] ExportReviewedLeadSheet(ReviewedLeadSheet sheet, List<string>? previewPages = null, List<LeadPreviewHit>? hits = null)
    {
        var printBars = PrintableLeadBars(sheet);
        var pages = new List<string>(); var sb = new StringBuilder(); var row = 0; var barIndex = 0; const int lyricFont = 9;
        var lyricIndices = sheet.Lyrics.Select((l, i) => (l.Id, i)).ToDictionary(x => x.Id, x => x.i);
        void NewPage()
        {
            if (sb.Length > 0) { LeadText(sb, $"Panda | Eventos revisados | {pages.Count + 1}", 42, 28, 8); pages.Add(sb.ToString()); }
            sb = new StringBuilder(); row = 0; LeadHeader(sb, sheet, "Melodia vocal, sílabas e acordes");
        }
        var relativeNotes = printBars.SelectMany(b => b.Symbols).Where(n => n.Midi is not null).Select(n => NoteY(n.Midi!.Value, 0, false, sheet.Options.PreferFlats)).ToArray();
        var lyricOffset = Math.Min(-34, relativeNotes.DefaultIfEmpty(0).Min() - 22);
        var chordOffset = Math.Max(40, relativeNotes.DefaultIfEmpty(0).Max() + 16); var measureOffset = chordOffset + 15;
        var rowHeight = Math.Max(124, chordOffset + 20 - lyricOffset + 32); var firstBottom = 724 - measureOffset;
        var rowsPerPage = Math.Clamp((int)Math.Floor((firstBottom + lyricOffset - 60) / rowHeight) + 1, 1, 6);
        NewPage();
        while (barIndex < printBars.Count)
        {
            if (row == rowsPerPage) NewPage();
            var count = 0; var needed = new List<double>(); var available = StaffWidth - 47;
            while (count < sheet.Options.BarsPerSystem && barIndex + count < printBars.Count)
            {
                var b = printBars[barIndex + count]; var need = Math.Max(88, LayoutTimedLabels(b.StartTick, b.StartTick + b.Ticks, LeadLabels(b, lyricFont), 0, 0).RequiredWidth + 12);
                if (count > 0 && needed.Sum() + need > available) break;
                needed.Add(need); count++; if (needed.Sum() >= available) break;
            }
            var bottom = firstBottom - row * rowHeight; var left = MarginLeft + 47;
            sb.AppendLine("0 0 0 RG 0.55 w"); for (var line = 0; line < 5; line++) AppendLine(sb, MarginLeft, bottom + line * LineSpacing, 553, bottom + line * LineSpacing);
            DrawLeadClef(sb, MarginLeft + 4, bottom);
            LeadText(sb, sheet.Options.Numerator.ToString(CultureInfo.InvariantCulture), MarginLeft + 31, bottom + 13, 12, true);
            LeadText(sb, sheet.Options.Denominator.ToString(CultureInfo.InvariantCulture), MarginLeft + 31, bottom + 1, 12, true);
            AppendLine(sb, MarginLeft, bottom, MarginLeft, bottom + 24);
            var widths = needed.Select(n => n + Math.Max(0, available - needed.Sum()) / count).ToArray();
            if (needed.Sum() > available) widths[0] = available;
            for (var bi = 0; bi < count; bi++)
            {
                var bar = printBars[barIndex + bi]; var width = widths[bi];var firstHit=hits?.Count??0;
                var font = lyricFont;
                var layout = LayoutTimedLabels(bar.StartTick, bar.StartTick + bar.Ticks, LeadLabels(bar, font), left + 5, width - 10);
                while (layout.RequiredWidth > width - 10 && font > 6) { font--; layout = LayoutTimedLabels(bar.StartTick, bar.StartTick + bar.Ticks, LeadLabels(bar, font), left + 5, width - 10); }
                if (layout.RequiredWidth > width - 9 && sheet.Options.DetailedTiming == true) layout = LayoutTimedLabels(bar.StartTick, bar.StartTick + bar.Ticks, LeadLabels(bar, font), left + 5, width - 10, minimumGap: 2);
                if (layout.RequiredWidth > width - 9) throw new FormatException($"O compasso {bar.Number} está denso demais. Divida os vínculos longos da letra em sílabas ou refine a revisão.");
                double X(int tick) => layout.Positions.TryGetValue(tick, out var at) ? at : left + 8 + (tick - bar.StartTick) / (double)bar.Ticks * (width - 16);
                LeadText(sb, (bar.Number <= 0 ? "Anacruse" : bar.Number.ToString(CultureInfo.InvariantCulture)) + (bar.Continuation ? " cont." : ""), left + 2, bottom + measureOffset, 7);
                LeadText(sb,TimeSpan.FromSeconds(Math.Max(0,sheet.SecondsAt(bar.StartTick))).ToString(@"mm\:ss\.ff",CultureInfo.InvariantCulture),left+2,bottom+measureOffset+10,6);
                foreach (var chord in bar.Chords) hits?.Add(new(chord.Id, "chord", pages.Count, X(chord.Tick)-LeadWidth(chord.Text,11)/2-2, bottom+chordOffset-3, LeadWidth(chord.Text,11)+4, 16, sheet.SecondsAt(chord.Tick), sheet.SecondsAt(chord.EndTick)));
                foreach (var chord in bar.Chords) LeadText(sb, chord.Text, X(chord.Tick) - LeadWidth(chord.Text, 11) / 2, bottom + chordOffset, 11, true);
                double NoteX(LeadSymbol item)
                {
                    var peers=bar.Symbols.Where(n=>n.Tick==item.Tick&&n.Midi==item.Midi).ToArray();
                    return X(item.Tick)+(Array.IndexOf(peers,item)-(peers.Length-1)/2.0)*5;
                }
                var beamGroups=LeadBeamGroups(bar,sheet.Options.Numerator,sheet.Options.Denominator);
                var beamed=beamGroups.SelectMany(g=>g).ToHashSet();
                var accidentalState = new Dictionary<int, int>(); var key = BuildKeyAccidentalMap(0);
                var tuplets = new HashSet<int>();
                foreach (var item in bar.Symbols)
                {
                    if (item.Midi is int pitch) hits?.Add(new(item.SourceId, "note", pages.Count, NoteX(item)-7, NoteY(pitch,bottom,false,sheet.Options.PreferFlats)-6, 15, 12, sheet.SecondsAt(item.Tick), sheet.SecondsAt(item.Tick+item.Duration)));
                    var ev = new PdfEvent(item.Tick - bar.StartTick, item.Duration, item.Midi is int midi ? [midi] : [], null,
                        item.Dotted, item.Flags, Figure: item.Figure, Stem:beamed.Contains(item)?"none":null, IsRest: item.Midi is null);
                    if (item.Midi is null) DrawRest(sb, NoteX(item), bottom, ev);
                    else DrawChordOrNote(sb, NoteX(item), bottom, ev, false, sheet.Options.PreferFlats ? -1 : 0, key, accidentalState);
                    var unisons=bar.Symbols.Where(n=>n.Midi is not null&&n.Midi==item.Midi&&n.Tick==item.Tick).ToArray();
                    if(unisons.Length>1&&unisons[0]==item)LeadText(sb,$"x{unisons.Length}",X(item.Tick)+8,NoteY(item.Midi!.Value,bottom,false,sheet.Options.PreferFlats)+10,6);
                    if (item.Triplet && tuplets.Add((item.Tick - bar.StartTick) / 24))
                    {
                        var group = (item.Tick - bar.StartTick) / 24;
                        var members = bar.Symbols.Where(n => (n.Tick - bar.StartTick) / 24 == group).ToArray();
                        var from = X(members[0].Tick) - 4; var to = X(members[^1].Tick) + 8; var ty = bottom + Math.Max(29, chordOffset - 10);
                        sb.AppendLine("0 0 0 RG 0.5 w"); AppendLine(sb, from, ty - 1, from, ty + 2); AppendLine(sb, to, ty - 1, to, ty + 2);
                        AppendLine(sb, from, ty + 2, (from + to) / 2 - 4, ty + 2); AppendLine(sb, (from + to) / 2 + 4, ty + 2, to, ty + 2);
                        LeadText(sb, "3", (from + to) / 2 - 2, ty, 7);
                    }
                    if (item.Midi is int tiedMidi && item.TieOut)
                    {
                        var next = bar.Symbols.FirstOrDefault(n => n.Tick == item.Tick + item.Duration && n.SourceId == item.SourceId);
                        DrawTie(sb, NoteX(item) + 3, next is null ? left + width - 2 : X(next.Tick) - 4, NoteY(tiedMidi, bottom, false, sheet.Options.PreferFlats));
                    }
                    if (item.Midi is int incoming && item.TieIn && item.Tick == bar.StartTick)
                        DrawTie(sb, left, NoteX(item) - 4, NoteY(incoming, bottom, false, sheet.Options.PreferFlats));
                }
                foreach(var group in beamGroups)
                {
                    var up=group.Average(n=>NoteY(n.Midi!.Value,bottom,false,sheet.Options.PreferFlats))<bottom+2*LineSpacing;
                    var beamY=up?group.Max(n=>NoteY(n.Midi!.Value,bottom,false,sheet.Options.PreferFlats))+22:group.Min(n=>NoteY(n.Midi!.Value,bottom,false,sheet.Options.PreferFlats))-22;
                    double StemX(LeadSymbol n)=>NoteX(n)+(up?3.2:-3.2);
                    sb.AppendLine("0 0 0 RG 0.75 w");
                    foreach(var n in group)AppendLine(sb,StemX(n),NoteY(n.Midi!.Value,bottom,false,sheet.Options.PreferFlats),StemX(n),beamY);
                    sb.AppendLine("3 w");AppendLine(sb,StemX(group[0]),beamY,StemX(group[^1]),beamY);
                    for(var level=2;level<=group.Max(n=>n.Flags);level++)for(var ni=0;ni<group.Length;ni++)
                    {
                        var n=group[ni];if(n.Flags<level)continue;var y=beamY+(up?-4:4)*(level-1);
                        if(ni+1<group.Length&&group[ni+1].Flags>=level)AppendLine(sb,StemX(n),y,StemX(group[ni+1]),y);
                        else if(ni==0||group[ni-1].Flags<level)AppendLine(sb,StemX(n),y,StemX(n)+(ni+1<group.Length?5:-5),y);
                    }
                    sb.AppendLine("0.55 w");
                }
                for (var li = 0; li < bar.Lyrics.Count; li++)
                {
                    var lyric = bar.Lyrics[li]; var textWidth = LeadWidth(lyric.Text, font);
                    var peers=bar.Lyrics.Where(l=>l.Tick==lyric.Tick).ToArray();
                    var totalWidth=peers.Sum(l=>LeadWidth(l.Text,font))+Math.Max(0,peers.Length-1)*4;
                    var x=X(lyric.Tick)-totalWidth/2+peers.TakeWhile(l=>l.Id!=lyric.Id).Sum(l=>LeadWidth(l.Text,font)+4)+textWidth/2;
                    hits?.Add(new(lyric.Id, "lyric", pages.Count, x-textWidth/2-2, bottom+lyricOffset-3, textWidth+4, font+5, sheet.SecondsAt(lyric.Tick), sheet.SecondsAt(lyric.EndTick)));
                    LeadText(sb, lyric.Text, x - textWidth / 2, bottom + lyricOffset, font);
                    var globalIndex = lyricIndices[lyric.Id];
                    var next = globalIndex + 1 < sheet.Lyrics.Count ? sheet.Lyrics[globalIndex + 1] : null;
                    if (next?.JoinPrevious == true)
                    {
                        var right = next.Tick < bar.StartTick + bar.Ticks ? X(next.Tick) - LeadWidth(next.Text, font) / 2 : left + width - 3;
                        if (right - (x + textWidth / 2) > 7) LeadText(sb, "-", (x + textWidth / 2 + right) / 2 - 1, bottom + lyricOffset, font);
                    }
                    else if (lyric.EndTick > lyric.Tick + 24 && (next is null || next.Tick >= lyric.EndTick))
                    {
                        var right = lyric.EndTick >= bar.StartTick + bar.Ticks ? left + width - 5 : X(lyric.EndTick);
                        if (next is not null && next.Tick < bar.StartTick + bar.Ticks) right = Math.Min(right, X(next.Tick) - LeadWidth(next.Text, font) / 2 - 3);
                        if (right > x + textWidth / 2 + 8) AppendLine(sb, x + textWidth / 2 + 3, bottom + lyricOffset - 2, right, bottom + lyricOffset - 2);
                    }
                }
                AppendLine(sb, left + width, bottom, left + width, bottom + 24);
                if(hits is not null)
                {
                    var points=layout.Positions.Select(p=>new LeadTimePoint(p.Value,sheet.SecondsAt(p.Key))).Append(new(left+width-2,sheet.SecondsAt(bar.StartTick+bar.Ticks))).Prepend(new(left+2,sheet.SecondsAt(bar.StartTick))).OrderBy(p=>p.X).ToArray();
                    var lane=new LeadPreviewLane(left,842-bottom-measureOffset-18,width,measureOffset-lyricOffset+35,points);
                    for(var hi=firstHit;hi<hits.Count;hi++)hits[hi]=hits[hi] with{Lane=lane};
                }
                left += width;
            }
            if (barIndex + count == printBars.Count) { sb.AppendLine("1.5 w"); AppendLine(sb, 550, bottom, 550, bottom + 24); }
            barIndex += count; row++;
        }
        LeadText(sb, $"Panda | Eventos revisados | {pages.Count + 1}", 42, 28, 8); pages.Add(sb.ToString()); previewPages?.AddRange(pages); return AssemblePdfDocument(pages);
    }
    internal static byte[] ExportReviewedLyrics(ReviewedLeadSheet sheet, List<string>? previewPages = null, List<LeadPreviewHit>? hits = null)
    {
        if (sheet.Lyrics.Count == 0) throw new FormatException("Não há palavras ou vínculos de letra revisados para a cifra temporal.");
        var pages = new List<string>(); var sb = new StringBuilder(); var row = 0;
        void NewPage()
        { if (sb.Length > 0) { LeadText(sb, $"Panda | Letra com acordes | {pages.Count + 1}", 42, 28, 8); pages.Add(sb.ToString()); } sb = new StringBuilder(); row = 0; LeadHeader(sb, sheet, "Letra com acordes - espaçamento pelo tempo"); }
        NewPage();
        var barTicks = sheet.Options.Numerator * 96 / sheet.Options.Denominator;
        var total = sheet.Bars.Count * barTicks; var window = sheet.Options.BarsPerSystem * barTicks;
        void DrawRange(int start, int end)
        {
            var words = sheet.Lyrics.Where(l => l.Tick >= start && l.Tick < end).ToArray();
            var chords = sheet.Chords.Where(c => c.Tick >= start && c.Tick < end).ToArray();
            var carried = sheet.Chords.LastOrDefault(c => c.Tick < start && c.EndTick > start);
            var labels = words.GroupBy(w=>w.Tick).Select(g => (Tick:g.Key, Text:string.Join(" ",g.Select(w=>w.Text)), Size:12)).Concat(chords.Select(c => (c.Tick, c.Text, 12))).ToList();
            if (labels.Count == 0) return;
            if (carried is not null) labels.Add((start, $"({carried.Text})", 9));
            var layout = LayoutTimedLabels(start, end, labels, 44, 507);
            if (layout.RequiredWidth > 507)
            {
                var ticks = labels.Select(l => l.Tick).Distinct().Order().ToArray();
                if (ticks.Length < 2) throw new FormatException("Um vínculo de letra é longo demais. Divida o trecho em palavras ou sílabas na revisão.");
                var split = ticks[ticks.Length / 2]; DrawRange(start, split); DrawRange(split, end); return;
            }
            if (row == 7) NewPage();
            var y = 708 - row * 84.0;
            LeadText(sb, FormattableString.Invariant($"{sheet.SecondsAt(start):0.00} - {sheet.SecondsAt(end):0.00} s"), 42, y, 8);
            if (carried is not null) LeadText(sb, $"({carried.Text})", layout.Positions[start] - LeadWidth($"({carried.Text})", 9) / 2, y - 19, 9);
            var firstHit=hits?.Count??0;
            foreach (var chord in chords) hits?.Add(new(chord.Id,"chord",pages.Count,layout.Positions[chord.Tick]-LeadWidth(chord.Text,12)/2-2,y-22,LeadWidth(chord.Text,12)+4,17,sheet.SecondsAt(chord.Tick),sheet.SecondsAt(chord.EndTick)));
            if (carried is not null) hits?.Add(new(carried.Id,"chord",pages.Count,layout.Positions[start]-LeadWidth($"({carried.Text})",9)/2-2,y-22,LeadWidth($"({carried.Text})",9)+4,15,sheet.SecondsAt(start),sheet.SecondsAt(Math.Min(end,carried.EndTick))));
            double WordX(LeadSyllable word){var peers=words.Where(w=>w.Tick==word.Tick).ToArray();return layout.Positions[word.Tick]-(peers.Sum(w=>LeadWidth(w.Text,12))+Math.Max(0,peers.Length-1)*4)/2+peers.TakeWhile(w=>w.Id!=word.Id).Sum(w=>LeadWidth(w.Text,12)+4)+LeadWidth(word.Text,12)/2;}
            foreach (var word in words) hits?.Add(new(word.Id,"lyric",pages.Count,WordX(word)-LeadWidth(word.Text,12)/2-2,y-46,LeadWidth(word.Text,12)+4,17,sheet.SecondsAt(word.Tick),sheet.SecondsAt(word.EndTick)));
            foreach (var chord in chords) LeadText(sb, chord.Text, layout.Positions[chord.Tick] - LeadWidth(chord.Text, 12) / 2, y - 19, 12, true);
            foreach (var word in words) LeadText(sb, word.Text, WordX(word) - LeadWidth(word.Text, 12) / 2, y - 43, 12);
            foreach (var word in words)
            {
                var index = sheet.Lyrics.ToList().FindIndex(l => l.Id == word.Id); var next = index + 1 < sheet.Lyrics.Count ? sheet.Lyrics[index + 1] : null;
                if (next?.JoinPrevious != true) continue;
                var left = layout.Positions[word.Tick] + LeadWidth(word.Text, 12) / 2;
                var right = next.Tick < end ? layout.Positions[next.Tick] - LeadWidth(next.Text, 12) / 2 : 551;
                if (right - left > 6) LeadText(sb, "-", (left + right) / 2, y - 43, 10);
            }
            if(hits is not null){var points=layout.Positions.Select(p=>new LeadTimePoint(p.Value,sheet.SecondsAt(p.Key))).Prepend(new(42,sheet.SecondsAt(start))).Append(new(553,sheet.SecondsAt(end))).OrderBy(p=>p.X).ToArray();var lane=new LeadPreviewLane(42,842-y-12,511,76,points);for(var hi=firstHit;hi<hits.Count;hi++)hits[hi]=hits[hi] with{Lane=lane};}
            sb.AppendLine("0.85 0.85 0.85 RG 0.4 w"); AppendLine(sb, 42, y - 55, 553, y - 55); row++;
        }
        for (var tick = 0; tick < total; tick += window) DrawRange(tick, Math.Min(total, tick + window));
        LeadText(sb, $"Panda | Letra com acordes | {pages.Count + 1}", 42, 28, 8); pages.Add(sb.ToString()); previewPages?.AddRange(pages); return AssemblePdfDocument(pages);
    }
    private static void LeadHeader(StringBuilder sb, ReviewedLeadSheet sheet, string subtitle)
    {
        var title = string.IsNullOrWhiteSpace(sheet.Options.Title) ? "Partitura vocal" : sheet.Options.Title;
        var size = 20; while (LeadWidth(title, size) > 511 && size > 10) size--;
        if (LeadWidth(title, size) > 511) { while (title.Length > 1 && LeadWidth(title + "...", size) > 511) title = title[..^1]; title += "..."; }
        LeadText(sb, title, Math.Max(42, (595 - LeadWidth(title, size)) / 2), 795, size, true);
        var author = sheet.Options.Author; if (LeadWidth(author, 10) > 511) { while (author.Length > 1 && LeadWidth(author + "...", 10) > 511) author = author[..^1]; author += "..."; }
        LeadText(sb, author, Math.Max(42, 553 - LeadWidth(author, 10)), 774, 10);
        LeadText(sb, FormattableString.Invariant($"{sheet.Options.Bpm:0.##} BPM | {sheet.Options.Numerator}/{sheet.Options.Denominator} | {subtitle}"), 42, 751, 9);
    }
    private static void DrawLeadClef(StringBuilder sb, double x, double bottom)
    {
        sb.AppendLine(FormattableString.Invariant($"q 0.7 0 0 -0.7 {x:0.##} {bottom + 6:0.##} cm 0 0 0 RG 1.3 w 14 5 m -2 8 -2 -12 12 -12 c 27 -10 26 9 11 11 c -10 12 -10 -5 6 -18 c 25 -35 18 -52 10 -44 c 1 -34 15 13 16 24 c 17 33 3 36 2 27 c S Q"));
        // Clef spiral is drawn around the G line; a filled lower terminal completes its outline.
        DrawNoteHead(sb, x + 2.1, bottom - 12.9, false);
    }
}
