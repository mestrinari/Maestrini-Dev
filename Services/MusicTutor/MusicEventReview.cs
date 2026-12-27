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
    internal static MusicReviewEvent SplitWord(MusicReviewEvent item, double time, int character)
    {
        if (item.Kind != "word" || character <= 0 || character >= item.Label.Length || !StringInfo.ParseCombiningCharacters(item.Label).Contains(character)) throw new FormatException("Escolha uma divisão entre os caracteres da palavra.");
        var text = item.Label; var after = Split(item, time);
        item.Label = item.LyricText = item.WordText = text[..character]; after.Label = after.LyricText = after.WordText = text[character..]; after.JoinWithPrevious = true; return after;
    }
    internal static string LyricsRevision(KaraokeLyricsDocument? document) => document is null ? "" :
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(document))));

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
