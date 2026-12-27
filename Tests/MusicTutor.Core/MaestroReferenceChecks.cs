using System.Net;
using System.Text;
using System.Text.Json;
using MaestriniDev.Services.MusicTutor;
using NAudio.Wave;

internal static class MaestroReferenceChecks
{
    internal static string FuelFixturePath => Path.Combine(AppContext.BaseDirectory, "Fixtures", "fuel.referencia.json");

    internal static async Task RunAsync(Action<bool, string> assert, bool live = false)
    {
        var root = Path.Combine(Path.GetTempPath(), "panda-reference-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var store = new MaestroReferenceStore(Path.Combine(root, "base"));
            var sheet = await store.ImportAsync(FuelFixturePath, CancellationToken.None);
            assert(sheet.Facts.Length == 6 && sheet.Sources.Length == 3 && sheet.Facts.All(f => f.ReviewStatus == "pendente"),
                "User's reference sheet imports without promoting pending facts");
            assert(MaestroReferenceStore.Match([sheet], new("Fuel", "Metallica")).Length == 1
                && MaestroReferenceStore.Match([sheet], new("Metallica - Fuel")).Length == 1, "Reference lookup resolves identity and common audio filenames");
            assert(MaestroReferenceStore.Match([sheet], new("Fuel", "Other artist")).Length == 0
                && MaestroReferenceStore.Match([sheet, sheet with { SongId = "live-version" }], new("Fuel", "Metallica")).Length == 0,
                "Reference lookup rejects unrelated artists and ambiguous recordings");
            var invalid = false;
            try { MaestroReferenceStore.Validate(sheet with { Facts = [sheet.Facts[0] with { SourceIds = ["missing"] }] }); }
            catch (InvalidDataException) { invalid = true; }
            assert(invalid, "Reference validation requires sources for every factual claim");
            var wave = Path.Combine(root, "original.wav");
            using (var writer = new WaveFileWriter(wave, new WaveFormat(44100, 16, 1))) writer.Write(new byte[88200], 0, 88200);
            var known = new MaestroSongContext("Fuel", "Metallica", Lyrics: "Texto de teste fornecido pelo usuário.",
                Harmony: new("G major", 0.7, "test", [new("G", "I", 0, 1)]));
            var input = new MaestroSongInput(wave, known.Title, known.Artist, "", known);
            var calls = 0;
            using var client = new HttpClient(new Handler(request =>
            {
                calls++;
                using var payload = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                using var context = JsonDocument.Parse(payload.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
                var song = context.RootElement.GetProperty("knownSong");
                assert(song.GetProperty("composers").GetArrayLength() == 3 && song.GetProperty("lyrics").GetString() == known.Lyrics
                    && song.GetProperty("harmony").GetProperty("sequencia_acordes").GetArrayLength() == 1,
                    "Maestro automatically receives authors, full supplied lyrics and existing chords");
                var topics = new MaestroTopics("Comentário estético.", "Informação da ficha [metallica-fuel-1997-studio:src-01].", "Curiosidade atribuída.", "Avaliação musical.");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
                { done = true, done_reason = "stop", message = new { role = "assistant", content = JsonSerializer.Serialize(topics, new JsonSerializerOptions(JsonSerializerDefaults.Web)) } }), Encoding.UTF8, "application/json") };
            }));
            var model = new MaestroModel("qwen3:8b", "test-digest", 5_200_000_000, "8B", "Q4_K_M");
            var first = await PergunteAoMaestroIa.SummarizeAsync(input, model, false, null, CancellationToken.None, Path.Combine(root, "cache"), client, store);
            var second = await PergunteAoMaestroIa.SummarizeAsync(input, model, false, null, CancellationToken.None, Path.Combine(root, "cache"), client, store);
            assert(first.Summary.References?.Length == 1 && first.Summary.Topics.HistoricalContext.StartsWith("Fichas pendentes") && second.Cached && calls == 1,
                "Maestro records source snapshots, flags pending history and reuses the cache");
            var updated = sheet with { Facts = sheet.Facts.Select(f => f with { ClaimInOwnWords = f.ClaimInOwnWords + " [Revisão de teste]" }).ToArray() };
            var updatePath = Path.Combine(root, "updated.json"); await File.WriteAllTextAsync(updatePath, JsonSerializer.Serialize(updated, MaestroReferenceStore.Json));
            await store.ImportAsync(updatePath, CancellationToken.None);
            await PergunteAoMaestroIa.SummarizeAsync(input, model, false, null, CancellationToken.None, Path.Combine(root, "cache"), client, store);
            assert(calls == 2 && (await store.ReadAllAsync(CancellationToken.None)).Length == 1, "Updating a sheet invalidates its cache without creating duplicate identities");
            var contextPath = Path.Combine(root, "maestro.context.json");
            await MaestroReferenceStore.SavePackageAsync(contextPath, new(first.Summary.KnownSong!, first.Summary.References!));
            var loaded = await MaestroReferenceStore.LoadPackageAsync(contextPath);
            assert(loaded.Song.Lyrics == known.Lyrics && loaded.References[0].Sources.Length == 3, "Portable song context preserves supplied lyrics, chords and sources offline");
            var repairedCalls=0;
            using var repairClient=new HttpClient(new Handler(request=>
            {
                repairedCalls++;using var body=JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                if(repairedCalls==2)assert(body.RootElement.GetProperty("messages").GetArrayLength()==4,"Citation repair includes the rejected output and an explicit correction instruction");
                var marker=repairedCalls==1?"not-provided:fake":"metallica-fuel-1997-studio:src-01";
                var topics=new MaestroTopics("Estilo informado.","Informação atribuída ["+marker+"].","Observação técnica.","Avaliação limitada.");
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{done=true,done_reason="stop",message=new{role="assistant",content=JsonSerializer.Serialize(topics,new JsonSerializerOptions(JsonSerializerDefaults.Web))}}),Encoding.UTF8,"application/json")};
            }));
            var repairInput=input with{KnownSong=first.Summary.KnownSong,References=[sheet]};
            var repaired=await PergunteAoMaestroIa.GenerateAsync(repairClient,new Uri("http://127.0.0.1:11434/api/chat"),repairInput,PergunteAoMaestroIa.AnalyzeAudio(wave,CancellationToken.None),model.Name,CancellationToken.None);
            assert(repairedCalls==2&&!repaired.HistoricalContext.Contains("not-provided"),"Maestro retries invalid citations once and accepts only identifiers from the supplied reference sheet");
            var rejectedCalls=0;
            using var rejectClient=new HttpClient(new Handler(_=>
            {
                rejectedCalls++;var topics=new MaestroTopics("Estilo.","Alegação [not-provided:fake].","Técnica.","Avaliação.");
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{done=true,done_reason="stop",message=new{role="assistant",content=JsonSerializer.Serialize(topics,new JsonSerializerOptions(JsonSerializerDefaults.Web))}}),Encoding.UTF8,"application/json")};
            }));
            var rejected=false;try{await PergunteAoMaestroIa.GenerateAsync(rejectClient,new Uri("http://127.0.0.1:11434/api/chat"),repairInput,PergunteAoMaestroIa.AnalyzeAudio(wave,CancellationToken.None),model.Name,CancellationToken.None);}catch(InvalidDataException){rejected=true;}
            assert(rejected&&rejectedCalls==2,"Repeated fabricated citations are rejected after the bounded repair attempt");
            if (live)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
                var models = await PergunteAoMaestroIa.ListModelsAsync(timeout.Token);
                var selected = PergunteAoMaestroIa.ChooseModel(models);
                var timer = System.Diagnostics.Stopwatch.StartNew();
                var reply = await PergunteAoMaestroIa.GenerateAsync(MaestriniDev.Services.PetAi.OllamaClient.Shared,
                    new Uri("http://127.0.0.1:11434/api/chat"), input with { KnownSong = first.Summary.KnownSong, References = [sheet] },
                    PergunteAoMaestroIa.AnalyzeAudio(wave, timeout.Token), selected.Name, timeout.Token);
                assert(reply.HistoricalContext.StartsWith("Fichas pendentes"), $"Real {selected.Name} validates four topics with references ({timer.Elapsed.TotalSeconds:F1} s)");
            }
        }
        finally { Directory.Delete(root, true); }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(respond(request));
    }
}
