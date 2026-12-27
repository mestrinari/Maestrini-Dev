using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor;

internal sealed class KaraokeViewLayout
{
    public ReviewedLeadSheetOptions? LeadSheet { get; set; }
    public LeadSheetArrangement? ScoreArrangement { get; set; }
    public Dictionary<string, bool> Expanded { get; set; } = [];
    public Dictionary<string, double> Sizes { get; set; } = [];
    public Dictionary<string, string> Grids { get; set; } = [];
    public Dictionary<string, WaveformViewState> Waves { get; set; } = [];
    public Dictionary<string, int> Tabs { get; set; } = [];
    public Dictionary<string, EventTableViewState> Tables { get; set; } = [];
    public Dictionary<string, InstrumentViewPreset> Presets { get; set; } = [];
    internal KaraokeViewLayout Clone() => JsonSerializer.Deserialize<KaraokeViewLayout>(JsonSerializer.Serialize(this))!;
}
internal sealed class EventTableViewState
{
    public string? PresetId { get; set; }
    public bool PresetWasAutomatic { get; set; }
    public bool Words { get; set; } = true;
    public bool Notes { get; set; } = true;
    public bool Chords { get; set; } = true;
    public bool Beats { get; set; } = true;
    public List<string> HiddenColumns { get; set; } = [];
    public List<EventTableSort> Sort { get; set; } = [new() { Property = "Start" }, new() { Property = "End" }];
    internal EventTableViewState Clone() => new() { PresetId = PresetId, PresetWasAutomatic = PresetWasAutomatic, Words = Words, Notes = Notes, Chords = Chords, Beats = Beats, HiddenColumns = HiddenColumns.ToList(), Sort = Sort.Select(s => new EventTableSort { Property = s.Property, Descending = s.Descending }).ToList() };
}
internal sealed class InstrumentViewPreset
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Notes { get; set; }
    public bool Chords { get; set; }
    public bool Beats { get; set; }
    internal InstrumentViewPreset Clone() => new() { Id = Id, Name = Name, Notes = Notes, Chords = Chords, Beats = Beats };
    internal static InstrumentViewPreset? MatchName(string name)
    {
        var normalized = string.Concat(name.Normalize(System.Text.NormalizationForm.FormD).Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)).ToLowerInvariant();
        var tokens = System.Text.RegularExpressions.Regex.Split(normalized, "[^a-z]+").Where(t => t.Length > 0).ToHashSet();
        bool Has(params string[] names) => names.Any(tokens.Contains);
        var key = Has("drum", "drums", "bateria", "percussao", "percussion") ? "drums" : Has("bass", "baixo") ? "bass" :
            Has("vocals", "vocal", "voz", "voice", "singer") ? "vocals" : Has("piano", "keys", "keyboard", "teclado", "teclas") ? "piano" :
            Has("violao", "acoustic", "acustica", "acustico", "nylon", "ukulele") ? "guitar" : Has("guitar", "guitars", "guitarra") ? "electric" : null;
        return key is null ? null : BuiltIns.First(p => p.Id == "builtin:" + key);
    }
    internal static IReadOnlyList<InstrumentViewPreset> BuiltIns { get; } = [
        new() { Id = "builtin:all", Name = "Todos os eventos", Notes = true, Chords = true, Beats = true },
        new() { Id = "builtin:guitar", Name = "Violão · acordes e batidas", Chords = true, Beats = true },
        new() { Id = "builtin:electric", Name = "Guitarra · notas e acordes", Notes = true, Chords = true },
        new() { Id = "builtin:vocals", Name = "Voz · notas e batidas", Notes = true, Beats = true },
        new() { Id = "builtin:bass", Name = "Baixo · notas e batidas", Notes = true, Beats = true },
        new() { Id = "builtin:drums", Name = "Bateria · batidas", Beats = true },
        new() { Id = "builtin:piano", Name = "Piano · notas, acordes e batidas", Notes = true, Chords = true, Beats = true }
    ];
}

