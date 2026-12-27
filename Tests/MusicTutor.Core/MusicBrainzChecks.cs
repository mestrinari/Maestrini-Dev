using System.Net;
using System.Text;
using System.Text.Json;
using MaestriniDev.Services.MusicTutor;

internal static class MusicBrainzChecks
{
    private const string RecordingId = "11111111-1111-4111-8111-111111111111";
    private const string WorkId = "22222222-2222-4222-8222-222222222222";
    private const string ReleaseId = "33333333-3333-4333-8333-333333333333";

    internal static async Task RunAsync(Action<bool, string> assert, bool live)
    {
        var folder = Path.Combine(Path.GetTempPath(), "panda-mb-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var calls = 0;
            using var http = new HttpClient(new Handler(request =>
            {
                calls++;
                assert(request.Method == HttpMethod.Get && request.RequestUri!.Host == "musicbrainz.org"
                    && request.Headers.UserAgent.ToString().Contains("PandaMaestro/1.0"), "MusicBrainz uses identified metadata-only HTTPS requests");
                if (request.RequestUri!.AbsolutePath.Contains("/work/"))
                    return Json(new { id = WorkId, iswcs = new[] { "T-000000000-0" }, relations = new object[]
                    {
                        new { type = "composer", target_type = "artist", artist = new { name = "Compositor" } },
                        new { type = "lyricist", target_type = "artist", artist = new { name = "Letrista" } },
                        new { type = "writer", target_type = "artist", artist = new { name = "Autor geral" } }
                    } });
                if (request.RequestUri.AbsolutePath.Contains("/recording/"))
                    return Json(new { id = RecordingId, title = "Canção de teste", length = 240000,
                        artist_credit = new object[] { new { name = "Artista de teste", joinphrase = "" } }, isrcs = new[] { "TESTISRC001" },
                        releases = new[] { new { id = ReleaseId, title = "Álbum de teste", date = "2000", status = "Official", release_group = new { primary_type = "Album" } } },
                        relations = new object[] { new { type = "performance", target_type = "work", work = new { id = WorkId, title = "Canção de teste" }, attributes = new[] { "live" } },
                            new { type = "other", target_type = "work", work = new { id = "44444444-4444-4444-8444-444444444444", title = "Obra não executada" }, attributes = Array.Empty<string>() } } });
                return Json(new { recordings = new object[] { new { id = RecordingId, title = "Canção de teste", score = "100", length = (int?)null,
                    artist_credit = new object[] { new { name = "Artista de teste", joinphrase = "" } }, releases = Array.Empty<object>() } } });
            }));
            var client = new MusicBrainzClient(http, Path.Combine(folder, "cache"));
            var results = await client.SearchAsync("Canção de teste", "Artista de teste", CancellationToken.None);
            assert(results.Length == 1 && results[0].DurationSeconds is null && results[0].Score == 100, "MusicBrainz handles null durations and search score metadata");
            await client.SearchAsync("Canção de teste", "Artista de teste", CancellationToken.None);
            assert(calls == 1, "MusicBrainz search reuses its persistent cache");
            var details = await client.GetRecordingAsync(results[0].Id, CancellationToken.None);
            assert(details.Works.Length == 1 && details.Releases[0].Date == "2000", "MusicBrainz keeps partial edition dates and only performance work links");
            var sheet = await client.CollectAsync(details, details.Releases[0], details.Works[0], CancellationToken.None);
            assert(sheet.Work.Composers.SequenceEqual(new[] { "Compositor" }) && sheet.Facts.Any(f => f.Topic == "creditos-lyricist")
                && sheet.Facts.Any(f => f.Topic == "creditos-writer"), "MusicBrainz preserves composer, lyricist and writer roles separately");
            assert(sheet.Work.MusicBrainzWorkId == WorkId && sheet.Recording.MusicBrainzRecordingId == RecordingId
                && sheet.Work.Iswc == "T-000000000-0" && sheet.Recording.Isrc == "TESTISRC001" && sheet.Recording.Album == "Álbum de teste",
                "MusicBrainz identifiers and album metadata are copied deterministically without an LLM");
            assert(sheet.Review.Status == "pendente" && sheet.Facts.All(f => f.ReviewStatus == "pendente")
                && sheet.Sources.Length == 3 && !sheet.SongId.EndsWith("studio"), "Collected MusicBrainz sources remain pending without an invented studio version");
            var manual = sheet with { SongId = "manual-song", Recording = sheet.Recording with { MusicBrainzRecordingId = null },
                Sources = sheet.Sources.Append(new("manual", "Fonte manual", "Usuário", "Referência bibliográfica")).ToArray(),
                Facts = sheet.Facts.Append(new("manual-fact", "observacao", "Fato fornecido manualmente.", ["manual"], "work", "pendente")).ToArray() };
            var merged = MusicBrainzClient.Merge(manual, sheet);
            assert(merged.SongId == "manual-song" && merged.Facts.Any(f => f.Id == "manual-fact") && merged.Recording.MusicBrainzRecordingId == RecordingId,
                "MusicBrainz enrichment retains existing manually sourced facts");
            assert(MusicBrainzClient.Merge(manual with { Recording = manual.Recording with { MusicBrainzRecordingId = ReleaseId } }, sheet).SongId == sheet.SongId,
                "MusicBrainz refuses to merge different known recordings");
            assert(MusicBrainzClient.SearchQuery("A \"quoted\" title", "Artist").Contains("\\\"quoted\\\""), "MusicBrainz escapes quoted search phrases");
            assert(MusicBrainzClient.SearchQuery("Song", "Artist", "Album", false).Contains("release:\"Album\" AND NOT comment:live"),
                "MusicBrainz search can narrow by known release and explicitly exclude live comments");
            var invalid = false;
            try { await client.GetRecordingAsync("invalid-id", CancellationToken.None); } catch (InvalidDataException) { invalid = true; }
            assert(invalid, "MusicBrainz rejects invalid recording IDs before requesting data");
            var store = new MaestroReferenceStore(Path.Combine(folder, "references"));
            await store.SaveAsync(merged, CancellationToken.None);
            assert((await store.ReadAllAsync(CancellationToken.None))[0].Recording.MusicBrainzRecordingId == RecordingId,
                "MusicBrainz sheet is compatible with the Maestro reference store and portable JSON");
            var retryCalls = 0;
            using var busyHttp = new HttpClient(new Handler(_ =>
            {
                retryCalls++;
                if (retryCalls > 1) return Json(new { recordings = Array.Empty<object>() });
                var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
                return response;
            }));
            await new MusicBrainzClient(busyHttp, Path.Combine(folder, "busy-cache")).SearchAsync("Song", "Artist", CancellationToken.None);
            assert(retryCalls == 2, "MusicBrainz retries a temporary busy response with a bounded delay");
            if (live)
            {
                var actual = new MusicBrainzClient(cacheFolder: Path.Combine(folder, "live-cache"));
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var recordings = await actual.SearchAsync("Fuel", "Metallica", timeout.Token, "Reload", false);
                assert(recordings.Length > 0, "Live MusicBrainz search returns recording candidates for the user's example");
                var selected = recordings.First(); // Test transport only; production always asks the user to choose.
                var metadata = await actual.GetRecordingAsync(selected.Id, timeout.Token);
                var collected = await actual.CollectAsync(metadata, null, metadata.Works.Length == 1 ? metadata.Works[0] : null, timeout.Token);
                assert(collected.Recording.MusicBrainzRecordingId == selected.Id, "Live MusicBrainz lookup creates a valid sourced reference sheet");
                Console.WriteLine($"LIVE MusicBrainz: {recordings.Length} candidates; {metadata.Releases.Length} returned editions; {collected.Sources.Length} consulted sources. No live sheet saved to the user library.");
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(value).Replace("target_type", "target-type").Replace("artist_credit", "artist-credit")
            .Replace("release_group", "release-group").Replace("primary_type", "primary-type"), Encoding.UTF8, "application/json")
    };
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(respond(request));
    }
}
