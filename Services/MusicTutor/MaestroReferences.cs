using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MaestriniDev.Services.MusicTutor;

internal sealed record MaestroReferenceWork(string Title, string[] Composers, string? MusicBrainzWorkId = null, string? Iswc = null);
internal sealed record MaestroReferenceRecording(string Artist, string Album, string VersionDescription, string? ReleaseDate = null,
    string? MusicBrainzRecordingId = null, string? Isrc = null);
internal sealed record MaestroReferenceSource(string Id, string Title, string AuthorOrOrganization, string UrlOrBibliographicReference,
    string? PageOrTimecode = null, string? AccessedAt = null, string? LicenseOrUsageNotes = null);
internal sealed record MaestroReferenceFact(string Id, string Topic, string ClaimInOwnWords, string[] SourceIds,
    string ScopeWorkOrRecording, string ReviewStatus);
internal sealed record MaestroReferenceReview(string Status, string? Reviewer = null, string? ReviewedAt = null);
internal sealed record MaestroReferenceSheet(string SchemaVersion, string SongId, MaestroReferenceWork Work,
    MaestroReferenceRecording Recording, MaestroReferenceSource[] Sources, MaestroReferenceFact[] Facts,
    string[] HumanObservations, string[] AnalysisReferences, MaestroReferenceReview Review,
    string[]? SourceFieldsToFill = null, string[]? FactFieldsToFill = null);
internal sealed record MaestroSongContext(string Title, string Artist = "", string? SongId = null,
    string[]? Composers = null, string? Album = null, string? Lyrics = null, HarmonicSummary? Harmony = null,
    string[]? Instruments = null, MusicTutorSessionPayload? Analysis = null, JsonElement? AdditionalAnalysis = null,
    string HarmonyTimeBase = "source", bool HarmonyStale = false, bool HarmonyManuallyEdited = false);
internal sealed record MaestroPackageContext(MaestroSongContext Song, MaestroReferenceSheet[] References);

