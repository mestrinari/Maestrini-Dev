using System.Security.Cryptography;
using System.Text.Json;
namespace MaestriniDev.Services.MusicTutor;
internal sealed record LeadSheetSimplificationSettings(double MinimumBeats = 0.5, double RepeatGapBeats = 0.125, int Subdivision = 8, bool MergeRepeated = false, bool PreserveLyricAttacks = true, string AnchorNoteId = "", bool MonophonicFitLyrics = false);
internal sealed record LeadSheetSimplificationStats(int OriginalNotes, int SimplifiedNotes, int RepetitionsJoined, int ShortNotesAbsorbed, int IsolatedNotesRemoved, int GridCollisions);
internal sealed record LeadSheetArrangement(int Version, DateTimeOffset CreatedAt, string SourceFingerprint, ReviewedLeadSheetOptions Options,
    LeadSheetSimplificationSettings Settings, MusicReviewEvent[] OriginalEvents, MusicReviewEvent[] SimplifiedEvents, LeadSheetSimplificationStats Stats);
internal static class LeadSheetSimplifier
{
    internal static string Fingerprint(IEnumerable<MusicReviewEvent> events) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(events.OrderBy(e => e.Id))));
    internal static double GridOrigin(double anchor, double earliest, double bpm, int numerator, int denominator)
    {
        var bar = 60 / bpm * numerator * 4 / denominator;
        return anchor - Math.Max(0, Math.Ceiling((anchor - earliest) / bar - 0.0000001)) * bar;
    }
    internal static LeadSheetArrangement Simplify(ReviewedLeadSheetSource source, ReviewedLeadSheetOptions options, LeadSheetSimplificationSettings settings)
    {
        if (!double.IsFinite(options.Bpm) || options.Bpm is < 20 or > 400) throw new FormatException("Informe um BPM entre 20 e 400.");
        if (settings.Subdivision is not (4 or 8 or 16 or 32 or 12) || !double.IsFinite(settings.MinimumBeats) || settings.MinimumBeats is < 0.125 or > 2 || !double.IsFinite(settings.RepeatGapBeats) || settings.RepeatGapBeats is < 0 or > 1)
            throw new FormatException("Use nota mínima entre 0,125 e 2 tempos e tolerância de união entre 0 e 1 tempo.");
        var original = source.Events.Select(e => e.Clone()).ToArray();
        var notes = original.Where(e => e.Kind == "note" && e.Reviewed).OrderBy(e => e.Start).ThenBy(e => e.End).Select(e => e.Clone()).ToList();
        if (notes.Count == 0) throw new FormatException("Não há notas revisadas na trilha de voz selecionada.");
        MusicEventReview.Validate(new TrackEventReview { TimeBase = "timeline", Events = original.Select(e => e.Clone()).ToList() });
        var anchor = string.IsNullOrWhiteSpace(settings.AnchorNoteId) ? null : notes.FirstOrDefault(n => n.Id == settings.AnchorNoteId)
            ?? throw new FormatException("A nota de referência mudou. Selecione novamente a nota do tempo 1.");
        if (anchor is not null) options = options with { OriginSeconds = GridOrigin(anchor.Start, original.Min(e => e.Start), options.Bpm, options.Numerator, options.Denominator), DownbeatAnchorSeconds = anchor.Start, DownbeatAnchorId = anchor.Id, TimingManual = true };
        if(anchor is null)options=options with{OriginSeconds=Math.Min(options.OriginSeconds,original.Min(e=>e.Start))};
        var beat = 60 / options.Bpm;
        var grid = beat * 4 / settings.Subdivision;
        var lyricSheet = original.Any(e=>e.Kind=="word"||!string.IsNullOrWhiteSpace(e.LyricText)) ? ReviewedLeadSheetBuilder.BuildLyrics(new(original, []), options with { OriginSeconds = Math.Min(0, options.OriginSeconds),SimplifiedNotation=false }) : new ReviewedLeadSheet(options,[],[],[],[],0);
        var byId = original.ToDictionary(e => e.Id);
        var words = lyricSheet.Lyrics.Select(l =>
        {
            var start = byId.TryGetValue(l.Id, out var e) ? e.Kind=="note"?e.LyricStart??e.Start:e.Start : lyricSheet.SecondsAt(l.Tick);
            var word = e?.Clone() ?? new MusicReviewEvent();
            word.Id = e?.Kind == "word" ? l.Id : "notation-lyric:" + l.Id; word.SourceWordId ??= l.Id;
            word.Kind = "word"; word.Label = word.LyricText = word.WordText = l.Text; word.Midi = null; word.Start = start;
            word.End = Math.Max(start + 0.001, e?.Kind == "word" ? e.End : e?.LyricEnd??lyricSheet.SecondsAt(l.EndTick)); word.JoinWithPrevious = l.JoinPrevious; word.Reviewed = true;
            return word;
        }).OrderBy(w => w.Start).ToArray();
        // Quantization is a notation projection: every note keeps its stable identity and pitch.
        long Tick(double time) => (long)Math.Round((time-options.OriginSeconds)/grid,MidpointRounding.AwayFromZero);
        double Snap(double time) => Math.Max(0,options.OriginSeconds+Tick(time)*grid);
        var quantized=notes.Select(note=>
        {
            var copy=note.Clone();copy.Start=note.Id==anchor?.Id?anchor.Start:Snap(note.Start);
            copy.End=Math.Max(copy.Start+grid,Snap(note.End));copy.LyricText="";copy.LyricsRevision=null;
            return copy;
        }).ToList();
        foreach(var word in words){var end=Snap(word.End);word.Start=Snap(word.Start);word.End=Math.Max(word.Start+grid,end);}
        var joined=0;var shortAbsorbed=0;var removed=0;
        if (settings.MonophonicFitLyrics)
        {
            // 1. Resolve colisões de ataque no mesmo tick mantendo 1 nota principal
            var deduped = new List<MusicReviewEvent>(quantized.Count);
            double? prevMidi = null;
            foreach (var group in quantized.GroupBy(n => Tick(n.Start)).OrderBy(g => g.Key))
            {
                var winner = group
                    .OrderByDescending(n => n.Id == anchor?.Id ? 1 : 0)
                    .ThenByDescending(n => n.Confidence ?? 0.75)
                    .ThenByDescending(n => prevMidi is double pm && (n.Midi ?? 0) >= 43 && (n.Midi ?? 0) <= 88 ? -Math.Abs((n.Midi ?? pm) - pm) : 0)
                    .ThenByDescending(n => n.End - n.Start)
                    .First();
                removed += group.Count() - 1;
                deduped.Add(winner);
                prevMidi = winner.Midi;
            }
            quantized = deduped;

            // 2. Une repetições de mesma altura se habilitado e sem ataque de letra intermediário
            if (settings.MergeRepeated)
            {
                var maxGap = settings.RepeatGapBeats * beat;
                for (var i = 0; i + 1 < quantized.Count;)
                {
                    var cur = quantized[i];
                    var nxt = quantized[i + 1];
                    var hasLyricAttack = settings.PreserveLyricAttacks && words.Any(w => w.Start > cur.Start + 1e-6 && w.Start <= nxt.Start + 1e-6);
                    if (cur.Label == nxt.Label && nxt.Id != anchor?.Id && nxt.Start - cur.End <= maxGap + 1e-6 && !hasLyricAttack)
                    {
                        cur.End = Math.Max(cur.End, nxt.End);
                        quantized.RemoveAt(i + 1);
                        joined++;
                    }
                    else i++;
                }
            }

            // 3. Corta qualquer sobreposição restante entre notas consecutivas
            for (var i = 0; i + 1 < quantized.Count;)
            {
                if (quantized[i].End > quantized[i + 1].Start)
                    quantized[i].End = quantized[i + 1].Start;
                if (quantized[i].End <= quantized[i].Start + 1e-6)
                {
                    quantized.RemoveAt(i);
                    shortAbsorbed++;
                }
                else i++;
            }

            // 4. Encaixa ataques/durações das notas com as palavras/sílabas na grade sem sobrepor
            for (var wi = 0; wi < words.Length; wi++)
            {
                var word = words[wi];
                var matchIdx = quantized.FindIndex(n => Math.Abs(n.Start - word.Start) <= grid + 1e-6);
                if (matchIdx < 0)
                    matchIdx = quantized.FindIndex(n => n.Start < word.Start && n.End > word.Start + 1e-6);
                if (matchIdx < 0) continue;
                var note = quantized[matchIdx];
                if (note.Id == anchor?.Id) continue;
                var prevEnd = matchIdx > 0 ? quantized[matchIdx - 1].End : 0.0;
                var nextStart = matchIdx + 1 < quantized.Count ? quantized[matchIdx + 1].Start : double.PositiveInfinity;
                var alignedStart = Math.Max(prevEnd, word.Start);
                var alignedEnd = Math.Min(nextStart, Math.Max(note.End, word.End));
                if (alignedEnd > alignedStart + 1e-6)
                {
                    note.Start = alignedStart;
                    note.End = alignedEnd;
                }
            }
        }
        var collisions=quantized.GroupBy(n=>Tick(n.Start)).Sum(g=>Math.Max(0,g.Count()-1));
        var derived = original.Where(e=>e.Kind is not ("note" or "word")).Select(e=>e.Clone()).Concat(words).Concat(quantized).OrderBy(e=>e.Start).ThenBy(e=>e.End).ToArray();
        options=options with { Subdivision=settings.Subdivision, DetailedTiming=false, SimplifiedNotation=true, TimingManual=true };
        return new(2,DateTimeOffset.UtcNow,Fingerprint(source.Events),options,settings,original,derived,new(original.Count(e=>e.Kind=="note"&&e.Reviewed),quantized.Count,joined,shortAbsorbed,removed,collisions));
    }
}