internal sealed class EventTableSort
{
    public string Property { get; set; } = "Start";
    public bool Descending { get; set; }
}

internal sealed class WaveformViewState
{
    public bool BeatGrid {get;set;}=true;
    public bool SnapRhythm {get;set;}=true;
    public bool SnapLyrics {get;set;}=true;
    public int SnapDivision {get;set;}=2;
    public bool Words { get; set; } = true;
    public double Zoom { get; set; } = 1;
    public double VerticalZoom { get; set; } = 1;
    public double NoteShare { get; set; } = 0.5;
    public double HorizontalOffset { get; set; }
    public double VerticalOffset { get; set; }
    public bool Notes { get; set; } = true;
    public bool Chords { get; set; } = true;
    public bool Beats { get; set; } = true;
    public bool Wave { get; set; } = true;
    public bool Behind { get; set; }
}

internal sealed record StemTrackState(string Name, string Path, bool Enabled, bool Muted, bool Solo,
    float VolumeDb, float Pan, double TrimStart, double TrimEnd, double Offset, double FadeIn = 0, double FadeOut = 0,
    StemWaveIdentity? Source = null, string? TrackId = null)
{
    internal StemMixTrack CreateTrack() => new(Name, Path, Enabled)
    {
        Id = TrackId ?? Guid.NewGuid().ToString("N"),
        Muted = Muted,
        Solo = Solo,
        VolumeDb = VolumeDb,
        Pan = Pan
    };
}

internal sealed record StemWaveIdentity(int SampleRate, int Channels, long Frames);

internal sealed record StemExportSettings(bool ExportLoop,
    [property: JsonConverter(typeof(JsonStringEnumConverter<StemMixdown.Encoding>))] StemMixdown.Encoding Encoding, int? NormalizeDb = null)
{
    internal static StemExportSettings Default { get; } = new(false, StemMixdown.Encoding.Float32);
}

internal sealed record SavedKaraokeDocument(KaraokeLyricsDocument? Lyrics, VocalPitchReference? Pitch, string Draft);

