using System.Text.Json;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private double? LyricToReview(string id, double source, string timeBase)
    {
        var timeline = _vocalsTrackIndex >= 0 ? _mixer.GetTiming(_vocalsTrackIndex).ToTimeline(source, true) : source;
        if (timeline is null) return null;
        if (timeBase == "timeline") return timeline;
        var index = id == MasterReviewId ? _vocalsTrackIndex : Array.FindIndex(_rows, r => r.Track.Id == id);
        return index < 0 ? timeline : _mixer.GetTiming(index).ToSource(timeline.Value);
    }
    private double? ReviewToLyric(string id, double time, string timeBase)
    {
        var index = id == MasterReviewId ? _vocalsTrackIndex : Array.FindIndex(_rows, r => r.Track.Id == id);
        var timeline = timeBase == "timeline" || index < 0 ? time : _mixer.GetTiming(index).ToTimeline(time, true); if (timeline is null) return null;
        return _vocalsTrackIndex >= 0 ? _mixer.GetTiming(_vocalsTrackIndex).ToSource(timeline.Value) : timeline;
    }
    private TrackEventReview WithReviewWords(string id, TrackEventReview source, bool force = false)
    {
        var result = source.Clone(); if (_karaokeDoc is null || result.WordsIncluded && !force) return result;
        var old = result.Events.Where(e => e.Kind == "word").ToArray(); result.Events.RemoveAll(e => e.Kind == "word");
        result.WordsIncluded = true; result.WordSourceIds.Clear(); result.SourceLyricsRevision = MusicEventReview.LyricsRevision(_karaokeDoc);
        for (var lineIndex = 0; lineIndex < _karaokeDoc.Lines.Count; lineIndex++)
        {
            var line = _karaokeDoc.Lines[lineIndex];
            var words = line.Words.Count > 0 ? line.Words : new[] { new KaraokeWord(line.Text, line.Start, line.End) };
            for (var wi = 0; wi < words.Count; wi++)
            {
                var word = words[wi]; var start = LyricToReview(id, word.Start, result.TimeBase); var end = LyricToReview(id, word.End, result.TimeBase);
                if (start is null || end <= start || string.IsNullOrWhiteSpace(word.Text)) continue;
                var key = $"lyric:{lineIndex}:{wi}"; result.WordSourceIds.Add(key);
                result.Events.Add(new() { Id = key, SourceWordId = key, Kind = "word", Start = start.Value, End = end!.Value, Label = word.Text,
                    LyricText = word.Text, WordText = word.Text, PhraseText = line.Text, LineIndex = lineIndex, WordIndex = wi, LyricsRevision = result.SourceLyricsRevision,
                    JoinWithPrevious = word.JoinWithPrevious, Reviewed = old.Any(e => e.Label == word.Text && Math.Abs(e.Start - start.Value) < 0.00001 && Math.Abs(e.End - end.Value) < 0.00001 && e.Reviewed) });
            }
        }
        result.Events = result.Events.OrderBy(e => e.Start).ToList(); return result;
    }
    private KaraokeLyricsDocument? BuildReviewWordDocument(TrackEventReview draft)
    {
        if (!draft.WordsIncluded || _karaokeDoc is null) return null;
        if (!MusicEventReview.MatchesLyricsRevision(draft.SourceLyricsRevision, _karaokeDoc)) throw new FormatException("A letra mudou em outra revisão. Reabra este editor antes de aplicar as palavras.");
        var scope = draft.WordSourceIds.ToHashSet();
        var replacements = draft.Events.Where(e => e.Kind == "word").GroupBy(e => e.SourceWordId!).ToDictionary(g => g.Key, g => g.ToArray());
        if (replacements.Keys.Any(key => !scope.Contains(key))) throw new FormatException("Uma palavra está fora do escopo desta revisão.");
        var lines = new List<KaraokeLine>();
        for (var li = 0; li < _karaokeDoc.Lines.Count; li++)
        {
            var line = _karaokeDoc.Lines[li]; var original = line.Words.Count > 0 ? line.Words : new[] { new KaraokeWord(line.Text, line.Start, line.End) };
            var words = new List<KaraokeWord>();
            for (var wi = 0; wi < original.Count; wi++)
            {
                var key = $"lyric:{li}:{wi}";
                if (!scope.Contains(key)) { words.Add(original[wi]); continue; }
                foreach (var item in replacements.GetValueOrDefault(key) ?? [])
                {
                    var start = ReviewToLyric(draft.TrackId, item.Start, draft.TimeBase); var end = ReviewToLyric(draft.TrackId, item.End, draft.TimeBase);
                    if (start is null || end <= start) throw new FormatException("As palavras precisam estar dentro do áudio da voz.");
                    // Source/timeline conversion can introduce sub-microsecond roundoff; do not turn approval into a lyric edit.
                    if (Math.Abs(start.Value - original[wi].Start) < 0.000001) start = original[wi].Start;
                    if (Math.Abs(end!.Value - original[wi].End) < 0.000001) end = original[wi].End;
                    var source=original[wi];var syllables=source.Syllables;
                    if(item.Label!=source.Text)syllables=null;
                    else if(syllables is not null&&(start!=source.Start||end!=source.End))
                    {
                        var scale=(end.Value-start.Value)/Math.Max(0.000001,source.End-source.Start);
                        syllables=syllables.Select(s=>s with{Start=start.Value+(s.Start-source.Start)*scale,End=start.Value+(s.End-source.Start)*scale}).ToArray();
                    }
                    words.Add(new(item.Label, start.Value, end!.Value, source.Confidence, item.JoinWithPrevious,syllables));
                }
            }
            words = words.OrderBy(w => w.Start).ToList();
            if (words.Zip(words.Skip(1)).Any(p => p.Second.Start < p.First.End - 0.000001)) throw new FormatException("As palavras não podem se sobrepor. Ajuste os limites antes de aplicar.");
            if (words.SequenceEqual(original)) { lines.Add(line); continue; }
            if (words.Count > 0) lines.Add(line with { Start = words[0].Start, End = words.Max(w => w.End), Words = words,
                Text = string.Concat(words.Select((w, i) => (i > 0 && !w.JoinWithPrevious ? " " : "") + w.Text)) });
        }
        if (lines.Zip(lines.Skip(1)).Any(p => p.Second.Start < p.First.End - 0.000001)) throw new FormatException("Frases se sobrepõem após a edição das palavras.");
        var updated = _karaokeDoc with { Lines = lines };
        return JsonSerializer.Serialize(updated) == JsonSerializer.Serialize(_karaokeDoc) ? null : updated;
    }
}
