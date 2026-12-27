using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using MaestriniDev.Services.PetAi;

internal static class InferenceAdapterChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        const string streaming =
            "{\"message\":{\"role\":\"assistant\",\"content\":\"Olá\"},\"done\":false,\"logprobs\":[{\"token\":\"Olá\"}]}\n" +
            "{\"message\":{\"role\":\"assistant\",\"content\":\" mundo\"},\"done\":false,\"logprobs\":[{\"token\":\" mundo\"}]}\n" +
            "{\"message\":{\"role\":\"assistant\",\"content\":\"\"},\"done\":true,\"done_reason\":\"stop\",\"eval_count\":2,\"eval_duration\":1000000000}\n";
        using (var content = new StringContent(streaming, Encoding.UTF8, "application/x-ndjson"))
        using (var envelope = await OllamaClient.ReadJsonAsync(content, 4096, "limite", default))
            check(OllamaClient.ChatContent(envelope.RootElement, "ausente", "falha") == "Olá mundo" &&
                envelope.RootElement.GetProperty("eval_count").GetInt32() == 2,
                "stream Ollama recompõe a resposta estruturada e preserva métricas finais");
        using (var content = new StringContent(streaming[..streaming.LastIndexOf("{\"message", StringComparison.Ordinal)],
                   Encoding.UTF8, "application/x-ndjson"))
        {
            try
            {
                using var ignored = await OllamaClient.ReadJsonAsync(content, 4096, "limite", default);
                check(false, "stream Ollama incompleto é rejeitado");
            }
            catch (InvalidDataException)
            {
                check(true, "stream Ollama incompleto é rejeitado");
            }
        }
        InferenceRun.ClearEvents();
        var live = new InferenceRun("teste", "progresso", "modelo");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = live.ExecuteAsync(async run =>
        {
            run.Stage = "inference";
            run.ObserveProgress("  2%| | 17/1023 [00:29<28:03, 1.67s/it]");
            started.SetResult();
            await release.Task;
            run.Metrics.InputTokens = 10;
            run.Metrics.OutputTokens = 5;
            run.Metrics.InferenceMs = 1000;
            return true;
        }, default, local: false);
        await started.Task;
        InferenceRun.Event("Fish S2 Vulkan · referência verificada");
        InferenceRun.Event("Whisper Windows · segmento 1");
        var timeline = InferenceRun.RecentEvents();
        var fishEvent = timeline.IndexOf("Fish S2 Vulkan · referência verificada", StringComparison.Ordinal);
        check(fishEvent >= 0 && timeline.IndexOf("Whisper Windows · segmento 1", StringComparison.Ordinal) > fishEvent &&
            !timeline.Contains("Completed", StringComparison.Ordinal),
            "o histórico intercala motores por chegada durante a execução");
        check(InferenceRun.RunningOperations().Any(value => value.Contains("17/1023") && value.Contains("s/quadro")),
            "o monitor apresenta quadros e tempo por quadro durante a inferência");
        release.SetResult();
        await operation;
        check(InferenceRun.RecentEvents().Contains("5 tokens") && InferenceRun.RecentEvents().Contains("ms/token"),
            "o monitor conserva métricas finais de tokens e tempo por token");

        InferenceRun.ClearEvents();
        await new InferenceRun("fishSpeech", "speechSynthesis", "Panda", Path.Combine(Path.GetTempPath(), "panda-run-noop-" + Guid.NewGuid().ToString("N")))
            .ExecuteAsync(run =>
            {
                run.Details["frames"] = 26;
                run.Metrics.AudioSeconds = 1.21;
                return Task.FromResult(true);
            }, default, local: false);
        var fishLog = InferenceRun.RecentEvents();
        check(fishLog.Contains("26 quadros") && !fishLog.Contains("tokens indisponíveis"),
            "o monitor exibe quadros/áudio sem reportar tokens indisponíveis para síntese de voz");

        InferenceRun.ClearEvents();
        InferenceRun.Event("Fish S2 Vulkan · servidor pronto");
        InferenceRun.Event("ollama · chat · qwen3:4b · iniciada");
        var voiceOnly = InferenceRun.RecentEvents(InferenceEventCategory.Voice);
        var llmOnly = InferenceRun.RecentEvents(InferenceEventCategory.LlmAsr);
        check(voiceOnly.Contains("Fish S2 Vulkan", StringComparison.Ordinal) && !voiceOnly.Contains("ollama", StringComparison.Ordinal) &&
              llmOnly.Contains("ollama", StringComparison.Ordinal) && !llmOnly.Contains("Fish S2 Vulkan", StringComparison.Ordinal),
            "o filtro de logs separa eventos da IA de Voz dos eventos de Ollama/ASR");
        CheckPiperReleases(check);
        var root = Directory.CreateTempSubdirectory("panda-model-test-");
        try
        {
            var catalog = JsonNode.Parse(File.ReadAllText(InferenceModelRegistry.CatalogPath))!.AsObject();
            var path = Path.Combine(root.FullName, "catalog.json");
            var models = catalog["models"]!.AsArray();
            var extra = JsonNode.Parse("""{"id":"tiny-local","displayName":"Tiny local","runtime":"faster-whisper","repository":"Systran/faster-whisper-tiny"}""")!;
            models.Add(extra);
            File.WriteAllText(path, catalog.ToJsonString());
            var registry = InferenceModelRegistry.Load(path);
            check(registry.Resolve("faster-whisper", "tiny-local").Repository == "Systran/faster-whisper-tiny",
                "um modelo ASR adicional pode ser cadastrado sem alterar o adaptador");
            Reject<InvalidDataException>(() => registry.Resolve("whisper.net", "tiny-local"), check,
                "o catálogo rejeita um modelo selecionado para o runtime errado");
            models.Add(extra.DeepClone());
            File.WriteAllText(path, catalog.ToJsonString());
            Reject<InvalidDataException>(() => InferenceModelRegistry.Load(path), check, "o catálogo rejeita IDs duplicados no mesmo runtime");
        }
        finally { root.Delete(recursive: true); }

        using var http = new HttpClient(new Handler("""{"capabilities":["embedding"]}"""));
        var values = await OllamaClient.ReadCapabilitiesAsync(http, new Uri("http://127.0.0.1:11434/api/chat"), "known-model", default);
        check(values is ["embedding"], "a compatibilidade Ollama vem do endpoint de detalhes do modelo");
        Reject<InvalidOperationException>(() => OllamaClient.RequireCapability(values!, "/api/chat", "known-model"),
            check, "um modelo de embedding é recusado antes do chat quando sua capacidade é conhecida");
        OllamaClient.RequireCapability(values!, "/api/embed", "known-model");
        using var older = new HttpClient(new Handler("{}"));
        check(await OllamaClient.ReadCapabilitiesAsync(older, new Uri("http://127.0.0.1:11434/api/chat"), "legacy", default) is null,
            "um servidor antigo sem capacidades explícitas preserva a negociação pelo endpoint de inferência");
        using var incomplete = JsonDocument.Parse("""{"done":false,"message":{"content":"{}"}}""");
        Reject<InvalidDataException>(() => OllamaClient.ChatContent(incomplete.RootElement, "missing", "failed"), check,
            "o adaptador rejeita respostas incompletas antes de entregá-las ao serviço especializado");
    }

    private static void CheckPiperReleases(Action<bool, string> check)
    {
        var root = Directory.CreateTempSubdirectory("panda-piper-release-");
        try
        {
            foreach (var name in new[] { "pt_BR-panda-experimental", "pt_BR-panda-v2", "panda-candidato" })
            {
                File.WriteAllText(Path.Combine(root.FullName, name + ".onnx"), "voice");
                File.WriteAllText(Path.Combine(root.FullName, name + ".onnx.json"), "{}");
            }
            var longHash = new string('a', 64);
            var id = PiperRelease.Prefix + longHash[..16];
            var folder = Directory.CreateDirectory(Path.Combine(root.FullName, PiperRelease.DirectoryName, id));
            var model = Path.Combine(folder.FullName, "voice.onnx");
            var config = model + ".json";
            var publication = Path.Combine(folder.FullName, "publicacao.json");
            File.WriteAllText(model, "versioned sample");
            File.WriteAllText(config, "{}");
            check(InferenceModelRegistry.PiperVoices(root.FullName).ToHashSet().SetEquals(
                    new[] { "pt_BR-panda-experimental", "pt_BR-panda-v2" }),
                "Piper preserva as vozes v1 e v2 e oculta o candidato e a versão sem publicação");

            static string Digest(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
            var receipt = new PiperRelease(1, id, "panda-voz-" + longHash, "aprovado",
                Digest(model), Digest(config), longHash, longHash);
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            File.WriteAllText(publication, JsonSerializer.Serialize(receipt with { Status = "revisao" }, options));
            check(!InferenceModelRegistry.PiperVoices(root.FullName).Contains(id), "versões em revisão ficam fora do seletor Piper");
            File.WriteAllText(publication, JsonSerializer.Serialize(receipt, options));
            check(PiperRelease.Find(root.FullName, id) == receipt && InferenceModelRegistry.PiperVoices(root.FullName).Contains(id),
                "uma versão aprovada e íntegra aparece no seletor Piper");
            var wsl = new PetWslConfiguration(key => key == "MAESTRINI_PIPER_MODELS_WSL" ? "/modelos/" : null);
            check(wsl.Piper("script", "Brasil", id).ArgumentList[^1] == $"/modelos/Brasil/versoes/{id}/voice.onnx",
                "a síntese versionada usa o diretório publicado no WSL");
            File.WriteAllText(model, "corrompido");
            check(PiperRelease.Find(root.FullName, id) is null && !InferenceModelRegistry.PiperVoices(root.FullName).Contains(id),
                "a versão deixa de ser elegível quando o hash do ONNX diverge");
        }
        finally { root.Delete(recursive: true); }
    }

    internal static async Task CheckWslCancellationAsync(Action<bool, string> check)
    {
        var start = WslPythonProcess.Create("Ubuntu", "mestrinari", "/usr/bin/python3", "-c",
            "import os,time; print(os.getpid(),flush=True); time.sleep(30)");
        using var stdout = new SignallingStream();
        using var cancellation = new CancellationTokenSource();
        var operation = PetProcessRunner.RunAsync(start, Stream.Null, stdout, 1024, "worker ASR de teste",
            TimeSpan.FromSeconds(15), cancellation.Token);
        try { await stdout.Ready.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
        finally
        {
            cancellation.Cancel();
            try { await operation; }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }
        var pid = int.Parse(Encoding.UTF8.GetString(stdout.ToArray()).Trim(), System.Globalization.CultureInfo.InvariantCulture);
        var verify = WslPythonProcess.Create("Ubuntu", "mestrinari", "/usr/bin/python3", "-c",
            "from pathlib import Path; import sys,time; p=Path('/proc')/sys.argv[1]; end=time.monotonic()+3\n" +
            "while p.exists() and time.monotonic()<end: time.sleep(.05)\nsys.exit(int(p.exists()))", pid.ToString());
        await PetProcessRunner.RunAsync(verify, Stream.Null, Stream.Null, 1024, "verificação do worker WSL", TimeSpan.FromSeconds(10), default);
        check(true, "cancelar o executor encerra o worker Linux nesta instalação WSL");
    }

    private static void Reject<T>(Action action, Action<bool, string> check, string description) where T : Exception
    {
        try { action(); }
        catch (T) { check(true, description); return; }
        check(false, description);
    }

    private sealed class Handler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(
                request.RequestUri?.AbsolutePath == "/api/show" ? HttpStatusCode.OK : HttpStatusCode.NotFound)
                { Content = new StringContent(json) });
    }

    private sealed class SignallingStream : MemoryStream
    {
        internal TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var result = base.WriteAsync(buffer, cancellationToken);
            Ready.TrySetResult();
            return result;
        }
    }
}