internal sealed record StemMixerSession(int Version, StemTrackState[] Tracks, float MasterDb, double Playhead,
    bool Wasapi, int BufferMs, string DriverLatency, StemLoopRegion? Loop = null,
    bool? RepeatLoop = null, bool LoopEndsAtMixEnd = false, StemExportSettings? Export = null,
    double KaraokeOffsetMs = 0, int? KaraokeVocalsTrack = null)
{
    public SavedKaraokeDocument? SavedKaraoke { get; init; }
    public KaraokeLyricsDocument? PlaybackLyrics { get; init; }
    public KaraokeViewLayout ViewLayout { get; init; } = new();
    internal bool ShouldRepeat => RepeatLoop ?? (Loop is not null);
    public Dictionary<string, List<JsonElement>> InstrumentHistory { get; init; } = [];
    public Dictionary<string, string> ChordReplacements { get; init; } = [];
    public JsonElement? SongParts { get; init; }
    public bool SongPartsStale { get; init; }
    public MusicReviewState Review { get; init; } = new();
    public Dictionary<string, JsonElement> InstrumentAnalyses { get; init; } = [];
    public KaraokeDetectionSettings? Detection { get; init; }
    // Optional package document, hydrated by the package importer rather than embedded in the mix session.
    internal MaestroSongSummary? MaestroSummary { get; init; }
    internal string? PackagePath { get; init; }
    internal string? LyricsDraft { get; init; }
    internal MaestroSongContext? MaestroContext { get; init; }
    internal MaestroReferenceSheet[] MaestroReferences { get; init; } = [];
    internal StemExportSettings ExportSettings => Export ?? StemExportSettings.Default;

    internal const string Extension = ".pandamix";
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal sealed record MissingSource(string Path, StemTrackState[] Tracks);

    private const int MaximumBytes = 64 * 1024 * 1024;
    internal const int WarningBytes = 48 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false
    };

    internal void Validate()
    {
        Detection?.Validate();
        if (SavedKaraoke?.Lyrics is { } lyrics) KaraokeSynchronizer.Validate(lyrics);
        if (PlaybackLyrics is { } playback) KaraokeSyllableAlignment.ValidateForPlayback(playback);
        if (SavedKaraoke?.Pitch is { } pitch) VocalPitchAnalyzer.Validate(pitch);
        if (ViewLayout is null || ViewLayout.Expanded is null || ViewLayout.Sizes is null || ViewLayout.Grids is null || ViewLayout.Waves is null || ViewLayout.Tabs is null || ViewLayout.Presets is null || ViewLayout.Presets.Any(p => p.Value is null || p.Key != p.Value.Id || !p.Key.StartsWith("user:", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(p.Value.Name) || p.Value.Name.Length > 80) || ViewLayout.Tables is null || ViewLayout.Tables.Values.Any(t => t is null || t.HiddenColumns is null || t.Sort is null || t.Sort.Any(s => s is null || string.IsNullOrWhiteSpace(s.Property)))
            || ViewLayout.Sizes.Values.Any(v => !double.IsFinite(v) || v < 0 || v > 100000)
            || ViewLayout.Waves.Values.Any(w => w is null || !double.IsFinite(w.Zoom) || !double.IsFinite(w.VerticalZoom) || !double.IsFinite(w.NoteShare) || !double.IsFinite(w.HorizontalOffset) || !double.IsFinite(w.VerticalOffset)))
            throw new InvalidDataException("Layout inválido.");
        if (InstrumentAnalyses is null || InstrumentHistory is null || ChordReplacements is null
            || InstrumentHistory.Values.Any(value => value is null) || ChordReplacements.Values.Any(value => value is null))
            throw new InvalidDataException("Metadados das análises instrumentais inválidos.");
        if (SongParts is { } parts) Rhythm.StructureEstimate.Parse(parts.GetRawText());
        if (Review is null || Review.Version != 1 || Review.Tracks is null || Review.Drafts is null || Review.Drafts.Values.Any(d => d is null) || Review.Revisions is null
            || Review.OriginalVoiceRuns is null || Review.OriginalHarmonyRuns is null || Review.RawVoiceRuns is null || Review.VoiceReferences is null || Review.VoiceReferenceIds is null || Review.HarmonyReferences is null)
            throw new InvalidDataException("Dados de revisão musical inválidos.");
        try
        {
            foreach (var reviewed in Review.Tracks.Values) MusicEventReview.Validate(reviewed);
            foreach (var revisions in Review.Revisions.Values)
                foreach (var reviewed in revisions) MusicEventReview.Validate(reviewed);
        }
        catch (Exception error) when (error is FormatException or NullReferenceException) { throw new InvalidDataException("Revisão musical inválida.", error); }
        if (Tracks is not null)
        {
            var ids = Tracks.Where(t => t?.TrackId is not null).Select(t => t.TrackId!).ToArray();
            if (ids.Any(id => !Guid.TryParseExact(id, "N", out _) && !Guid.TryParse(id, out _)) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
                throw new InvalidDataException("Identificadores de trilha inválidos ou duplicados.");
        }
        if (Version != 1 || Tracks is null || Tracks.Length > 256
            || !double.IsFinite(KaraokeOffsetMs) || KaraokeOffsetMs is < -300 or > 300
            || (KaraokeVocalsTrack is { } vocal && (vocal < 0 || vocal >= Tracks.Length))
            || !float.IsFinite(MasterDb) || MasterDb is < -60 or > 6
            || !double.IsFinite(Playhead) || Playhead < 0
            || BufferMs is not (120 or 200 or 400) || DriverLatency is not ("low" or "default" or "stable"))
            throw new InvalidDataException("A sessão da mesa está inválida ou usa uma versão incompatível.");
        if (Loop is { } loop && (!double.IsFinite(loop.Start) || !double.IsFinite(loop.End) || loop.Start < 0
            || loop.End <= loop.Start))
            throw new InvalidDataException("A sessão contém um intervalo de loop inválido.");

        if ((Loop is null && (ShouldRepeat || LoopEndsAtMixEnd || ExportSettings.ExportLoop))
            || !Enum.IsDefined(ExportSettings.Encoding) || !StemMixdown.ValidTarget(ExportSettings.NormalizeDb))
            throw new InvalidDataException("A sessão contém ajustes de loop ou exportação inválidos.");

        foreach (var track in Tracks)
        {
            if (track is null || string.IsNullOrWhiteSpace(track.Name) || string.IsNullOrWhiteSpace(track.Path)
                || !float.IsFinite(track.VolumeDb) || track.VolumeDb is < -60 or > 6
                || !float.IsFinite(track.Pan) || track.Pan is < -1 or > 1
                || !double.IsFinite(track.TrimStart) || !double.IsFinite(track.TrimEnd) || track.TrimStart < 0
                || track.TrimEnd < track.TrimStart || !double.IsFinite(track.FadeIn) || !double.IsFinite(track.FadeOut)
                || track.FadeIn < 0 || track.FadeOut < 0 || !double.IsFinite(track.Offset) || track.Offset is < 0 or > 86400)
                throw new InvalidDataException("A sessão contém uma faixa com ajustes inválidos.");
            if (track.Source is { } source && (source.SampleRate <= 0 || source.Channels is not (1 or 2) || source.Frames < 0))
                throw new InvalidDataException("A sessão contém dados inválidos de um WAV.");
        }
    }

    internal (int SerializedBytes, bool ApproachingLimit) MeasureSerializedSize()
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);
        return (bytes.Length, bytes.Length >= WarningBytes);
    }

    internal StemMixerSession CompactHistoryForLimit(int targetBytes = 56 * 1024 * 1024)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);
        if (bytes.Length <= targetBytes) return this;

        static List<T> KeepEnds<T>(IReadOnlyList<T> items) =>
            items.Count <= 2 ? items.ToList() : [items[0], items[^1]];

        var review = Review.Clone();
        var compactedHistory = InstrumentHistory.ToDictionary(
            p => p.Key,
            p => KeepEnds(p.Value),
            StringComparer.Ordinal);
        review.Revisions = review.Revisions.ToDictionary(
            p => p.Key,
            p => KeepEnds(p.Value),
            StringComparer.Ordinal);
        review.OriginalHarmonyRuns = KeepEnds(review.OriginalHarmonyRuns);
        review.RawVoiceRuns = KeepEnds(review.RawVoiceRuns);
        review.LyricsAnalyses = KeepEnds(review.LyricsAnalyses);

        if (review.OriginalVoiceRuns.Count > 2)
        {
            var keepIndices = new SortedSet<int> { 0, review.OriginalVoiceRuns.Count - 1 };
            foreach (var refIdx in review.VoiceReferenceIds.Values)
            {
                if (refIdx >= 0 && refIdx < review.OriginalVoiceRuns.Count)
                    keepIndices.Add(refIdx);
            }
            var indexMap = new Dictionary<int, int>();
            var newRuns = new List<VocalPitchReference>(keepIndices.Count);
            foreach (var oldIdx in keepIndices)
            {
                indexMap[oldIdx] = newRuns.Count;
                newRuns.Add(review.OriginalVoiceRuns[oldIdx]);
            }
            review.OriginalVoiceRuns = newRuns;
            foreach (var key in review.VoiceReferenceIds.Keys.ToArray())
            {
                var oldIdx = review.VoiceReferenceIds[key];
                review.VoiceReferenceIds[key] = indexMap.TryGetValue(oldIdx, out var mapped) ? mapped : -1;
            }
        }

        return this with
        {
            InstrumentHistory = compactedHistory,
            Review = review
        };
    }

    internal async Task SaveAsync(string path, CancellationToken token = default)
    {
        Validate();
        path = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Salve a sessão com a extensão .pandamix.");
        var folder = Path.GetDirectoryName(path)!;
        var relative = this with
        {
            Tracks = Tracks.Select(track => track with { Path = Path.GetRelativePath(folder, track.Path) }).ToArray()
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(relative, JsonOptions);
        if (bytes.Length > MaximumBytes)
        {
            var compacted = relative.CompactHistoryForLimit(MaximumBytes);
            bytes = JsonSerializer.SerializeToUtf8Bytes(compacted, JsonOptions);
        }
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("A sessão excede o limite de 64 MiB.");
        var temporary = Path.Combine(folder, $".panda-mesa-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static async Task<StemMixerSession> LoadAsync(string path, CancellationToken token = default, bool allowMissing = false)
    {
        path = Path.GetFullPath(path);
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        if (input.Length > MaximumBytes)
            throw new InvalidDataException("A sessão excede o limite de 64 MiB.");
        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        if (input.ReadByte() != -1)
            throw new InvalidDataException("O arquivo mudou durante a leitura.");
        var session = JsonSerializer.Deserialize<StemMixerSession>(bytes, JsonOptions)
            ?? throw new InvalidDataException("O arquivo de sessão está vazio.");
        session.Validate();
        var folder = Path.GetDirectoryName(path)!;
        var tracks = session.Tracks.Select(track => track with { Path = Path.GetFullPath(track.Path, folder) }).ToArray();
        var missing = allowMissing ? null : tracks.FirstOrDefault(track => !File.Exists(track.Path));
        if (missing is not null)
            throw new FileNotFoundException($"WAV ausente na sessão: {missing.Name}. Caminho esperado: {missing.Path}", missing.Path);
        return session with { Tracks = tracks };
    }

    internal async Task<StemMixerSession?> RelinkAsync(Func<MissingSource, string?, string?> locate, CancellationToken token = default)
    {
        var missing = Tracks.Where(track => !File.Exists(track.Path)).GroupBy(track => track.Path, PathComparer)
            .Select(group => new MissingSource(group.Key, group.ToArray())).ToArray();
        if (missing.Length == 0) return this;

        var replacements = new Dictionary<string, string>(PathComparer);
        foreach (var source in missing)
        {
            string? failure = null;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var selected = locate(source, failure);
                if (selected is null) return null;
                try
                {
                    var path = Path.GetFullPath(selected);
                    await Task.Run(() => ValidateReplacement(source, path), token);
                    replacements.Add(source.Path, path);
                    break;
                }
                catch (Exception error) when (error is IOException or InvalidDataException
                    or UnauthorizedAccessException or ArgumentException or FormatException)
                {
                    failure = error.Message;
                }
            }
        }

        return this with
        {
            Tracks = Tracks.Select(track => replacements.TryGetValue(track.Path, out var path) ? track with { Path = path } : track)
                .ToArray()
        };
    }

    private static void ValidateReplacement(MissingSource missing, string path)
    {
        using var reader = new WaveFileReader(path);
        var format = reader.WaveFormat;
        if (format.Channels is not (1 or 2) || format.SampleRate <= 0 || reader.BlockAlign <= 0)
            throw new InvalidDataException("Escolha um WAV mono ou estéreo válido.");

        _ = reader.ToSampleProvider();
        var frames = reader.Length / reader.BlockAlign;
        var source = new StemWaveIdentity(format.SampleRate, format.Channels, frames);
        foreach (var track in missing.Tracks)
        {
            if (track.Source is { } expected)
            {
                if (source != expected)
                    throw new InvalidDataException($"O WAV escolhido para {track.Name} precisa ter {expected.SampleRate} Hz, "
                        + $"{expected.Channels} canal(is) e {expected.Frames} quadros.");
            }
            else if (track.TrimEnd > (frames + 1d) / format.SampleRate)
            {
                throw new InvalidDataException($"O WAV escolhido é curto demais para os cortes de {track.Name}.");
            }
        }
    }
}
