using System.Globalization;

namespace MaestriniDev.Services.MusicTutor;

internal sealed record ReviewedLeadSheetOptions(string Title = "", string Author = "", double Bpm = 120, int Numerator = 4, int Denominator = 4,
    int Subdivision = 16, double OriginSeconds = 0, int BarsPerSystem = 4, bool PreferFlats = false, string VoiceTrackId = "", string ChordTrackId = "master", bool TimingManual = false, bool? DetailedTiming = null, bool SimplifiedNotation = false, double? DownbeatAnchorSeconds = null, string? DownbeatAnchorId = null);
internal sealed record ReviewedLeadSheetSource(IReadOnlyList<MusicReviewEvent> Events, IReadOnlyList<string> Warnings);
internal sealed record LeadSyllable(string Id, string Text, int Tick, int EndTick, string? NoteId, string WordKey, bool JoinPrevious, int? Line);
internal sealed record LeadSymbol(string SourceId, int Tick, int Duration, int? Midi, string Figure, int Flags, bool Dotted, bool TieIn, bool TieOut, bool Triplet);
internal sealed record LeadChord(string Id, string Text, int Tick, int EndTick);
internal sealed record LeadBar(int Number, int StartTick, int Ticks, IReadOnlyList<LeadSymbol> Symbols, IReadOnlyList<LeadChord> Chords, IReadOnlyList<LeadSyllable> Lyrics, bool Continuation = false);
internal sealed record ReviewedLeadSheet(ReviewedLeadSheetOptions Options, IReadOnlyList<LeadBar> Bars, IReadOnlyList<LeadSyllable> Lyrics,
    IReadOnlyList<LeadChord> Chords, IReadOnlyList<string> Warnings, int ApprovedNotes)
{
    internal const int Divisions = 24;
    internal double SecondsAt(int tick) => Options.OriginSeconds + tick / 24.0 * 60 / Options.Bpm;
}