internal sealed class MaestroReferenceStore(string? folder = null)
{
    private readonly string _folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Panda", "Maestro", "Referencias");
    private static readonly SemaphoreSlim Gate = new(1, 1);
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, AllowDuplicateProperties = false, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true, UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    internal static void Validate(MaestroReferenceSheet sheet)
    {
        static bool Text(string? s, int max) => !string.IsNullOrWhiteSpace(s) && s.Length <= max;
        static bool Status(string? s) => s is "pendente" or "confirmado" or "divergente" or "descartado";
        if (sheet is null || sheet.SchemaVersion != "proposta-1" || !Text(sheet.SongId, 160)
            || sheet.Work is null || !Text(sheet.Work.Title, 200) || sheet.Work.Composers is null || sheet.Work.Composers.Length > 40
            || sheet.Work.Composers.Any(s => !Text(s, 200)) || sheet.Recording is null || !Text(sheet.Recording.Artist, 200)
            || sheet.Recording.Album is null || sheet.Recording.Album.Length > 300 || sheet.Recording.VersionDescription is null
            || sheet.Recording.VersionDescription.Length > 1000 || sheet.Sources is not { Length: > 0 and <= 100 }
            || sheet.Facts is null || sheet.Facts.Length > 100 || sheet.HumanObservations is null || sheet.HumanObservations.Length > 50
            || sheet.HumanObservations.Any(s => !Text(s, 2000)) || sheet.AnalysisReferences is null || sheet.AnalysisReferences.Length > 50
            || sheet.AnalysisReferences.Any(s => !Text(s, 2000)) || sheet.Review is null || !Status(sheet.Review.Status))
            throw new InvalidDataException("Ficha inválida: confira versão, identificação, fontes, fatos e revisão.");
        var sources = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in sheet.Sources)
            if (source is null || !Text(source.Id, 100) || !sources.Add(source.Id) || !Text(source.Title, 1000)
                || !Text(source.AuthorOrOrganization, 500) || !Text(source.UrlOrBibliographicReference, 2000)
                || source.PageOrTimecode?.Length > 1000 || source.LicenseOrUsageNotes?.Length > 2000)
                throw new InvalidDataException("Fonte inválida ou com identificador duplicado na ficha.");
        var facts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fact in sheet.Facts)
            if (fact is null || !Text(fact.Id, 100) || !facts.Add(fact.Id) || !Text(fact.Topic, 200)
                || !Text(fact.ClaimInOwnWords, 3000) || fact.SourceIds is not { Length: > 0 and <= 100 }
                || fact.SourceIds.Any(id => id is null || !sources.Contains(id)) || !Status(fact.ReviewStatus)
                || fact.ScopeWorkOrRecording is not ("work" or "recording"))
                throw new InvalidDataException("Fato inválido: cada afirmação precisa de fontes existentes e estado de revisão.");
        if (JsonSerializer.SerializeToUtf8Bytes(sheet, Json).Length > 256 * 1024)
            throw new InvalidDataException("A ficha excede 256 KiB.");
    }

    internal static MaestroReferenceSheet Parse(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > 256 * 1024) throw new InvalidDataException("A ficha excede 256 KiB.");
        var sheet = JsonSerializer.Deserialize<MaestroReferenceSheet>(json, Json) ?? throw new InvalidDataException("Ficha vazia.");
        Validate(sheet); return sheet;
    }

    internal static async Task SavePackageAsync(string path, MaestroPackageContext context)
    {
        ValidatePackage(context);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(context, Json)).ConfigureAwait(false);
    }

    internal static async Task<MaestroPackageContext> LoadPackageAsync(string path)
    {
        if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("Contexto do Maestro excede 1 MiB.");
        var context = JsonSerializer.Deserialize<MaestroPackageContext>(await File.ReadAllTextAsync(path).ConfigureAwait(false), Json)
            ?? throw new InvalidDataException("Contexto vazio.");
        ValidatePackage(context); return context;
    }

    private static void ValidatePackage(MaestroPackageContext context)
    {
        if (context is null || context.Song is null || context.References is null || context.References.Length > 16)
            throw new InvalidDataException("Contexto do Maestro inválido.");
        PergunteAoMaestroIa.ValidateKnownSong(context.Song);
        foreach (var reference in context.References) Validate(reference);
        if (JsonSerializer.SerializeToUtf8Bytes(context, Json).Length > 1024 * 1024) throw new InvalidDataException("Contexto do Maestro excede 1 MiB.");
    }

    internal async Task<MaestroReferenceSheet> ImportAsync(string path, CancellationToken token)
    {
        if (new FileInfo(path).Length > 256 * 1024) throw new InvalidDataException("A ficha excede 256 KiB.");
        var sheet = Parse(await File.ReadAllTextAsync(path, token).ConfigureAwait(false));
        return await SaveAsync(sheet, token).ConfigureAwait(false);
    }

    internal async Task<MaestroReferenceSheet> SaveAsync(MaestroReferenceSheet sheet, CancellationToken token)
    {
        Validate(sheet);
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sheet.SongId))) + ".json";
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_folder);
            var temporary = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(sheet, Json), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested(); File.Move(temporary, Path.Combine(_folder, name), true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        finally { Gate.Release(); }
        return sheet;
    }

    internal async Task<MaestroReferenceSheet[]> ReadAllAsync(CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!Directory.Exists(_folder)) return [];
            var result = new List<MaestroReferenceSheet>();
            foreach (var path in Directory.EnumerateFiles(_folder, "*.json").Take(2001))
            {
                token.ThrowIfCancellationRequested();
                if (result.Count == 2000) throw new InvalidDataException("A base excede 2000 fichas.");
                if (new FileInfo(path).Length > 256 * 1024) throw new InvalidDataException("Ficha excessiva na base: " + Path.GetFileName(path));
                result.Add(Parse(await File.ReadAllTextAsync(path, token).ConfigureAwait(false)));
            }
            return result.ToArray();
        }
        finally { Gate.Release(); }
    }

    private static string Normalize(string text) => new(text.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c))
        .Select(char.ToLowerInvariant).ToArray());

    internal static MaestroReferenceSheet[] Match(IEnumerable<MaestroReferenceSheet> sheets, MaestroSongContext context)
    {
        var available = sheets.Where(s => s.Review.Status != "descartado").ToArray();
        if (!string.IsNullOrWhiteSpace(context.SongId)) return available.Where(s => s.SongId == context.SongId).ToArray();
        var title = Normalize(context.Title); var artist = Normalize(context.Artist);
        var matches = available.Where(s => Normalize(s.Work.Title) == title && (artist.Length == 0 || Normalize(s.Recording.Artist) == artist)
            || artist.Length == 0 && (Normalize(s.Recording.Artist + s.Work.Title) == title || Normalize(s.Work.Title + s.Recording.Artist) == title)).ToArray();
        // Never choose a recording merely because it resembles another title or is the only imported sheet.
        return matches.Select(s => s.SongId).Distinct().Count() == 1 ? matches : [];
    }

    internal static MaestroSongContext Enrich(MaestroSongContext context, MaestroReferenceSheet[] references)
    {
        if (references.Length == 0) return context;
        var sheet = references[0];
        return context with { Title = sheet.Work.Title, Artist = string.IsNullOrWhiteSpace(context.Artist) ? sheet.Recording.Artist : context.Artist,
            SongId = context.SongId ?? sheet.SongId, Composers = context.Composers is { Length: > 0 } ? context.Composers : sheet.Work.Composers,
            Album = context.Album ?? sheet.Recording.Album };
    }
}
