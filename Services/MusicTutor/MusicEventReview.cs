using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Globalization;

namespace MaestriniDev.Services.MusicTutor;

public sealed class MusicReviewEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string? SourceAnalysisId { get; set; }
    public string? SourceWordId { get; set; }
    public bool JoinWithPrevious { get; set; }
    public string[] MergedFrom { get; set; } = [];
    public string Kind { get; set; } = "note";
    public double Start { get; set; }
    public double End { get; set; }
    public string Label { get; set; } = "";
    public double? Midi { get; set; }
    public double? Confidence { get; set; }
    public bool Reviewed { get; set; }
    public string LyricScope { get; set; } = "word";
    [System.Text.Json.Serialization.JsonIgnore]
    public string LyricScopeLabel => LyricScope switch { "phrase" => "Frase", "syllable" => "Sílaba", "letter" => "Letra", _ => "Palavra" };
    public string LyricText { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? LyricStart {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? LyricEnd {get;set;}
    public string PhraseText { get; set; } = "";
    public string WordText { get; set; } = "";
    public int? LineIndex { get; set; }
    public int? WordIndex { get; set; }
    public int? CharacterStart { get; set; }
    public int? CharacterLength { get; set; }
    public string? LyricsRevision { get; set; }
    public MusicReviewEvent Clone() { var copy = (MusicReviewEvent)MemberwiseClone(); copy.MergedFrom = MergedFrom.ToArray(); return copy; }
}

public sealed class TrackEventReview
{
    public string TrackId { get; set; } = "";
    public string? AnalysisId { get; set; }
    public string TimeBase { get; set; } = "source";
    public bool WordsIncluded { get; set; }
    public string? SourceLyricsRevision { get; set; }
    public List<string> WordSourceIds { get; set; } = [];
    public bool Edited { get; set; }
    public bool Stale { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<MusicReviewEvent> Events { get; set; } = [];
    public TrackEventReview Clone() => new() { TrackId = TrackId, AnalysisId = AnalysisId, TimeBase = TimeBase,
        WordsIncluded = WordsIncluded, SourceLyricsRevision = SourceLyricsRevision, WordSourceIds = WordSourceIds.ToList(), Edited = Edited, Stale = Stale, UpdatedAt = UpdatedAt, Events = Events.Select(e => e.Clone()).ToList() };
}

public sealed class MusicReviewState
{
    public KaraokeLyricsDocument? OriginalLyrics { get; set; }
    public List<KaraokeLyricsDocument> LyricsAnalyses {get;set;}=[];
    public int Version { get; set; } = 1;
    public Dictionary<string, TrackEventReview> Tracks { get; set; } = [];
    public Dictionary<string, TrackEventReview> Drafts { get; set; } = [];
    public Dictionary<string, List<TrackEventReview>> Revisions { get; set; } = [];
    public List<VocalPitchReference> OriginalVoiceRuns { get; set; } = [];
    public List<JsonElement> OriginalHarmonyRuns { get; set; } = [];
    public List<JsonElement> RawVoiceRuns { get; set; } = [];
    public Dictionary<string, VocalPitchReference> VoiceReferences { get; set; } = [];
    public Dictionary<string, int> VoiceReferenceIds { get; set; } = [];
    public Dictionary<string, JsonElement> HarmonyReferences { get; set; } = [];
    public MusicReviewState Clone() => new() { OriginalLyrics = OriginalLyrics, LyricsAnalyses=LyricsAnalyses.ToList(), Version = Version, Tracks = Tracks.ToDictionary(p => p.Key, p => p.Value.Clone()), Drafts = Drafts.ToDictionary(p => p.Key, p => p.Value.Clone()),
        Revisions = Revisions.ToDictionary(p => p.Key, p => p.Value.Select(r => r.Clone()).ToList()),
        OriginalVoiceRuns = OriginalVoiceRuns.ToList(), OriginalHarmonyRuns = OriginalHarmonyRuns.ToList(), RawVoiceRuns = RawVoiceRuns.ToList(),
        VoiceReferences = new(VoiceReferences), VoiceReferenceIds = new(VoiceReferenceIds), HarmonyReferences = new(HarmonyReferences) };
}

internal static class MusicEventReview
{
    internal static MusicReviewEvent Merge(IEnumerable<MusicReviewEvent> selected, string? label = null)
    {
        var events = selected.OrderBy(e => e.Start).ToArray();
        if (events.Length < 2) throw new FormatException("Selecione pelo menos dois eventos com Ctrl ou Shift.");
        var first = events[0];
        if (first.Kind is not ("note" or "chord") || events.Any(e => e.Kind != first.Kind))
            throw new FormatException("Junte apenas notas entre si ou acordes entre si.");
        var target = string.IsNullOrWhiteSpace(label) ? first.Label : label.Trim();
        if (string.IsNullOrWhiteSpace(label) && events.Any(e => e.Label != target))
            throw new FormatException("Os eventos são diferentes. Informe a nota ou acorde resultante.");
        var merged = first.Clone(); merged.Id = Guid.NewGuid().ToString("N");
        merged.Start = events.Min(e => e.Start); merged.End = events.Max(e => e.End);
        merged.Label = target; merged.Reviewed = false; merged.Confidence = null;
        merged.MergedFrom = events.SelectMany(e => e.MergedFrom.Append(e.Id)).Distinct().ToArray();
        if (events.Any(e => e.LyricsRevision != first.LyricsRevision || e.LineIndex != first.LineIndex || e.WordIndex != first.WordIndex || e.CharacterStart != first.CharacterStart || e.CharacterLength != first.CharacterLength || e.LyricScope != first.LyricScope))
        {
            merged.LyricsRevision = null; merged.LineIndex = merged.WordIndex = merged.CharacterStart = merged.CharacterLength = null;
            merged.LyricText = merged.WordText = merged.PhraseText = "";
        }
        Validate(new TrackEventReview { Events = [merged] });
        return merged;
    }

    internal static MusicReviewEvent Split(MusicReviewEvent item, double time)
    {
        if (!double.IsFinite(time) || time <= item.Start || time >= item.End) throw new FormatException("Escolha um tempo dentro do evento.");
        var after = item.Clone(); after.Id = Guid.NewGuid().ToString("N"); after.Start = time; after.Reviewed = false;
        item.End = time; item.Reviewed = false; return after;
    }

    internal static int TransposeOctave(IEnumerable<MusicReviewEvent> selection, int direction)
    {
        if (direction is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(direction));
        var moves = selection.Where(item => item.Kind == "note")
            .Select(item => (Item: item, Midi: KaraokeAnalysisEditing.ParseNote(item.Label) + direction * 12)).ToArray();
        if (moves.Any(move => move.Midi is < 0 or > 127))
            throw new FormatException("Uma das notas sairia do intervalo MIDI de 0 a 127.");
        foreach (var (item, midi) in moves)
        {
            item.Midi = midi;
            item.Label = VocalPitchAnalyzer.MidiToNoteName(midi);
            item.Reviewed = false;
        }
        return moves.Length;
    }
    internal static MusicReviewEvent SplitWord(MusicReviewEvent item, double time, int character)
    {
        if (item.Kind != "word" || character <= 0 || character >= item.Label.Length || !StringInfo.ParseCombiningCharacters(item.Label).Contains(character)) throw new FormatException("Escolha uma divisão entre os caracteres da palavra.");
        var text = item.Label; var after = Split(item, time);
        item.Label = item.LyricText = item.WordText = text[..character]; after.Label = after.LyricText = after.WordText = text[character..]; after.JoinWithPrevious = true; return after;
    }
    internal static string LyricsRevision(KaraokeLyricsDocument? document) => document is null ? "" :
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            document.Lines.Select(line => new
            {
                start = Math.Round(line.Start, 6),
                end = Math.Round(line.End, 6),
                text = line.Text,
                words = line.Words.Select(word => new
                {
                    text = word.Text,
                    start = Math.Round(word.Start, 6),
                    end = Math.Round(word.End, 6),
                    join = word.JoinWithPrevious,
                    syllables = word.Syllables is { Count: > 0 }
                        ? word.Syllables.Select(s => new
                        {
                            text = s.Text,
                            start = Math.Round(s.Start, 6),
                            end = Math.Round(s.End, 6),
                            cs = s.CharacterStart,
                            cl = s.CharacterLength
                        }).ToArray()
                        : null
                }).ToArray()
            }))));

    internal static string LegacyLyricsRevision(KaraokeLyricsDocument? document) => document is null ? "" :
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(document))));

    internal static bool MatchesLyricsRevision(string? storedRevision, KaraokeLyricsDocument? document)
    {
        if (string.IsNullOrEmpty(storedRevision) || document is null) return false;
        if (storedRevision == LyricsRevision(document) || storedRevision == LegacyLyricsRevision(document)) return true;
        return document.SourceSha256 is not null && storedRevision == LegacyLyricsRevision(document with { SourceSha256 = null });
    }

    internal static Func<string?, bool> CreateLyricsRevisionMatcher(KaraokeLyricsDocument? document, string? revision = null)
    {
        if (document is null) return static _ => false;
        revision ??= LyricsRevision(document);
        string? legacy = null;
        string? legacyWithoutSource = null;
        return stored => !string.IsNullOrEmpty(stored) &&
            (stored == revision || stored == (legacy ??= LegacyLyricsRevision(document)) ||
             document.SourceSha256 is not null &&
             stored == (legacyWithoutSource ??= LegacyLyricsRevision(document with { SourceSha256 = null })));
    }

    internal static TrackEventReview FromInstrument(string trackId, JsonElement data)
    {
        var review = new TrackEventReview { TrackId = trackId, AnalysisId = data.TryGetProperty("analysisId", out var id) ? id.ToString() : null };
        if (!data.TryGetProperty("results", out var results)) return review;
        if (results.TryGetProperty("notes", out var notes) && notes.TryGetProperty("result", out var noteData))
        {
            var analysis = noteData.Deserialize<MusicAnalysisResult>();
            foreach (var note in analysis?.Transcription?.Notes ?? [])
                review.Events.Add(new() { Kind = "note", Start = note.StartSeconds, End = note.EndSeconds, Label = note.Note, Midi = note.Midi });
        }
        if (results.TryGetProperty("chords", out var chords) && chords.TryGetProperty("result", out var chordData))
        {
            var analysis = chordData.Deserialize<MusicAnalysisResult>();
            foreach (var chord in analysis is null ? [] : MusicSessionSummarizer.BuildPayload(analysis).Harmony?.Chords ?? [])
                review.Events.Add(new() { Kind = "chord", Start = chord.StartSeconds, End = chord.EndSeconds, Label = chord.Chord });
        }
        if (results.TryGetProperty("rhythm", out var rhythm) && rhythm.TryGetProperty("result", out var beatData))
        {
            if (beatData.TryGetProperty("Beats", out var beats) || beatData.TryGetProperty("beats", out beats))
                foreach (var beat in beats.EnumerateArray())
                    review.Events.Add(new() { Kind = "beat", Start = beat.GetDouble(), End = beat.GetDouble() + 0.02, Label = "Batida" });
        }
        // Stable within this active run, independent of screen order or sorting in the editor.
        for (var i = 0; i < review.Events.Count; i++) { review.Events[i].Id = $"{review.AnalysisId ?? trackId}:{i}"; review.Events[i].SourceAnalysisId = review.AnalysisId; }
        return review;
    }

    internal static TrackEventReview FromVoice(string trackId, VocalPitchReference reference)
    {
        var result = new TrackEventReview { TrackId = trackId, AnalysisId = "voice:" + Guid.NewGuid().ToString("N") };
        MusicReviewEvent? current = null;
        foreach (var point in reference.Points.OrderBy(p => p.TimeSeconds))
        {
            var label = VocalPitchAnalyzer.MidiToNoteName(point.Midi);
            var start = Math.Max(0, point.TimeSeconds - reference.StepSeconds / 2);
            var end = Math.Min(reference.DurationSeconds, point.TimeSeconds + reference.StepSeconds / 2);
            if (end <= start) continue;
            if (current is not null && current.Label == label && start <= current.End + reference.StepSeconds * 0.5) current.End = end;
            else
            {
                current = new() { Kind = "note", Start = start, End = end, Label = label,
                    Midi = KaraokeAnalysisEditing.ParseNote(label), Confidence = point.Confidence };
                result.Events.Add(current);
            }
        }
        foreach (var item in result.Events) item.SourceAnalysisId = result.AnalysisId;
        return result;
    }

    internal static List<MusicReviewEvent> SeparateMonophonicNotes(IEnumerable<MusicReviewEvent> sourceNotes,
        double minSliceSeconds = 0.035, (double Min, double Max)? preferredMidiRange = null)
    {
        var raw = sourceNotes
            .Where(e => e.Kind == "note" && double.IsFinite(e.Start) && double.IsFinite(e.End) && e.Start >= 0 && e.End > e.Start)
            .Select(e =>
            {
                var copy = e.Clone();
                copy.Midi ??= KaraokeAnalysisEditing.ParseNote(copy.Label);
                return copy;
            })
            .OrderBy(e => e.Start)
            .ThenBy(e => e.End)
            .ToList();
        if (raw.Count <= 1) return raw;

        var rawCuts = new List<double>(raw.Count * 2);
        foreach (var n in raw) { rawCuts.Add(n.Start); rawCuts.Add(n.End); }
        rawCuts.Sort();
        var cuts = new List<double>(rawCuts.Count);
        foreach (var c in rawCuts)
        {
            if (cuts.Count == 0 || c - cuts[^1] > 1e-6) cuts.Add(c);
        }

        var slices = new List<(double Start, double End, MusicReviewEvent Winner, bool WasContested)>();
        var active = new List<MusicReviewEvent>();
        var range = preferredMidiRange ?? (43, 88);
        var nextNote = 0;
        MusicReviewEvent? prevNote = null;
        double? prevMidi = null;
        for (var i = 0; i + 1 < cuts.Count; i++)
        {
            var t0 = cuts[i];
            var t1 = cuts[i + 1];
            if (t1 - t0 <= 1e-6) continue;

            active.RemoveAll(n => n.End < t1 - 1e-6);
            while (nextNote < raw.Count && raw[nextNote].Start <= t0 + 1e-6)
            {
                var note = raw[nextNote++];
                if (note.End >= t1 - 1e-6) active.Add(note);
            }
            if (active.Count == 0) continue;

            MusicReviewEvent chosen;
            if (active.Count == 1)
            {
                chosen = active[0];
            }
            else
            {
                var hasInVocalRange = active.Any(n => n.Midi!.Value >= range.Min && n.Midi.Value <= range.Max);
                chosen = active
                    .OrderByDescending(n =>
                    {
                        var midi = n.Midi!.Value;
                        var score = (n.Reviewed ? 1000.0 : 0.0) + (n.Confidence ?? 0.75) * 10.0;
                        if (prevNote is not null)
                        {
                            if (n.Id != prevNote.Id && Math.Abs(n.Start - t0) <= 1e-5 && n.End > prevNote.End + 0.03
                                && Math.Abs((n.Confidence ?? 0.75) - (prevNote.Confidence ?? 0.75)) <= 0.15
                                && Math.Abs(midi - prevMidi!.Value) <= 12)
                                score += 2.8;
                            else if (n.Id == prevNote.Id)
                                score += 1.5;
                            score -= Math.Min(24.0, Math.Abs(midi - prevMidi!.Value)) * 0.25;
                        }
                        if (hasInVocalRange && (midi < range.Min || midi > range.Max))
                            score -= 3.0;
                        return score;
                    })
                    .ThenByDescending(n => n.End - n.Start)
                    .ThenBy(n => n.Start)
                    .First();
            }

            if (slices.Count > 0 && slices[^1].Winner.Id == chosen.Id && Math.Abs(t0 - slices[^1].End) <= 1e-6)
            {
                var last = slices[^1];
                slices[^1] = (last.Start, t1, last.Winner, last.WasContested || active.Count > 1);
            }
            else
            {
                slices.Add((t0, t1, chosen, active.Count > 1));
            }
            prevNote = chosen;
            prevMidi = chosen.Midi!.Value;
        }

        // Remove micro-sobras de sobreposição/reverb em fatias disputadas ou recortadas
        var cleaned = new List<(double Start, double End, MusicReviewEvent Winner)>();
        foreach (var s in slices)
        {
            var dur = s.End - s.Start;
            var wasTrimmed = s.WasContested || dur < (s.Winner.End - s.Winner.Start) - 1e-5;
            if (!s.Winner.Reviewed && dur < minSliceSeconds && wasTrimmed)
            {
                if (cleaned.Count > 0 && cleaned[^1].Winner.Label == s.Winner.Label && Math.Abs(s.Start - cleaned[^1].End) <= 1e-6)
                {
                    var prev = cleaned[^1];
                    cleaned[^1] = (prev.Start, s.End, prev.Winner);
                }
                continue;
            }
            if (cleaned.Count > 0 && cleaned[^1].Winner.Id == s.Winner.Id && Math.Abs(s.Start - cleaned[^1].End) <= 1e-6)
            {
                var prev = cleaned[^1];
                cleaned[^1] = (prev.Start, s.End, prev.Winner);
            }
            else
            {
                cleaned.Add((s.Start, s.End, s.Winner));
            }
        }

        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<MusicReviewEvent>(cleaned.Count);
        foreach (var s in cleaned)
        {
            var start = s.Start;
            var end = s.End;
            if (result.Count > 0 && start < result[^1].End)
                start = result[^1].End;
            if (end <= start + 1e-6) continue;

            var note = s.Winner.Clone();
            note.Start = start;
            note.End = end;
            if (!usedIds.Add(note.Id))
                note.Id = Guid.NewGuid().ToString("N");
            result.Add(note);
        }
        return result;
    }

    private sealed record LyricFitUnit(int Line, int Word, string Scope, int CharStart, int CharLength, double Start, double End);

    internal static void SuggestVocalLinks(IEnumerable<MusicReviewEvent> notes, KaraokeLyricsDocument lyrics, Func<double, double?> project)
    {
        var words = new List<LyricFitUnit>();
        var syllables = new List<LyricFitUnit>();
        for (var li = 0; li < lyrics.Lines.Count; li++)
            for (var wi = 0; wi < lyrics.Lines[li].Words.Count; wi++)
            {
                var word = lyrics.Lines[li].Words[wi];
                if (project(word.Start) is double start && project(word.End) is double end && end > start)
                    words.Add(new(li, wi, "word", 0, 0, start, end));
                foreach (var syllable in word.Syllables ?? [])
                    if (project(syllable.Start) is double syllableStart && project(syllable.End) is double syllableEnd && syllableEnd > syllableStart)
                        syllables.Add(new(li, wi, "syllable", syllable.CharacterStart, syllable.CharacterLength, syllableStart, syllableEnd));
            }

        static LyricFitUnit? Find(List<LyricFitUnit> units, double start, double end)
        {
            var lo = 0;
            var hi = units.Count;
            while (lo < hi)
            {
                var mid = (lo + hi) / 2;
                if (units[mid].End <= start) lo = mid + 1;
                else hi = mid;
            }
            LyricFitUnit? best = null;
            var longest = 0.0;
            for (var i = lo; i < units.Count && units[i].Start < end; i++)
            {
                var unit = units[i];
                var overlap = Math.Min(end, unit.End) - Math.Max(start, unit.Start);
                if (overlap <= longest) continue;
                best = unit;
                longest = overlap;
            }
            return best;
        }

        var revision = LyricsRevision(lyrics);
        foreach (var note in notes.Where(item => item.Kind == "note" && !item.Reviewed &&
                     item.LyricsRevision is null && item.LyricStart is null))
        {
            var match = Find(syllables, note.Start, note.End) ?? Find(words, note.Start, note.End);
            if (match is not null)
                Bind(note, lyrics, match.Line, match.Word, match.Scope, match.CharStart, match.CharLength, revision);
        }
    }

    internal static List<MusicReviewEvent> FitVocalNotesToLyrics(
        IEnumerable<MusicReviewEvent> sourceNotes,
        KaraokeLyricsDocument? lyrics,
        Func<double, double?>? lyricToReviewTime = null,
        double maxSnapSeconds = 0.25,
        (double Min, double Max)? preferredMidiRange = null)
    {
        var mono = SeparateMonophonicNotes(sourceNotes, preferredMidiRange: preferredMidiRange);
        if (lyrics is null || lyrics.Lines.Count == 0 || mono.Count == 0) return mono;

        var project = lyricToReviewTime ?? (t => t);
        var units = new List<LyricFitUnit>();
        for (var li = 0; li < lyrics.Lines.Count; li++)
        {
            var line = lyrics.Lines[li];
            for (var wi = 0; wi < line.Words.Count; wi++)
            {
                var word = line.Words[wi];
                var before = units.Count;
                if (word.Syllables is { Count: > 0 })
                {
                    foreach (var syl in word.Syllables)
                    {
                        var s = project(syl.Start);
                        var e = project(syl.End);
                        if (s is double ss && e is double ee && double.IsFinite(ss) && double.IsFinite(ee) && ee > ss + 1e-5)
                            units.Add(new(li, wi, "syllable", syl.CharacterStart, syl.CharacterLength, Math.Max(0, ss), ee));
                    }
                }
                if (units.Count == before)
                {
                    var s = project(word.Start);
                    var e = project(word.End);
                    if (s is double ss && e is double ee && double.IsFinite(ss) && double.IsFinite(ee) && ee > ss + 1e-5)
                        units.Add(new(li, wi, "word", 0, 0, Math.Max(0, ss), ee));
                }
            }
        }
        units = units.OrderBy(u => u.Start).ThenBy(u => u.End).ToList();
        for (var k = 0; k + 1 < units.Count; k++)
        {
            if (units[k].End > units[k + 1].Start)
                units[k] = units[k] with { End = units[k + 1].Start };
        }
        units = units.Where(u => u.End > u.Start + 1e-5).ToList();
        if (units.Count == 0) return mono;

        var windows = new (double WinStart, double WinEnd)[units.Count];
        var cutPoints = new List<double>();
        for (var k = 0; k < units.Count; k++)
        {
            var leftBound = k == 0 ? Math.Max(0, units[0].Start - maxSnapSeconds) : 0.5 * (units[k - 1].End + units[k].Start);
            var rightBound = k == units.Count - 1 ? units[k].End + maxSnapSeconds : 0.5 * (units[k].End + units[k + 1].Start);
            var winStart = Math.Max(leftBound, units[k].Start - maxSnapSeconds);
            var winEnd = Math.Min(rightBound, units[k].End + maxSnapSeconds);
            windows[k] = (winStart, winEnd);
            cutPoints.Add(winStart);
            cutPoints.Add(units[k].Start);
            cutPoints.Add(units[k].End);
            cutPoints.Add(winEnd);
        }
        cutPoints.Sort();

        // Divide notas nos limites das unidades/janelas para articular sílabas/palavras contíguas
        var fragments = new List<MusicReviewEvent>();
        var nextCut = 0;
        foreach (var note in mono)
        {
            var pts = new List<double> { note.Start };
            while (nextCut < cutPoints.Count && cutPoints[nextCut] <= note.Start + 1e-6) nextCut++;
            while (nextCut < cutPoints.Count && cutPoints[nextCut] < note.End - 1e-6)
            {
                var cut = cutPoints[nextCut++];
                if (cut - pts[^1] > 1e-6) pts.Add(cut);
            }
            if (note.End - pts[^1] > 1e-6) pts.Add(note.End);
            for (var i = 0; i + 1 < pts.Count; i++)
            {
                var frag = note.Clone();
                frag.Start = pts[i];
                frag.End = pts[i + 1];
                fragments.Add(frag);
            }
        }

        var revision = LyricsRevision(lyrics);
        var fitted = new List<MusicReviewEvent>();
        var consumedIndices = new HashSet<int>();
        var firstFragment = 0;

        for (var k = 0; k < units.Count; k++)
        {
            var unit = units[k];
            var (winStart, winEnd) = windows[k];

            while (firstFragment < fragments.Count && fragments[firstFragment].End <= winStart + 1e-5) firstFragment++;
            List<int> Intersections(double start, double end)
            {
                var matches = new List<int>();
                for (var fi = firstFragment; fi < fragments.Count && fragments[fi].Start < end - 1e-5; fi++)
                {
                    var f = fragments[fi];
                    if (!consumedIndices.Contains(fi) && Math.Min(f.End, end) - Math.Max(f.Start, start) > 1e-5)
                        matches.Add(fi);
                }
                return matches;
            }
            var unitFragIndices = Intersections(unit.Start, unit.End);
            if (unitFragIndices.Count == 0) unitFragIndices = Intersections(winStart, winEnd);
            if (unitFragIndices.Count == 0) continue;

            foreach (var fi in unitFragIndices) consumedIndices.Add(fi);

            // Coalesce consecutivos de mesma nota dentro da unidade
            var unitNotes = new List<MusicReviewEvent>();
            foreach (var fi in unitFragIndices)
            {
                var cand = fragments[fi].Clone();
                if (unitNotes.Count > 0 && unitNotes[^1].Label == cand.Label)
                {
                    unitNotes[^1].End = Math.Max(unitNotes[^1].End, cand.End);
                    unitNotes[^1].Reviewed |= cand.Reviewed;
                }
                else
                {
                    unitNotes.Add(cand);
                }
            }

            // Absorve micro-oscilações transitórias (< 65 ms) não revisadas quando há melisma/transição
            while (unitNotes.Count > 1)
            {
                var shortIdx = -1;
                var minDur = 0.065;
                for (var j = 0; j < unitNotes.Count; j++)
                {
                    var d = unitNotes[j].End - unitNotes[j].Start;
                    if (!unitNotes[j].Reviewed && d < minDur)
                    {
                        minDur = d;
                        shortIdx = j;
                    }
                }
                if (shortIdx < 0) break;
                var targetIdx = shortIdx == 0 ? 1 : shortIdx == unitNotes.Count - 1 ? shortIdx - 1
                    : (unitNotes[shortIdx - 1].End - unitNotes[shortIdx - 1].Start >= unitNotes[shortIdx + 1].End - unitNotes[shortIdx + 1].Start ? shortIdx - 1 : shortIdx + 1);
                if (targetIdx < shortIdx)
                    unitNotes[targetIdx].End = unitNotes[shortIdx].End;
                else
                    unitNotes[targetIdx].Start = unitNotes[shortIdx].Start;
                unitNotes.RemoveAt(shortIdx);
            }

            // Encaixa exatamente em [unit.Start, unit.End] sem sobreposição
            if (unitNotes.Count == 1)
            {
                unitNotes[0].Start = unit.Start;
                unitNotes[0].End = unit.End;
            }
            else
            {
                var totalDur = unitNotes.Sum(n => Math.Max(1e-4, n.End - n.Start));
                var cursor = unit.Start;
                for (var j = 0; j < unitNotes.Count; j++)
                {
                    var share = (Math.Max(1e-4, unitNotes[j].End - unitNotes[j].Start) / totalDur) * (unit.End - unit.Start);
                    var nextEnd = j == unitNotes.Count - 1 ? unit.End : Math.Min(unit.End, cursor + share);
                    if (nextEnd <= cursor + 1e-6) nextEnd = Math.Min(unit.End, cursor + 1e-4);
                    unitNotes[j].Start = cursor;
                    unitNotes[j].End = nextEnd;
                    cursor = nextEnd;
                }
                unitNotes[^1].End = unit.End;
            }

            foreach (var note in unitNotes)
            {
                if (note.End <= note.Start + 1e-6) continue;
                var wasReviewed = note.Reviewed;
                var sameBinding = note.LineIndex == unit.Line && note.WordIndex == (unit.Scope == "phrase" ? null : unit.Word)
                    && note.LyricScope == unit.Scope && note.CharacterStart == (unit.Scope is "syllable" or "letter" ? unit.CharStart : null)
                    && note.CharacterLength == (unit.Scope is "syllable" or "letter" ? unit.CharLength : null);
                Bind(note, lyrics, unit.Line, unit.Word, unit.Scope, unit.CharStart, unit.CharLength, revision);
                note.Reviewed = wasReviewed && sameBinding;
                fitted.Add(note);
            }
        }

        // Preserva notas já aprovadas (Reviewed) fora das janelas da letra sem sobrepor notas encaixadas
        var outside = new List<MusicReviewEvent>();
        var firstFitted = 0;
        for (var fi = 0; fi < fragments.Count; fi++)
        {
            if (consumedIndices.Contains(fi) || !fragments[fi].Reviewed) continue;
            var kept = fragments[fi];
            while (firstFitted < fitted.Count && fitted[firstFitted].End <= kept.Start + 1e-5) firstFitted++;
            var overlaps = false;
            for (var j = firstFitted; j < fitted.Count && fitted[j].Start < kept.End - 1e-5; j++)
                if (Math.Min(fitted[j].End, kept.End) - Math.Max(fitted[j].Start, kept.Start) > 1e-5)
                {
                    overlaps = true;
                    break;
                }
            if (!overlaps) outside.Add(kept.Clone());
        }

        fitted = fitted.Concat(outside).OrderBy(n => n.Start).ThenBy(n => n.End).ToList();
        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < fitted.Count; i++)
        {
            if (i > 0 && fitted[i].Start < fitted[i - 1].End)
                fitted[i].Start = fitted[i - 1].End;
            if (!usedIds.Add(fitted[i].Id))
                fitted[i].Id = Guid.NewGuid().ToString("N");
        }
        return fitted.Where(n => n.End > n.Start + 1e-6).ToList();
    }

    internal static void ApplyVocalMelodyOptions(
        TrackEventReview review, KaraokeLyricsDocument? lyrics, KaraokeDetectionSettings settings,
        Func<double, double?>? lyricToReviewTime = null) =>
        ApplyVocalMelodyOptions(review, lyrics, settings.VocalMonophonicNoOverlap, settings.FitVocalNotesToLyrics,
            lyricToReviewTime, settings.VocalLyricSnapSeconds,
            (VocalPitchAnalyzer.HzToMidi(settings.VocalMinHz), VocalPitchAnalyzer.HzToMidi(settings.VocalMaxHz)));

    internal static void ApplyVocalMelodyOptions(
        TrackEventReview review,
        KaraokeLyricsDocument? lyrics,
        bool monophonicNoOverlap,
        bool fitToLyrics,
        Func<double, double?>? lyricToReviewTime = null,
        double maxSnapSeconds = 0.25,
        (double Min, double Max)? preferredMidiRange = null)
    {
        if (!monophonicNoOverlap && !fitToLyrics) return;
        var notes = review.Events.Where(e => e.Kind == "note").ToList();
        var others = review.Events.Where(e => e.Kind != "note").ToList();
        var processed = fitToLyrics && lyrics is { Lines.Count: > 0 }
            ? FitVocalNotesToLyrics(notes, lyrics, lyricToReviewTime, maxSnapSeconds, preferredMidiRange)
            : SeparateMonophonicNotes(notes, preferredMidiRange: preferredMidiRange);
        review.Events = others.Concat(processed).OrderBy(e => e.Start).ThenBy(e => e.End).ToList();
    }

    internal static int CountUnlinkedWords(KaraokeLyricsDocument? lyrics, IEnumerable<MusicReviewEvent> events,
        Func<double, double?>? lyricToReviewTime = null)
    {
        if (lyrics is null) return 0;
        var isCurrent = CreateLyricsRevisionMatcher(lyrics);
        var linked = events.Where(item => item.Kind == "note" && item.LineIndex.HasValue && item.WordIndex.HasValue &&
                isCurrent(item.LyricsRevision) && !string.IsNullOrEmpty(item.LyricText))
            .Select(item => (item.LineIndex!.Value, item.WordIndex!.Value)).ToHashSet();
        var count = 0;
        for (var li = 0; li < lyrics.Lines.Count; li++)
            for (var wi = 0; wi < lyrics.Lines[li].Words.Count; wi++)
            {
                var word = lyrics.Lines[li].Words[wi];
                if (lyricToReviewTime is null || lyricToReviewTime(word.Start) is double start &&
                    lyricToReviewTime(word.End) is double end && end > start)
                    if (!linked.Contains((li, wi))) count++;
            }
        return count;
    }

    internal static void Bind(MusicReviewEvent item, KaraokeLyricsDocument document, int line, int? word, string scope, int characterStart, int characterLength, string? revision = null)
    {
        if (line < 0 || line >= document.Lines.Count) throw new FormatException("Selecione uma frase válida.");
        if (scope is not ("phrase" or "word" or "syllable" or "letter")) throw new FormatException("Tipo de vínculo inválido.");
        var phrase = document.Lines[line];
        var text = phrase.Text;
        if (scope != "phrase")
        {
            if (word is not int index || index < 0 || index >= phrase.Words.Count) throw new FormatException("Selecione uma palavra válida.");
            text = phrase.Words[index].Text;
        }
        if (scope is "syllable" or "letter")
        {
            if (characterStart < 0 || characterLength < 1 || characterStart + characterLength > text.Length)
                throw new FormatException("O trecho precisa estar dentro da palavra selecionada.");
            text = text.Substring(characterStart, characterLength);
        }
        item.LyricScope = scope; item.LyricText = text; item.LineIndex = line; item.WordIndex = scope == "phrase" ? null : word;
        item.PhraseText = phrase.Text; item.WordText = word is int wi && wi >= 0 && wi < phrase.Words.Count ? phrase.Words[wi].Text : "";
        item.CharacterStart = scope is "syllable" or "letter" ? characterStart : null;
        item.CharacterLength = scope is "syllable" or "letter" ? characterLength : null;
        item.LyricsRevision = revision ?? LyricsRevision(document); item.Reviewed = false;
        item.LyricStart=item.LyricEnd=null;

    }

    internal static void Validate(TrackEventReview review)
    {
        if (review.TimeBase is not ("source" or "timeline") || review.Events is null || review.WordSourceIds is null) throw new FormatException("Base temporal da revisão inválida.");
        if (review.Events.Select(e => e.Id).Distinct().Count() != review.Events.Count) throw new FormatException("Eventos com IDs duplicados.");
        foreach (var item in review.Events)
        {
            if (string.IsNullOrWhiteSpace(item.Id) || item.Kind is not ("note" or "chord" or "beat" or "word") || !double.IsFinite(item.Start)
                || !double.IsFinite(item.End) || item.Start < 0 || item.End <= item.Start)
                throw new FormatException("Cada evento deve ter início ≥ 0 e fim maior que o início.");
            if(item.LyricStart.HasValue!=item.LyricEnd.HasValue||item.LyricStart is double ls&&(!double.IsFinite(ls)||ls<0||item.LyricEnd is not double le||!double.IsFinite(le)||le<=ls))throw new FormatException("O trecho da letra deve ter início ≥ 0 e fim maior que o início.");
            if (item.Kind == "word" && (string.IsNullOrWhiteSpace(item.Label) || string.IsNullOrEmpty(item.SourceWordId))) throw new FormatException("Palavra sem texto ou referência de origem.");
            if (item.Kind == "note") item.Midi = KaraokeAnalysisEditing.ParseNote(item.Label);
            if (item.Kind == "chord") KaraokeAnalysisEditing.ValidateChords([new(item.Label, null, item.Start, item.End)]);
            if (item.LyricScope is not ("phrase" or "word" or "syllable" or "letter")) throw new FormatException("Vínculo de letra inválido.");
            if (item.Confidence is double confidence && (!double.IsFinite(confidence) || confidence < 0 || confidence > 1)) throw new FormatException("Confiança da nota inválida.");
        }
    }
}