internal static class ReviewedLeadSheetBuilder
{
    private static ReviewedLeadSheetSource CropForNotation(ReviewedLeadSheetSource source, double origin)
    {
        if (origin <= 0) return source;
        var affected = source.Events.Count(e => e.Start < origin);
        return new(source.Events.Where(e => e.End > origin).Select(e => { var copy = e.Clone(); copy.Start = Math.Max(origin, copy.Start); return copy; }).ToArray(),
            affected == 0 ? source.Warnings : source.Warnings.Append($"{affected} evento(s) anteriores ao início ficaram fora da prévia ou foram recortados somente para a notação; os originais foram preservados.").ToArray());
    }
    internal static ReviewedLeadSheet BuildPreview(ReviewedLeadSheetSource source, ReviewedLeadSheetOptions options)
    {
        try { return Build(source, options with { DetailedTiming = false }); }
        catch (FormatException error) when (options.DetailedTiming != false && (error.Message.StartsWith("A voz tem notas sobrepostas") || error.Message.StartsWith("Duas notas") || error.Message.StartsWith("Duas sílabas") || error.Message.StartsWith("Acordes diferentes")))
        {
            var detailed = Build(source, options with { DetailedTiming = true, Subdivision = options.Subdivision == 12 ? 12 : 32 });
            return detailed with { Warnings = detailed.Warnings.Append("Prévia arredondada em figuras regulares, preservando notas simultâneas. Os eventos originais foram preservados; confira o ritmo antes da edição final.").ToArray() };
        }
    }
    internal static ReviewedLeadSheet BuildLyrics(ReviewedLeadSheetSource source, ReviewedLeadSheetOptions options)
    {
        source = CropForNotation(source, options.OriginSeconds);
        string Key(MusicReviewEvent e) => e.LineIndex is int li && e.WordIndex is int wi ? $"line:{li}:word:{wi}" : e.SourceWordId ?? e.Id;
        var approved = source.Events.Where(e => e.Reviewed).ToArray();
        var anchors = approved.Where(e => e.Kind == "note" && !string.IsNullOrWhiteSpace(e.LyricText)
            && !(e.LyricScope == "phrase" && approved.Any(w => w.Kind == "word" && w.LineIndex == e.LineIndex))).ToArray();
        var boundWords = anchors.Select(Key).ToHashSet();
        var events = approved.Where(e => e.Kind is "chord" or "beat" || e.Kind == "word" && !boundWords.Contains(Key(e))).Select(e => e.Clone()).ToList();
        foreach (var group in anchors.GroupBy(e => (Word: Key(e), e.LyricScope, e.CharacterStart, e.CharacterLength, e.LyricText)))
        {
            var first = group.OrderBy(e => e.Start).First(); var word = first.Clone();
            // Linked syllables have their own clock range, independent of the cropped note.
            word.Start = Math.Max(options.OriginSeconds, group.Min(e => e.LyricStart ?? e.Start));
            word.Kind = "word"; word.SourceWordId ??= first.Id; word.Label = first.LyricText; word.Midi = null; word.End = group.Max(e => e.LyricEnd??e.End);
            if (word.End <= word.Start) continue;
            word.JoinWithPrevious = first.LyricScope is "syllable" or "letter" && first.CharacterStart > 0;
            events.Add(word);
        }
        ValidateOptions(options);
        if (events.Count == 0) throw new FormatException("Revise palavras, sílabas ou acordes antes de gerar a cifra.");
        MusicEventReview.Validate(new TrackEventReview { TimeBase = "timeline", Events = events });
        if (events.Any(e => e.Start < options.OriginSeconds - 0.00001)) throw new FormatException("Há eventos antes do início da grade. Ajuste o início para incluí-los.");
        var lyricStep=options.SimplifiedNotation?(options.Subdivision==12?8:96/options.Subdivision):1;
        int Q(double time) => Math.Max(0, checked((int)Math.Round((time - options.OriginSeconds) * options.Bpm / 60 * 24/lyricStep))*lyricStep);
        // The lyric view is a time layout, not vocal rhythm notation: rapid words must not collide on a sixteenth-note grid.
        var lyrics = new List<LeadSyllable>(); var last = -1;
        foreach (var word in events.Where(e => e.Kind == "word").OrderBy(e => e.Start).ThenBy(e => e.Id))
        {
            var tick = options.SimplifiedNotation?Q(word.Start):Math.Max(Q(word.Start), last + 1); last = tick;
            lyrics.Add(new(word.Id, word.Label, tick, Math.Max(tick + lyricStep, Q(word.End)), null, Key(word), word.JoinWithPrevious, word.LineIndex));
        }
        var chords = new List<LeadChord>(); last = -1;
        foreach (var chord in events.Where(e => e.Kind == "chord").OrderBy(e => e.Start))
        {
            var tick = options.SimplifiedNotation?Q(chord.Start):Math.Max(Q(chord.Start), last + 1); last = tick;
            chords.Add(new(chord.Id, chord.Label, tick, Math.Max(tick + lyricStep, Q(chord.End))));
        }
        ClipChordDurations(chords);
        var ticks = options.Numerator * 96 / options.Denominator;
        var end = Math.Max(lyrics.Select(l => l.EndTick).DefaultIfEmpty(1).Max(), chords.Select(c => c.EndTick).DefaultIfEmpty(1).Max());
        var count = (end + ticks - 1) / ticks;
        if (count > 4096) throw new FormatException("A cifra gerou compassos demais. Confira os tempos e o andamento.");
        var bars = Enumerable.Range(0, count).Select(i => new LeadBar(i + 1, i * ticks, ticks, [],
            chords.Where(c => c.Tick >= i * ticks && c.Tick < (i + 1) * ticks).ToArray(), lyrics.Where(l => l.Tick >= i * ticks && l.Tick < (i + 1) * ticks).ToArray())).ToArray();
        return new(options, bars, lyrics, chords, source.Warnings, 0);
    }
    internal static int PickupMeasures(ReviewedLeadSheetOptions options, int barTicks) => options.DownbeatAnchorSeconds is double anchor
        ? Math.Max(0, (int)Math.Round((anchor-options.OriginSeconds)*options.Bpm/60*24/barTicks)) : 0;
    private static void ValidateOptions(ReviewedLeadSheetOptions options)
    {
        if (!double.IsFinite(options.Bpm) || options.Bpm < 20 || options.Bpm > 400) throw new FormatException("Informe um andamento entre 20 e 400 BPM.");
        if (options.Numerator < 1 || options.Numerator > 16 || options.Denominator is not (2 or 4 or 8 or 16)) throw new FormatException("Compasso inválido.");
        if (options.Subdivision is not (4 or 8 or 16 or 32 or 12) && !(options.DetailedTiming == true && options.Subdivision == 96)) throw new FormatException("Escolha uma divisão de quantização válida.");
        if (!double.IsFinite(options.OriginSeconds) || options.OriginSeconds < 0 && options.DownbeatAnchorSeconds is null) throw new FormatException("O início da grade deve ser um tempo positivo ou zero.");
        if (options.DownbeatAnchorSeconds is double anchor && (!double.IsFinite(anchor) || anchor < 0)) throw new FormatException("Referência do tempo 1 inválida.");
        if (options.BarsPerSystem < 1 || options.BarsPerSystem > 4) throw new FormatException("Use de 1 a 4 compassos por sistema.");
    }
    private sealed record Vocal(string Id, int Start, int End, int Midi);

