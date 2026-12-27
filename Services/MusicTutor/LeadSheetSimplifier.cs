using System.Security.Cryptography;
using System.Text.Json;
namespace MaestriniDev.Services.MusicTutor;
internal sealed record LeadSheetSimplificationSettings(double MinimumBeats = 0.5, double RepeatGapBeats = 0.125, int Subdivision = 8, bool MergeRepeated = true, bool PreserveLyricAttacks = true, string AnchorNoteId = "");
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
        var beat = 60 / options.Bpm; var gap = settings.RepeatGapBeats * beat; var minimum = settings.MinimumBeats * beat;
        var grid = beat * 4 / settings.Subdivision;
        var lyricSheet = ReviewedLeadSheetBuilder.BuildLyrics(new(original, []), options with { OriginSeconds = Math.Min(0, options.OriginSeconds) });
        var byId = original.ToDictionary(e => e.Id);
        var words = lyricSheet.Lyrics.Select(l =>
        {
            var start = byId.TryGetValue(l.Id, out var e) ? e.Start : lyricSheet.SecondsAt(l.Tick);
            var word = e?.Clone() ?? new MusicReviewEvent();
            word.Id = e?.Kind == "word" ? l.Id : "notation-lyric:" + l.Id; word.SourceWordId ??= l.Id;
            word.Kind = "word"; word.Label = word.LyricText = word.WordText = l.Text; word.Midi = null; word.Start = start;
            word.End = Math.Max(start + 0.001, e?.Kind == "word" ? e.End : lyricSheet.SecondsAt(l.EndTick)); word.JoinWithPrevious = l.JoinPrevious; word.Reviewed = true;
            return word;
        }).OrderBy(w => w.Start).ToArray();
        var attacks = new HashSet<string>();
        if (settings.PreserveLyricAttacks) foreach (var word in words)
        {
            var note = notes.FirstOrDefault(n => n.Start <= word.Start && n.End > word.Start)
                ?? notes.Where(n => Math.Abs(n.Start - word.Start) <= beat * 0.25).MinBy(n => Math.Abs(n.Start - word.Start));
            if (note is not null) attacks.Add(note.Id);
        }
        bool Pinned(MusicReviewEvent n) => n.Id == anchor?.Id;
        bool Boundary(MusicReviewEvent a, MusicReviewEvent b) => settings.PreserveLyricAttacks && words.Any(w => w.Start > a.Start + 0.00001 && w.Start <= b.Start + 0.00001);
        static string[] Sources(MusicReviewEvent n) => n.MergedFrom.Append(n.Id).Distinct().ToArray();
        void Absorb(MusicReviewEvent keep, MusicReviewEvent other)
        {
            keep.Start = Math.Min(keep.Start, other.Start); keep.End = Math.Max(keep.End, other.End);
            keep.MergedFrom = Sources(keep).Concat(Sources(other)).Distinct().ToArray();
        }
        var joined = 0; var shortAbsorbed = 0; var removed = 0;
        void JoinRepeats()
        {
            if (!settings.MergeRepeated) return;
            for (var i = 1; i < notes.Count;)
            {
                var a = notes[i-1]; var b = notes[i];
                if (!Pinned(b) && a.Label == b.Label && b.Start - a.End <= gap && !Boundary(a,b)) { Absorb(a,b); notes.RemoveAt(i); joined++; }
                else i++;
            }
        }
        JoinRepeats();
        for (var i = 0; i < notes.Count;)
        {
            var n = notes[i];
            if (n.End - n.Start >= minimum || Pinned(n) || attacks.Contains(n.Id)) { i++; continue; }
            var previous = i > 0 ? notes[i-1] : null; var next = i+1 < notes.Count ? notes[i+1] : null;
            bool CanUse(MusicReviewEvent? neighbor) => neighbor is not null && (neighbor == previous ? n.Start-neighbor.End : neighbor.Start-n.End) <= Math.Max(gap, grid)
                && !Boundary(neighbor == previous ? neighbor : n, neighbor == previous ? n : neighbor) && !(Pinned(neighbor) && n.Start < neighbor.Start);
            var before = CanUse(previous); var after = CanUse(next);
            var chosen = before && after ? (Math.Abs((previous!.Midi ?? KaraokeAnalysisEditing.ParseNote(previous.Label)) - (n.Midi ?? KaraokeAnalysisEditing.ParseNote(n.Label))) <= Math.Abs((next!.Midi ?? KaraokeAnalysisEditing.ParseNote(next.Label)) - (n.Midi ?? KaraokeAnalysisEditing.ParseNote(n.Label))) ? previous : next) : before ? previous : after ? next : null;
            if (chosen is not null) { Absorb(chosen,n); notes.RemoveAt(i); shortAbsorbed++; }
            else { notes.RemoveAt(i); removed++; }
        }
        JoinRepeats();
        long Tick(double time) => (long)Math.Round((time-options.OriginSeconds)/grid,MidpointRounding.AwayFromZero);
        var quantized = new List<MusicReviewEvent>(); var collisions = 0;
        foreach (var group in notes.GroupBy(n => Tick(n.Start)).OrderBy(g => g.Key))
        {
            var members = group.ToArray();
            var chosen = members.FirstOrDefault(Pinned) ?? members.OrderByDescending(n => attacks.Contains(n.Id)).ThenByDescending(n => n.End-n.Start).ThenByDescending(n => n.Confidence ?? 0).First();
            var item = chosen.Clone(); item.MergedFrom = members.SelectMany(Sources).Distinct().ToArray();
            item.Start = Pinned(item) ? anchor!.Start : Math.Max(0,options.OriginSeconds + group.Key*grid);
            item.End = Math.Max(item.Start+grid,options.OriginSeconds+Tick(members.Max(n=>n.End))*grid);
            item.LyricText = ""; item.LyricsRevision = null; quantized.Add(item); collisions += members.Length-1;
        }
        for (var i=0;i+1<quantized.Count;i++) quantized[i].End=Math.Min(quantized[i].End,quantized[i+1].Start);
        quantized.RemoveAll(n=>n.End<=n.Start+0.000001);
        if (quantized.Count == 0) throw new FormatException("O limite removeu todas as notas. Reduza a duração mínima e gere outra prévia.");
        var derived = original.Where(e=>e.Kind is not ("note" or "word")).Select(e=>e.Clone()).Concat(words).Concat(quantized).OrderBy(e=>e.Start).ThenBy(e=>e.End).ToArray();
        options=options with { Subdivision=settings.Subdivision, DetailedTiming=false, SimplifiedNotation=true, TimingManual=true };
        return new(1,DateTimeOffset.UtcNow,Fingerprint(source.Events),options,settings,original,derived,new(original.Count(e=>e.Kind=="note"&&e.Reviewed),quantized.Count,joined,shortAbsorbed,removed,collisions));
    }
}
