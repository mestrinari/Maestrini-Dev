using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace MaestriniDev.Services.MusicTutor;

internal sealed record MusicBrainzRecording(string Id, string Title, string Artist, string Description, int Score,
    double? DurationSeconds, string ReleasePreview)
{
    public string Display => $"{Artist} — {Title} · {(DurationSeconds is { } seconds ? TimeSpan.FromSeconds(seconds).ToString(@"m\:ss") : "duração ?")} · {Description}\n{ReleasePreview} · score de busca {Score}";
}
internal sealed record MusicBrainzRelease(string? Id, string Title, string? Date, string Status, string PrimaryType = "")
{
    public string Display => $"{Title} · {Date ?? "data desconhecida"} · {PrimaryType} · {Status}";
}
internal sealed record MusicBrainzWork(string? Id, string Title, string Attributes)
{
    public string Display => $"{Title} · {Attributes}";
}
internal sealed record MusicBrainzRecordingDetails(MusicBrainzRecording Recording, MusicBrainzRelease[] Releases,
    MusicBrainzWork[] Works, string[] Isrcs);

internal sealed class MusicBrainzClient(HttpClient? http = null, string? cacheFolder = null)
{
    internal const string UserAgent = "PandaMaestro/1.0 (+https://github.com/mestrinari/Maestrini-Dev)";
    private static readonly HttpClient Shared = new(new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All })
        { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly SemaphoreSlim Requests = new(1, 1);
    private static long _lastRequest;
    private readonly HttpClient _http = http ?? Shared;
    private readonly string _cache = cacheFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Panda", "Maestro", "MusicBrainz");
    private const int MaximumBytes = 2 * 1024 * 1024;

    internal static string SearchQuery(string title, string artist, string? album = null, bool? live = null)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200 || artist.Length > 200)
            throw new ArgumentException("Informe um título de até 200 caracteres para consultar o MusicBrainz.");
        static string Phrase(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        if (album?.Length > 300) throw new ArgumentException("Nome de álbum excessivo.");
        return "recording:" + Phrase(title.Trim()) + (string.IsNullOrWhiteSpace(artist) ? "" : " AND artist:" + Phrase(artist.Trim()))
            + (string.IsNullOrWhiteSpace(album) ? "" : " AND release:" + Phrase(album.Trim()))
            + (live is null ? "" : live.Value ? " AND comment:live" : " AND NOT comment:live");
    }

    internal async Task<MusicBrainzRecording[]> SearchAsync(string title, string artist, CancellationToken token, string? album = null, bool? live = null)
    {
        using var json = await GetAsync("recording?query=" + Uri.EscapeDataString(SearchQuery(title, artist, album, live)) + "&limit=25&fmt=json", token).ConfigureAwait(false);
        return Array(json.RootElement, "recordings").Select(item => new MusicBrainzRecording(Id(item), Text(item, "title"),
            ArtistCredit(item), Text(item, "disambiguation"), Number(item, "score"), Duration(item),
            string.Join("; ", Array(item, "releases").Take(3).Select(release => Text(release, "title") + " " + Text(release, "date")))))
            .OrderByDescending(recording => recording.Score).ToArray();
    }

    internal async Task<MusicBrainzRecordingDetails> GetRecordingAsync(string id, CancellationToken token)
    {
        ValidateId(id);
        using var json = await GetAsync($"recording/{id}?inc=isrcs%2Breleases%2Brelease-groups%2Bwork-rels%2Bartist-credits&fmt=json", token).ConfigureAwait(false);
        var root = json.RootElement;
        if (Id(root) != id) throw new InvalidDataException("O MusicBrainz devolveu outra gravação.");
        var recording = new MusicBrainzRecording(id, Text(root, "title"), ArtistCredit(root), Text(root, "disambiguation"), 0, Duration(root), "");
        var releases = Array(root, "releases").Select(release => new MusicBrainzRelease(Id(release), Text(release, "title"),
            NullableText(release, "date"), Text(release, "status"), release.TryGetProperty("release-group", out var group) && group.ValueKind == JsonValueKind.Object
                ? Text(group, "primary-type") : "")).OrderBy(release => release.Date ?? "9999", StringComparer.Ordinal).ToArray();
        var works = Array(root, "relations").Where(relation => Text(relation, "target-type") == "work" && Text(relation, "type") == "performance"
            && relation.TryGetProperty("work", out _)).Select(relation =>
            {
                var work = relation.GetProperty("work");
                return new MusicBrainzWork(Id(work), Text(work, "title"), string.Join(", ", Strings(relation, "attributes")));
            }).DistinctBy(work => work.Id).ToArray();
        return new(recording, releases, works, Strings(root, "isrcs"));
    }

    internal async Task<MaestroReferenceSheet> CollectAsync(MusicBrainzRecordingDetails details, MusicBrainzRelease? release,
        MusicBrainzWork? work, CancellationToken token)
    {
        var recording = details.Recording;
        ValidateId(recording.Id);
        if (release?.Id is not null && !details.Releases.Any(r => r == release)) throw new InvalidDataException("Edição não pertence à gravação selecionada.");
        if (work?.Id is not null && !details.Works.Any(w => w == work)) throw new InvalidDataException("Obra não pertence à gravação selecionada.");
        var sources = new List<MaestroReferenceSource>(); var facts = new List<MaestroReferenceFact>();
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var recordingSource = "mb-recording-" + recording.Id;
        sources.Add(new(recordingSource, $"MusicBrainz — gravação {recording.Title}", "MusicBrainz / MetaBrainz",
            "https://musicbrainz.org/recording/" + recording.Id, "API /ws/2/recording; edição escolhida pelo usuário", today,
            "Metadados do catálogo; consulta automática, pendente de revisão humana. Não contém áudio nem letra."));
        void Fact(string suffix, string topic, string claim, string source, string scope = "recording") => facts.Add(
            new("mb-" + recording.Id + "-" + suffix, topic, claim, [source], scope, "pendente"));
        Fact("identity", "identificacao", $"O catálogo MusicBrainz identifica a gravação {recording.Title} com crédito de artista {recording.Artist} e MBID {recording.Id}.", recordingSource);
        var composers = new List<string>(); string? iswc = null;
        if (work?.Id is { } workId)
        {
            ValidateId(workId);
            using var workJson = await GetAsync($"work/{workId}?inc=artist-rels&fmt=json", token).ConfigureAwait(false);
            var root = workJson.RootElement;
            if (Id(root) != workId) throw new InvalidDataException("O MusicBrainz devolveu outra obra.");
            var sourceId = "mb-work-" + workId;
            sources.Add(new(sourceId, $"MusicBrainz — obra {work.Title}", "MusicBrainz / MetaBrainz", "https://musicbrainz.org/work/" + workId,
                "API /ws/2/work; relações de autoria", today, "Metadados do catálogo, pendentes de revisão humana."));
            iswc = Strings(root, "iswcs").FirstOrDefault();
            foreach (var group in Array(root, "relations").Where(relation => Text(relation, "target-type") == "artist"
                && Text(relation, "type") is "composer" or "lyricist" or "writer" && relation.TryGetProperty("artist", out _))
                .GroupBy(relation => Text(relation, "type")))
            {
                var names = group.Select(relation => Text(relation.GetProperty("artist"), "name")).Where(name => name.Length > 0).Distinct().ToArray();
                if (group.Key == "composer") composers.AddRange(names);
                var label = group.Key switch { "composer" => "composição", "lyricist" => "autoria da letra", _ => "autoria geral (writer)" };
                Fact(group.Key, "creditos-" + group.Key, $"A obra está associada no MusicBrainz aos créditos de {label}: {string.Join(", ", names)}.", sourceId, "work");
            }
        }
        if (release?.Id is { } releaseId)
        {
            var sourceId = "mb-release-" + releaseId;
            sources.Add(new(sourceId, $"MusicBrainz — edição {release.Title}", "MusicBrainz / MetaBrainz", "https://musicbrainz.org/release/" + releaseId,
                "Edição retornada na consulta da gravação; não implica lançamento original", today, "Data da edição escolhida, possivelmente parcial."));
            Fact("release", "edicao-selecionada", $"A edição selecionada no catálogo é {release.Title}, com data registrada {release.Date ?? "desconhecida"}. Esta é a data da edição, não uma conclusão sobre a composição ou o lançamento original.", sourceId);
        }
        var description = string.IsNullOrWhiteSpace(recording.Description) ? "Gravação selecionada no MusicBrainz; versão não inferida." : recording.Description;
        if (!string.IsNullOrWhiteSpace(work?.Attributes)) description += " Atributos da relação com a obra: " + work.Attributes + ".";
        if (details.Works.Length > 1) description += " Há múltiplas obras associadas; o vínculo foi escolhido explicitamente.";
        var sheet = new MaestroReferenceSheet("proposta-1", "musicbrainz-recording-" + recording.Id,
            new(work?.Title ?? recording.Title, composers.Distinct().ToArray(), work?.Id, iswc),
            new(recording.Artist, release?.PrimaryType == "Album" ? release.Title : "", description, release?.Date, recording.Id, details.Isrcs.FirstOrDefault()),
            sources.ToArray(), facts.ToArray(), [], [], new("pendente"));
        MaestroReferenceStore.Validate(sheet); return sheet;
    }

    internal static MaestroReferenceSheet Merge(MaestroReferenceSheet? previous, MaestroReferenceSheet collected)
    {
        if (previous is null || previous.Recording.MusicBrainzRecordingId is { } oldId && oldId != collected.Recording.MusicBrainzRecordingId
            || !string.Equals(previous.Work.Title, collected.Work.Title, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(previous.Recording.Artist, collected.Recording.Artist, StringComparison.OrdinalIgnoreCase))
            return collected;
        // Retain manually sourced claims and IDs; fetched relationships are never passed through an LLM.
        var merged = collected with
        {
            SongId = previous.SongId,
            Sources = previous.Sources.Concat(collected.Sources).GroupBy(source => source.Id).Select(group => group.Last()).ToArray(),
            Facts = previous.Facts.Concat(collected.Facts).GroupBy(fact => fact.Id).Select(group => group.Last()).ToArray(),
            HumanObservations = previous.HumanObservations, AnalysisReferences = previous.AnalysisReferences,
            Work = collected.Work with { Composers = collected.Work.Composers.Length == 0 ? previous.Work.Composers : collected.Work.Composers },
            Recording = collected.Recording with { Album = string.IsNullOrWhiteSpace(collected.Recording.Album) ? previous.Recording.Album : collected.Recording.Album }
        };
        MaestroReferenceStore.Validate(merged); return merged;
    }

    private async Task<JsonDocument> GetAsync(string relative, CancellationToken token)
    {
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(relative)));
        var path = Path.Combine(_cache, key + ".json");
        if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromDays(7))
        {
            try
            {
                if (new FileInfo(path).Length <= MaximumBytes)
                    return JsonDocument.Parse(await File.ReadAllBytesAsync(path, token).ConfigureAwait(false));
            }
            catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException) { }
        }
        for (var attempt = 0; ; attempt++)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(25));
            await Requests.WaitAsync(deadline.Token).ConfigureAwait(false);
            byte[] bytes;
            try
            {
                if (_lastRequest != 0)
                {
                    var delay = TimeSpan.FromMilliseconds(1100) - Stopwatch.GetElapsedTime(_lastRequest);
                    if (delay > TimeSpan.Zero) await Task.Delay(delay, deadline.Token).ConfigureAwait(false);
                }
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://musicbrainz.org/ws/2/" + relative);
                request.Headers.UserAgent.ParseAdd(UserAgent);
                request.Headers.Accept.ParseAdd("application/json");
                _lastRequest = Stopwatch.GetTimestamp();
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                if (response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests)
                {
                    if (attempt >= 2) throw new HttpRequestException("MusicBrainz está ocupado. Tente novamente em alguns instantes.");
                    var retry = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 * (attempt + 1));
                    if (response.Headers.RetryAfter?.Date is { } retryDate) retry = retryDate - DateTimeOffset.UtcNow;
                    await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(retry.TotalSeconds, 1.1, 30)), deadline.Token).ConfigureAwait(false);
                    continue;
                }
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > MaximumBytes) throw new InvalidDataException("Resposta MusicBrainz excessiva.");
                using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
                using var output = new MemoryStream(); var buffer = new byte[8192]; int count;
                while ((count = await stream.ReadAsync(buffer, deadline.Token).ConfigureAwait(false)) > 0)
                {
                    if (output.Length + count > MaximumBytes) throw new InvalidDataException("Resposta MusicBrainz excessiva.");
                    output.Write(buffer, 0, count);
                }
                bytes = output.ToArray();
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException("A consulta ao MusicBrainz excedeu 25 segundos. Tente novamente.");
            }
            finally { Requests.Release(); }
            var result = JsonDocument.Parse(bytes);
            try
            {
                Directory.CreateDirectory(_cache);
                var temporary = Path.Combine(_cache, $".{Guid.NewGuid():N}.tmp");
                try { await File.WriteAllBytesAsync(temporary, bytes, token).ConfigureAwait(false); File.Move(temporary, path, true); }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            return result;
        }
    }

    private static void ValidateId(string id)
    {
        if (!Guid.TryParseExact(id, "D", out _)) throw new InvalidDataException("Identificador MusicBrainz inválido.");
    }
    private static string Id(JsonElement item) { var id = Text(item, "id"); ValidateId(id); return id; }
    private static string Text(JsonElement item, string key) => item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
    private static string? NullableText(JsonElement item, string key) => Text(item, key) is { Length: > 0 } value ? value : null;
    private static int Number(JsonElement item, string key) => item.TryGetProperty(key, out var value) && int.TryParse(value.ToString(), out var number) ? number : 0;
    private static double? Duration(JsonElement item) => item.TryGetProperty("length", out var length) && length.ValueKind == JsonValueKind.Number && length.TryGetDouble(out var ms) && ms > 0 ? ms / 1000 : null;
    private static JsonElement[] Array(JsonElement item, string key) => item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().ToArray() : [];
    private static string[] Strings(JsonElement item, string key) => Array(item, key).Where(value => value.ValueKind == JsonValueKind.String).Select(value => value.GetString()!).ToArray();
    private static string ArtistCredit(JsonElement item) => string.Concat(Array(item, "artist-credit").Select(credit =>
        (Text(credit, "name") is { Length: > 0 } name ? name : credit.TryGetProperty("artist", out var artist) ? Text(artist, "name") : "") + Text(credit, "joinphrase")));
}