    // A chord remains active in the notation only until the next distinct attack.
    private static void ClipChordDurations(IList<LeadChord> chords)
    {
        int? nextTick = null;
        for (var i = chords.Count - 1; i >= 0; i--)
        {
            if (i + 1 < chords.Count && chords[i + 1].Tick > chords[i].Tick)
                nextTick = chords[i + 1].Tick;
            if (nextTick is int end && chords[i].EndTick > end)
                chords[i] = chords[i] with { EndTick = end };
        }
    }

    internal static ReviewedLeadSheet Build(ReviewedLeadSheetSource source, ReviewedLeadSheetOptions options)
    {
        ValidateOptions(options);
        source = CropForNotation(source, options.OriginSeconds);
        var events = source.Events.Where(e => e.Reviewed).Select(e => e.Clone()).ToArray();
        if (events.Length == 0) throw new FormatException("Marque notas, acordes ou palavras como revisados antes de gerar.");
        MusicEventReview.Validate(new TrackEventReview { TimeBase = "timeline", Events = events.ToList() });
        if (events.Any(e => e.Start < options.OriginSeconds - 0.00001)) throw new FormatException("Há eventos antes do início da grade. Ajuste o início para incluí-los.");
        var step = options.Subdivision == 12 ? 8 : 96 / options.Subdivision;
        int Q(double time)
        {
            var value = (time - options.OriginSeconds) * options.Bpm / 60 * 24;
            if (!double.IsFinite(value) || value > 10_000_000) throw new FormatException("Os tempos excedem o limite da grade. Confira os eventos e o andamento.");
            return Math.Max(0, (int)Math.Round(value / step, MidpointRounding.AwayFromZero) * step);
        }
        var warnings = source.Warnings.ToList();
        var rawNotes = events.Where(e => e.Kind == "note").OrderBy(e => e.Start).ToArray();
        if (options.DetailedTiming != true && !options.SimplifiedNotation && rawNotes.Zip(rawNotes.Skip(1)).Any(p => p.Second.Start < p.First.End - 0.00001)) throw new FormatException("A voz tem notas sobrepostas. Corrija a melodia antes de gerar a partitura.");
        var vocals = rawNotes.Select(n => new Vocal(n.Id, Q(n.Start), Math.Max(Q(n.Start) + step, Q(n.End)), (int)Math.Round(n.Midi ?? KaraokeAnalysisEditing.ParseNote(n.Label)))).ToList();
        for (var i = 1; i < vocals.Count; i++)
        {
            if (options.DetailedTiming != true && !options.SimplifiedNotation && vocals[i].Start <= vocals[i - 1].Start) throw new FormatException("Duas notas caíram no mesmo ponto da grade. Use uma divisão mais fina ou ajuste o BPM.");
            if (options.DetailedTiming != true && !options.SimplifiedNotation && vocals[i - 1].End > vocals[i].Start) vocals[i - 1] = vocals[i - 1] with { End = vocals[i].Start };
        }
        var rawChords = events.Where(e => e.Kind == "chord").OrderBy(e => e.Start).ToArray();
        KaraokeAnalysisEditing.ValidateChords(rawChords.Select(e => new SummarizedChordSegment(e.Label, null, e.Start, e.End)), allowOverlap: true);
        if (rawChords.Zip(rawChords.Skip(1)).Any(pair => pair.First.End > pair.Second.Start + 0.000001))
            warnings.Add("Acordes sobrepostos foram limitados à próxima entrada na partitura. Os eventos revisados foram preservados.");
        int ChordTick(double time) => Q(time);
        var chords = rawChords
            .Select(e => new LeadChord(e.Id, e.Label, ChordTick(e.Start), Math.Max(ChordTick(e.Start) + step, ChordTick(e.End)))).ToArray();
        if (options.DetailedTiming == true) for (var i = 1; i < chords.Length; i++) if (chords[i].Tick <= chords[i-1].Tick) chords[i] = chords[i] with { Tick = chords[i-1].Tick + step, EndTick = Math.Max(chords[i-1].Tick + 2*step, chords[i].EndTick) };
        if (chords.GroupBy(c => c.Tick).Any(g => g.Select(c => c.Text).Distinct().Count() > 1)) throw new FormatException("Acordes diferentes coincidem na grade. Refine a quantização.");
        chords = chords.DistinctBy(c => (c.Tick, c.Text)).ToArray();
        ClipChordDurations(chords);
        var lyrics = new List<LeadSyllable>();
        string WordKey(MusicReviewEvent e) => e.LineIndex is int li && e.WordIndex is int wi ? $"line:{li}:word:{wi}" : e.SourceWordId ?? e.Id;
        var anchored = rawNotes.Where(n => !string.IsNullOrWhiteSpace(n.LyricText)).ToArray();
        foreach (var group in anchored.GroupBy(n => (Word: WordKey(n), n.LyricScope, n.CharacterStart, n.CharacterLength, n.LyricText)))
        {
            var first = group.OrderBy(n => n.Start).First(); var note = vocals.First(n => n.Id == first.Id);
            lyrics.Add(new(first.Id, first.LyricText, first.LyricStart is double lyricStart?Q(lyricStart):note.Start, first.LyricEnd is double lyricEnd?Q(lyricEnd):Math.Max(note.End, group.Max(n => Q(n.End))), first.Id, group.Key.Word,
                first.LyricScope is "syllable" or "letter" && first.CharacterStart > 0, first.LineIndex));
        }
        foreach (var word in events.Where(e => e.Kind == "word").OrderBy(e => e.Start))
        {
            var key = WordKey(word); if (anchored.Any(n => WordKey(n) == key)) continue;
            var tick = Q(word.Start); var end = Math.Max(tick + step, Q(word.End));
            var note = vocals.FirstOrDefault(n => tick >= n.Start && tick < n.End) ?? vocals.FirstOrDefault(n => n.Start >= tick && n.Start < end);
            var printTick = options.SimplifiedNotation ? tick : note is not null && tick < note.Start ? note.Start : tick;
            lyrics.Add(new(word.Id, word.Label, printTick, end, note?.Id, key, word.JoinWithPrevious, word.LineIndex));
        }
        lyrics = lyrics.OrderBy(l => l.Tick).ThenBy(l => l.Id).ToList();
        if (options.DetailedTiming == true) for (var i = 1; i < lyrics.Count; i++) if (lyrics[i].Tick <= lyrics[i-1].Tick) lyrics[i] = lyrics[i] with { Tick = lyrics[i-1].Tick + step, EndTick = Math.Max(lyrics[i-1].Tick + 2*step, lyrics[i].EndTick) };
        if (!options.SimplifiedNotation && lyrics.GroupBy(l => l.Tick).Any(g => g.Count() > 1)) throw new FormatException("Duas sílabas coincidem na grade. Refine a quantização ou corrija os vínculos da letra.");
        if(options.SimplifiedNotation && vocals.GroupBy(n=>n.Start).Any(g=>g.Count()>1))warnings.Add("Notas coincidentes na grade foram preservadas. Ataques em uníssono no mesmo ponto são indicados por xN; refine a grade para separá-los visualmente.");
        if (rawNotes.Length == 0) warnings.Add("Sem notas vocais revisadas: a pauta contém pausas.");
        if (lyrics.Count == 0) warnings.Add("Sem sílabas ou palavras revisadas. Vincule a letra às notas ou revise os eventos de palavras.");
        var unplaced = lyrics.Count(l => l.NoteId is null); if (unplaced > 0) warnings.Add($"{unplaced} trecho(s) de letra sem nota vocal correspondente.");
        if (anchored.Any(n => n.LyricScope is "word" or "phrase" && n.LyricText.Length > 12)) warnings.Add("Há vínculos por palavra/frase. Divida-os em sílabas na revisão para detalhar a letra.");
        var atoms = new List<Vocal>();
        foreach (var note in vocals)
        {
            var cuts = (options.SimplifiedNotation ? Enumerable.Empty<LeadSyllable>() : lyrics).Where(l => l.NoteId == note.Id && l.Tick > note.Start && l.Tick < note.End).Select(l => l.Tick).Prepend(note.Start).Append(note.End).Distinct().Order().ToArray();
            for (var i = 0; i + 1 < cuts.Length; i++) atoms.Add(note with { Start = cuts[i], End = cuts[i + 1] });
        }
        int barTicks = options.Numerator * 96 / options.Denominator;
        var lastTick = Math.Max(atoms.Select(n => n.End).DefaultIfEmpty(0).Max(), Math.Max(chords.Select(c => c.EndTick).DefaultIfEmpty(0).Max(), lyrics.Select(l => l.EndTick).DefaultIfEmpty(1).Max()));
        var bars = new List<LeadBar>();
        for (int barStart = 0, number = 1; barStart < lastTick; barStart += barTicks, number++)
        {
            if (number > 4096) throw new FormatException("A grade gerou compassos demais. Confira andamento, início e tempos dos eventos.");
            var segments = new List<LeadSymbol>(); var cursor = barStart;
            foreach (var note in atoms.Where(n => n.Start < barStart + barTicks && n.End > barStart))
            {
                var start = Math.Max(barStart, note.Start); var end = Math.Min(barStart + barTicks, note.End);
                if (start > cursor) AddRun(null, cursor, start, null, false, false);
                AddRun(note.Id, start, end, note.Midi, note.Start < barStart, note.End > barStart + barTicks);
                cursor = Math.Max(cursor, end);
            }
            if (cursor < barStart + barTicks) AddRun(null, cursor, barStart + barTicks, null, false, false);
            bars.Add(new(number - PickupMeasures(options, barTicks), barStart, barTicks, segments, chords.Where(c => c.Tick >= barStart && c.Tick < barStart + barTicks).ToArray(), lyrics.Where(l => l.Tick >= barStart && l.Tick < barStart + barTicks).ToArray()));
            void AddRun(string? id, int start, int end, int? midi, bool tieIn, bool tieOut)
            {
                var at = start; var parts = new List<(int Tick, int Length, string Figure, int Flags, bool Dot, bool Triplet)>();
                while (at < end)
                {
                    // Split at quarter boundaries when entering off-beat, so syncopations remain readable.
                    var available = end - at; if ((at - barStart) % 24 != 0) available = Math.Min(available, 24 - (at - barStart) % 24);
                    var candidates = new[] { (96, "whole", 0, false, false), (72, "half", 0, true, false), (48, "half", 0, false, false), (36, "quarter", 0, true, false),
                        (24, "quarter", 0, false, false), (18, "eighth", 1, true, false), (12, "eighth", 1, false, false), (9, "16th", 2, true, false), (6, "16th", 2, false, false), (3, "32nd", 3, false, false) };
                    var chosen = candidates.FirstOrDefault(c => c.Item1 <= available && (available % 3 == 0 || c.Item1 % 24 == 0));
                    if (options.Subdivision is 12 or 96 && (available % 3 != 0 || chosen.Item1 == 0)) chosen = new[] { (64, "whole", 0, false, true), (32, "half", 0, false, true), (16, "quarter", 0, false, true), (8, "eighth", 1, false, true), (4, "16th", 2, false, true), (2, "32nd", 3, false, true), (1, "64th", 4, false, true) }.First(c => c.Item1 <= available);
                    if (chosen.Item1 == 0) throw new FormatException("Duração fora da grade de notação.");
                    parts.Add((at, chosen.Item1, chosen.Item2, chosen.Item3, chosen.Item4, chosen.Item5)); at += chosen.Item1;
                }
                for (var i = 0; i < parts.Count; i++)
                {
                    var p = parts[i]; segments.Add(new(id ?? $"rest:{p.Tick}", p.Tick, p.Length, midi, p.Figure, p.Flags, p.Dot,
                        midi is not null && (tieIn || i > 0), midi is not null && (tieOut || i < parts.Count - 1), p.Triplet));
                }
            }
        }
        return new(options, bars, lyrics, chords, warnings.Distinct().ToArray(), rawNotes.Length);
    }
}
