using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using MaestriniDev.Services.MusicTutor;
using NAudio.Wave;

internal static class MaestroSongSummaryChecks
{
    internal static async Task RunAsync(Action<bool, string> assert, bool live)
    {
        var folder = Path.Combine(Path.GetTempPath(), "panda-maestro-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, "test.wav");
            using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(10000, 1)))
            {
                writer.WriteSamples(new float[5000], 0, 5000);
                writer.WriteSamples(Enumerable.Repeat(0.5f, 5000).ToArray(), 0, 5000);
            }
            var facts = PergunteAoMaestroIa.AnalyzeAudio(path, CancellationToken.None);
            assert(Math.Abs(facts.DurationSeconds - 1) < 0.001 && facts.NearSilencePercent == 50,
                "Maestro analyzes the complete file, including silence");
            assert(facts.RmsBySongDecileDbfs.Length == 10 && facts.RmsBySongDecileDbfs[0] == -120
                && facts.RmsBySongDecileDbfs[9] > -7, "Maestro preserves variation across the entire song");
            var four = new MaestroModel("qwen3:4b", "4", 2_500_000_000, "4B", "Q4_K_M");
            var eight = new MaestroModel("qwen3:8b", "8", 5_200_000_000, "8B", "Q4_K_M");
            assert(PergunteAoMaestroIa.ChooseModel([four, eight]) == eight, "Maestro selects installed Qwen3 8B by default");
            assert(PergunteAoMaestroIa.ChooseModel([four]) == four, "Maestro supports machines with only the smaller model");
            var missing = false;
            try { PergunteAoMaestroIa.ChooseModel([four], "missing"); } catch (InvalidOperationException) { missing = true; }
            assert(missing, "Explicit missing Maestro model is rejected without downloading anything");
            var input = new MaestroSongInput(path, "Teste técnico sem música", "", "");
            using var client = new HttpClient(new Handler(request =>
            {
                using var json = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                var root = json.RootElement;
                assert(root.GetProperty("model").GetString() == "qwen3:8b" && !root.GetProperty("think").GetBoolean(),
                    "Maestro sends independent model and short response settings");
                assert(root.GetProperty("options").GetProperty("num_ctx").GetInt32() == 4096 &&
                    root.GetProperty("format").GetProperty("required").GetArrayLength() == 4,
                    "Maestro requests four mandatory structured topics within a bounded context");
                var topics = new MaestroTopics("Estilo não identificado.", "Informação histórica indevida.", "Observação técnica.", "Avaliação limitada aos níveis.");
                return Envelope(JsonSerializer.Serialize(topics, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            }));
            var summary = await PergunteAoMaestroIa.GenerateAsync(client, new Uri("http://127.0.0.1:11434/api/chat"), input, facts, eight.Name, CancellationToken.None);
            assert(summary.HistoricalContext.StartsWith("Não há contexto histórico confirmado"),
                "Maestro cannot invent history when no factual context was supplied");
            assert(summary.Trivia.Contains("RMS") && !summary.Trivia.Contains("Observação técnica."),
                "Maestro trivia without references uses measured audio facts");
            using var invalidClient = new HttpClient(new Handler(_ => Envelope("{\"styleAndAesthetics\":\"missing topics\"}")));
            var invalid = false;
            try { await PergunteAoMaestroIa.GenerateAsync(invalidClient, new Uri("http://127.0.0.1:11434/api/chat"), input, facts, eight.Name, CancellationToken.None); }
            catch (JsonException) { invalid = true; }
            assert(invalid, "Maestro rejects responses missing any required topic");
            using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            var canceled = false;
            try { PergunteAoMaestroIa.AnalyzeAudio(path, cancellation.Token); } catch (OperationCanceledException) { canceled = true; }
            assert(canceled, "Maestro audio analysis honors cancellation");
            var calls = 0;
            using var cacheClient = new HttpClient(new Handler(_ =>
            {
                calls++;
                return Envelope(JsonSerializer.Serialize(new MaestroTopics("Estilo indefinido.", "Sem contexto.", "Dados técnicos.", "Sem julgamento artístico."),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            }));
            var cacheFolder = Path.Combine(folder, "cache");
            var first = await PergunteAoMaestroIa.SummarizeAsync(input, eight, false, null, CancellationToken.None, cacheFolder, cacheClient);
            var second = await PergunteAoMaestroIa.SummarizeAsync(input, eight, false, null, CancellationToken.None, cacheFolder, cacheClient);
            assert(!first.Cached && second.Cached && calls == 1, "Cached Maestro summary avoids a new inference");
            await PergunteAoMaestroIa.SummarizeAsync(input, eight, true, null, CancellationToken.None, cacheFolder, cacheClient);
            await PergunteAoMaestroIa.SummarizeAsync(input with { Title = "Outro título" }, eight, false, null, CancellationToken.None, cacheFolder, cacheClient);
            await PergunteAoMaestroIa.SummarizeAsync(input, eight with { Digest = "new-digest" }, false, null, CancellationToken.None, cacheFolder, cacheClient);
            assert(calls == 4, "Refresh, metadata changes and model updates invalidate the Maestro cache");

            // F14: orçamento progressivo do contexto complementar do Maestro
            var steps = new[]
            {
                new MaestroStepStatus("Letra e sincronia", "completed", "12 linhas"),
                new MaestroStepStatus("Notas da voz", "not_run"),
                new MaestroStepStatus("Partes da música", "failed", "Erro simulado de segmentação")
            };
            var manyParts = JsonSerializer.SerializeToElement(new
            {
                sections = Enumerable.Range(0, 40).Select(i => new { label = $"Sec{i}", start = i * 4.0, end = (i + 1) * 4.0 }).ToArray()
            });
            var manyTracks = Enumerable.Range(0, 20).Select(i => new MaestroTrackDigest(
                $"Track{i}", i % 2 == 0, 10 + i, 5 + i,
                Enumerable.Range(0, 20).Select(c => $"C{c}").ToArray())).ToArray();
            var wideJson = PergunteAoMaestroIa.BuildSupplementalAnalysisContext(
                new("Música", "Artista"), null, "", steps, manyParts, songPartsStale: false, manyTracks,
                effectiveMix: null, totalBudgetBytes: 56_000, maxSupplementBytes: 6_000);
            using (var parsedWide = JsonDocument.Parse(wideJson))
            {
                var rootEl = parsedWide.RootElement;
                assert(rootEl.GetProperty("steps").EnumerateArray().Any(s => s.GetProperty("status").GetString() == "not_run")
                    && rootEl.GetProperty("steps").EnumerateArray().Any(s => s.GetProperty("status").GetString() == "failed")
                    && rootEl.GetProperty("omissions").GetProperty("omittedPartsCount").GetInt32() == 8
                    && rootEl.GetProperty("omissions").GetProperty("omittedTracksCount").GetInt32() == 4,
                    "Maestro supplemental context builds valid JSON with step statuses and exact omission counts");
            }
            var largeKnown = new MaestroSongContext("Música", "Artista", Lyrics: new string('a', 55_500));
            var tightJson = PergunteAoMaestroIa.BuildSupplementalAnalysisContext(
                largeKnown, null, "", steps, manyParts, songPartsStale: true, manyTracks,
                effectiveMix: null, totalBudgetBytes: 56_000, maxSupplementBytes: 6_000);
            using (var parsedTight = JsonDocument.Parse(tightJson))
            {
                var rootEl = parsedTight.RootElement;
                assert(rootEl.GetProperty("partsState").GetString() == "stale"
                    && rootEl.GetProperty("omissions").GetProperty("omittedPartsCount").GetInt32() == 40
                    && rootEl.GetProperty("omissions").GetProperty("omittedTracksCount").GetInt32() == 20,
                    "Maestro supplemental context degrades cleanly to valid JSON under tight budget");
            }
            if (live)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
                var models = await PergunteAoMaestroIa.ListModelsAsync(timeout.Token);
                foreach (var model in models.Where(m => m.Name is "qwen3:8b" or "qwen3:4b"))
                {
                    var timer = Stopwatch.StartNew();
                    var result = await PergunteAoMaestroIa.GenerateAsync(MaestriniDev.Services.PetAi.OllamaClient.Shared,
                        new Uri("http://127.0.0.1:11434/api/chat"), input, facts, model.Name, timeout.Token);
                    Console.WriteLine($"LIVE {model.Name}: {timer.Elapsed.TotalSeconds:F1} seconds\n" + JsonSerializer.Serialize(result));
                }
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    private static HttpResponseMessage Envelope(string content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new { done = true, done_reason = "stop",
            message = new { role = "assistant", content } }), Encoding.UTF8, "application/json")
    };
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(respond(request));
    }
}
