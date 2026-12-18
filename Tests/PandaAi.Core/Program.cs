using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using MaestriniDev.Services;
using MaestriniDev.Services.PetAi;
using MaestriniDev.Services.PetAi.Knowledge;
using NAudio.Wave;

if (args is ["--wsl-inference-checks"])
{
    await InferenceAdapterChecks.CheckWslCancellationAsync(Check);
    return;
}

if (args is ["--ollama-stream-smoke"])
{
    InferenceRun.ClearEvents();
    var request = PetChatService.AskAsync("Diga uma frase curta de boas-vindas.", default);
    while (!request.IsCompleted)
    {
        await Task.Delay(TimeSpan.FromSeconds(1));
        foreach (var status in InferenceRun.RunningOperations())
            Console.WriteLine(status);
    }
    var result = await request;
    Check(!string.IsNullOrWhiteSpace(result.Reply), "o chat Ollama retorna uma resposta completa via streaming");
    Console.WriteLine(InferenceRun.RecentEvents());
    return;
}

if (args is ["--asr-smoke", var audioPath, var model, var runDirectory])
{
    Console.OutputEncoding = Encoding.UTF8;
    Console.WriteLine(await WslWhisperService.TranscribeAsync(audioPath, model, default, runDirectory));
    return;
}

if (args is ["--fish-smoke", var fishVoice, var fishOutput])
{
    using var audio = await WslFishVoice.SynthesizeAsync("Olá, aqui é o Panda.", fishVoice, default);
    using (var wav = new WaveFileReader(new NAudio.Utils.IgnoreDisposeStream(audio)))
        Check(wav.TotalTime.TotalSeconds is > 0.25 and < 10 && wav.WaveFormat.BitsPerSample == 16,
            "o Fish no WSL gera um WAV PCM válido pela integração do app");
    audio.Position = 0;
    using var output = File.Create(fishOutput);
    await audio.CopyToAsync(output);
    return;
}

if (args is ["--fish-s2-resident-smoke", var residentVoice, var outputPrefix])
{
    using var session = new WslFishS2Session();
    var waves = new List<byte[]>();
    for (var attempt = 1; attempt <= 2; attempt++)
    {
        var watch = Stopwatch.StartNew();
        using var audio = await session.SynthesizeAsync("[happy] Oi, Panda.", residentVoice, default, gpuCodec: true);
        watch.Stop();
        using (var wav = new WaveFileReader(new NAudio.Utils.IgnoreDisposeStream(audio)))
        {
            Check(wav.TotalTime.TotalSeconds is > 0.25 and < 10 && wav.WaveFormat.BitsPerSample == 16,
                $"a síntese S2 residente {attempt} gera um WAV PCM válido");
            Console.WriteLine($"S2 {attempt}: {watch.Elapsed.TotalSeconds:F2} s de execução, {wav.TotalTime.TotalSeconds:F2} s de áudio");
        }
        audio.Position = 0;
        using var buffer = new MemoryStream();
        await audio.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        waves.Add(bytes);
        await File.WriteAllBytesAsync($"{outputPrefix}-{attempt}.wav", bytes);
    }
    Check(waves[0].SequenceEqual(waves[1]), "mesmo pedido gera o mesmo WAV após reutilizar o modelo");
    Check(session.RecentLogs.Contains("referência codificada reutilizada", StringComparison.Ordinal),
        "a segunda fala reutiliza os tokens de referência no WSL");
    return;
}

if (args is ["--fish-s2-cancel-smoke", var cancelVoice])
{
    using var session = new WslFishS2Session();
    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var startup = session.SynthesizeAsync("Olá, Panda.", cancelVoice, limit.Token, gpuCodec: false);
    while (!startup.IsCompleted && !session.RecentLogs.Contains("processo iniciado", StringComparison.Ordinal))
        await Task.Delay(25, limit.Token);
    Check(!startup.IsCompleted, "o worker WSL iniciou antes de cancelar");
    var queued = session.SynthesizeAsync("Outro pedido na fila.", cancelVoice, limit.Token, gpuCodec: false);
    session.Dispose();
    foreach (var task in new[] { startup, queued })
    {
        try
        {
            using var unexpected = await task.WaitAsync(limit.Token);
            Check(false, "fechar a sessão deve cancelar o pedido");
        }
        catch (OperationCanceledException) when (!limit.IsCancellationRequested)
        {
            Check(true, "fechar a sessão cancela o pedido sem aguardar o modelo");
        }
    }
    return;
}

if (args is ["--fish-s2-long-smoke", var longVoice, var longOutput])
{
    using var session = new WslFishS2Session();
    using (var warmup = await session.SynthesizeAsync("Olá.", longVoice, default, gpuCodec: true)) { }
    Console.WriteLine("Modelo carregado; iniciando texto longo.");
    var watch = Stopwatch.StartNew();
    using var audio = await session.SynthesizeAsync(
        "[sad] Às vezes a caminhada parece difícil, e precisamos respirar e seguir com calma. [happy] Mas cada pequeno passo é uma conquista, e juntos podemos celebrar tudo que aprendemos!",
        longVoice, default, gpuCodec: true);
    watch.Stop();
    using (var wav = new WaveFileReader(new NAudio.Utils.IgnoreDisposeStream(audio)))
    {
        Check(wav.TotalTime.TotalSeconds > 2, "o texto longo gera áudio");
        Console.WriteLine($"Fala longa: {watch.Elapsed.TotalSeconds:F2} s; áudio {wav.TotalTime.TotalSeconds:F2} s.");
    }
    audio.Position = 0;
    using var file = File.Create(longOutput);
    await audio.CopyToAsync(file);
    return;
}

if (args is ["--fish-vulkan-smoke", var vulkanVoice, var vulkanOutput])
{
    using var audio = await WslFishVoice.SynthesizeVulkanAsync("[happy] Olá, aqui é o Panda.", vulkanVoice, default);
    using (var wav = new WaveFileReader(new NAudio.Utils.IgnoreDisposeStream(audio)))
        Check(wav.TotalTime.TotalSeconds > 0.2 && wav.WaveFormat.BitsPerSample == 16,
            "a integração Vulkan gera um WAV PCM válido");
    audio.Position = 0;
    using var file = File.Create(vulkanOutput);
    await audio.CopyToAsync(file);
    return;
}

if (args is [("--fish-playback-latency" or "--fish-progressive-latency"), var profileName, var latencyVoice])
{
    await FishPlaybackBenchmark.RunAsync(latencyVoice, Enum.Parse<FishVulkanProfile>(profileName, ignoreCase: true),
        progressive: args[0] == "--fish-progressive-latency");
    return;
}

if (args is ["--fish-playback-recovery", var benchmarkVoice])
{
    var directory = Directory.CreateTempSubdirectory("panda-voice-check-");
    try
    {
        using var session = new FishVulkanSession(directory.FullName);
        byte[]? original = null;
        int? previousPid = null;
        foreach (var label in new[] { "frio", "residente", "recuperação", "reinício" })
        {
            var watch = Stopwatch.StartNew();
            var stream = await session.SynthesizeAsync("[happy] Olá, aqui é o Panda.", benchmarkVoice, default);
            var prepared = PiperPlaybackAudio.Prepare(stream, default);
            var device = new WaveOutEvent();
            var playback = PiperPlaybackSession.Start(device, prepared);
            while (!playback.Completion.IsCompleted && device.GetPosition() == 0)
                await Task.Delay(5);
            var firstPosition = watch.Elapsed.TotalSeconds;
            Check(!playback.Completion.IsCompleted, "dispositivo avançou durante a reprodução");
            Check(await playback.Completion is null, "reprodução terminou sem erro");
            Console.WriteLine($"{label} · primeira posição do dispositivo após {firstPosition:F2} s");
            var path = directory.GetFiles("*.s2voice").Single().FullName;
            var bytes = await File.ReadAllBytesAsync(path);
            if (label == "frio") original = bytes;
            Check(bytes.SequenceEqual(original!), "perfil corresponde à referência original");
            if (label == "frio") previousPid = session.ProcessId;
            if (label is "residente" or "recuperação")
                Check(previousPid == session.ProcessId, "a mesma sessão sobrevive entre falas e à reconstrução do perfil");
            if (label == "residente")
            {
                bytes[^1] ^= 1;
                await File.WriteAllBytesAsync(path, bytes);
            }
            if (label == "recuperação")
            {
                using var worker = Process.GetProcessById(previousPid!.Value);
                worker.Kill();
                await worker.WaitForExitAsync();
            }
            if (label == "reinício")
                Check(previousPid != session.ProcessId && session.ProcessId is not null,
                    "a próxima fala reinicia um worker Vulkan que morreu");
        }
    }
    finally { directory.Delete(recursive: true); }
    return;
}

if (args is [("--fish-vulkan-resident-smoke" or "--fish-vulkan-hybrid-smoke" or "--fish-vulkan-max-smoke"), var residentVulkanVoice, var vulkanPrefix])
{
    using var session = new FishVulkanSession();
    for (var attempt = 1; attempt <= 2; attempt++)
    {
        var watch = Stopwatch.StartNew();
        var profile = args[0] switch
        {
            "--fish-vulkan-hybrid-smoke" => FishVulkanProfile.Hybrid,
            "--fish-vulkan-max-smoke" => FishVulkanHardware.Default,
            _ => FishVulkanProfile.FullGpu
        };
        using var audio = await session.SynthesizeAsync("[happy] Olá, aqui é o Panda.", residentVulkanVoice, default, profile);
        watch.Stop();
        using (var wav = new WaveFileReader(new NAudio.Utils.IgnoreDisposeStream(audio)))
        {
            Check(wav.TotalTime.TotalSeconds > 0.2 && wav.WaveFormat.BitsPerSample == 16,
                $"a síntese Vulkan residente {attempt} gera WAV PCM válido");
            Console.WriteLine($"Vulkan residente {attempt}: {watch.Elapsed.TotalSeconds:F2} s; áudio {wav.TotalTime.TotalSeconds:F2} s.");
        }
        audio.Position = 0;
        using var output = File.Create($"{vulkanPrefix}-{attempt}.wav");
        await audio.CopyToAsync(output);
    }
    var residentLogs = session.RecentLogs;
    Check(residentLogs.Contains("Saved voice profile:", StringComparison.Ordinal) ||
          residentLogs.Contains("Loaded voice profile:", StringComparison.Ordinal),
        "o Vulkan usa uma referência codificada");
    Check(residentLogs.Contains("Loaded voice profile:", StringComparison.Ordinal),
        "a geração seguinte reutiliza o perfil da voz");
    Check(residentLogs.Split("--- Pipeline Init ---", StringSplitOptions.None).Length == 2,
        "as duas gerações compartilham a mesma inicialização do modelo");
    Console.WriteLine(residentLogs);
    return;
}

if (args is ["--pipeline-config-checks"])
{
    PipelineConfigChecks.Run(Check);
    return;
}

if (args is ["--child", var mode])
{
    using var input = Console.OpenStandardInput();
    using var output = Console.OpenStandardOutput();
    using var errors = Console.OpenStandardError();
    switch (mode)
    {
        case "echo":
            await errors.WriteAsync(new byte[32 * 1024]);
            await input.CopyToAsync(output);
            return;
        case "asr-result":
            await output.WriteAsync(Encoding.UTF8.GetBytes("""
                {"transcript":" transcrição de teste ","effectiveConfiguration":{"language":"pt"},"runtime":null,"audioSha256":null,"modelSha256":null,"modelRevision":null,"audioSeconds":null}
                """));
            return;
        case "overflow":
            await output.WriteAsync(new byte[8192]);
            break;
        case "error-overflow":
            await errors.WriteAsync(new byte[70 * 1024]);
            break;
        case "error-tail-ok":
            await errors.WriteAsync(Encoding.UTF8.GetBytes(new string('x', 128 * 1024) + "TAIL_MARKER_OK\n"));
            await output.WriteAsync(Encoding.UTF8.GetBytes("ok"));
            return;
        case "error-tail-fail":
            await errors.WriteAsync(Encoding.UTF8.GetBytes(new string('x', 128 * 1024) + "TAIL_MARKER_FAIL\n"));
            Environment.ExitCode = 78;
            return;
        case "cancel":
            await output.WriteAsync(new byte[] { 1 });
            break;
        case "exit-error":
            await errors.WriteAsync(Encoding.UTF8.GetBytes("Dependência sintética ausente\n"));
            Environment.ExitCode = 73;
            return;
        case "exit-without-reading":
            return;
        case "exit-whisper-model":
            Environment.ExitCode = 74;
            return;
        case "exit-whisper-runtime":
            Environment.ExitCode = 75;
            return;
        case "exit-whisper-tokenizer":
            Environment.ExitCode = 76;
            return;
        case "exit-whisper-output-limit":
            await output.WriteAsync(Encoding.UTF8.GetBytes("transcrição parcial"));
            Environment.ExitCode = 77;
            return;
    }

    await Task.Delay(Timeout.InfiniteTimeSpan);
    return;
}

using (var session = new WslFishS2Session())
{
    try
    {
        using var unexpected = await session.SynthesizeAsync(new string('a', 6001), "Panda", default, false);
        Check(false, "o app recusa texto acima do limite antes de chamar o WSL");
    }
    catch (ArgumentException error) when (error.Message.Contains("6000", StringComparison.Ordinal))
    {
        Check(true, "o app recusa texto acima do limite antes de chamar o WSL");
    }
}

var defaultWsl = new PetWslConfiguration(_ => null);
var defaultWhisper = defaultWsl.Whisper("script sintético", "small", "{}");
var defaultPiper = defaultWsl.Piper("script sintético", "Brasil", "voz");
Check(defaultWhisper.ArgumentList[1] == "Ubuntu" && defaultWhisper.ArgumentList[3] == "mestrinari" &&
      defaultWhisper.ArgumentList[5] == "/home/mestrinari/AI-LAB/venvs/ia-base/bin/python" &&
      defaultPiper.ArgumentList[5] == "/home/mestrinari/AI-LAB/venvs/tts-piper/bin/python",
    "a configuração padrão conserva a distribuição e os ambientes Python existentes");
Check(defaultWsl.PiperWindowsModelsDirectory() == @"D:\Laboratorio\03-Inteligencia-Artificial\Modelos\Piper" &&
      defaultPiper.ArgumentList[^1] == "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/Piper/Brasil/voz.onnx",
    "o Piper conserva as pastas padrão nos dois sistemas");

var options = new Dictionary<string, string>
{
    ["MAESTRINI_WSL_DISTRO"] = "Ubuntu Teste",
    ["MAESTRINI_WSL_USER"] = "panda",
    ["MAESTRINI_WHISPER_PYTHON"] = "/home/panda/ambiente de transcrição/bin/python",
    ["MAESTRINI_PIPER_PYTHON"] = "/home/panda/ambiente de voz/bin/python"
};
var configuredWsl = new PetWslConfiguration(name => options.GetValueOrDefault(name));
var configuredWhisper = configuredWsl.Whisper("script sintético", "medium", "{}");
options["MAESTRINI_PIPER_MODELS_WSL"] = "/modelos de voz/";
var configuredPiper = configuredWsl.Piper("script sintético", "Sul", "voz de teste");
Check(configuredWhisper.ArgumentList.SequenceEqual(new[]
    {
        "-d", "Ubuntu Teste", "-u", "panda", "--exec", options["MAESTRINI_WHISPER_PYTHON"],
        "-X", "utf8", "-c", "script sintético", "--model", "medium", "--profile-json={}"
    }) && configuredPiper.ArgumentList[5] == options["MAESTRINI_PIPER_PYTHON"] &&
    configuredPiper.ArgumentList.Count == 11 &&
    configuredPiper.ArgumentList[^1] == "/modelos de voz/Sul/voz de teste.onnx" &&
    !configuredWhisper.UseShellExecute && configuredWhisper.RedirectStandardInput,
    "os dois motores recebem caminhos com espaços como argumentos separados");

var windowsModelDirectory = Path.Combine(Path.GetTempPath(), "modelos de voz");
options["MAESTRINI_PIPER_MODELS_WINDOWS"] = windowsModelDirectory;
Check(configuredWsl.PiperWindowsModelsDirectory() == windowsModelDirectory,
    "a configuração preserva a pasta absoluta usada para listar as vozes");

options["MAESTRINI_WHISPER_CACHE"] = "/modelos de transcrição";
var whisperWithCache = configuredWsl.Whisper("script sintético", "medium", "{}");
Check(whisperWithCache.ArgumentList.SequenceEqual(configuredWhisper.ArgumentList.Concat(["--cache-dir", "/modelos de transcrição"])),
    "a pasta de cache do faster-whisper segue como um argumento separado após o modelo");

options["MAESTRINI_PIPER_MODELS_WINDOWS"] = "modelos/voz";
await CheckFailure<InvalidOperationException>(() => Task.FromResult(configuredWsl.PiperWindowsModelsDirectory()),
    "MAESTRINI_PIPER_MODELS_WINDOWS", "uma pasta relativa para o catálogo de vozes é rejeitada");
options["MAESTRINI_PIPER_MODELS_WSL"] = "modelos/voz";
await CheckFailure<InvalidOperationException>(() => Task.FromResult(configuredWsl.Piper("script", "Brasil", "voz")),
    "MAESTRINI_PIPER_MODELS_WSL", "uma pasta relativa para a síntese é rejeitada");
Check(configuredWsl.Whisper("script sintético", "medium", "{}").ArgumentList.SequenceEqual(whisperWithCache.ArgumentList),
    "a configuração do Piper é independente da transcrição");
options["MAESTRINI_WHISPER_CACHE"] = "modelos/transcrição";
await CheckFailure<InvalidOperationException>(() => Task.FromResult(configuredWsl.Whisper("script", "small", "{}")),
    "MAESTRINI_WHISPER_CACHE", "uma pasta de cache relativa é rejeitada");
options.Remove("MAESTRINI_WHISPER_CACHE");
options.Remove("MAESTRINI_PIPER_MODELS_WSL");

options["MAESTRINI_WHISPER_PYTHON"] = "python";
await CheckFailure<InvalidOperationException>(() => Task.FromResult(configuredWsl.Whisper("script", "small", "{}")),
    "MAESTRINI_WHISPER_PYTHON", "um executável sem caminho absoluto é rejeitado antes de iniciar o WSL");
options["MAESTRINI_WSL_DISTRO"] = "--help";
await CheckFailure<InvalidOperationException>(() => Task.FromResult(configuredWsl.Piper("script", "Brasil", "voz")),
    "MAESTRINI_WSL_DISTRO", "um nome de distribuição inválido gera um diagnóstico específico");

const int speechByteLimit = 16 * 1024;
var speechAtLimit = new string('é', (speechByteLimit - 4) / 2) + "🎧";
Task SynthesizeWithNoModel(string text, CancellationToken token = default) =>
    WslPiperVoice.SynthesizeAsync(text, "Região de teste", "voz sintética", token);

await CheckFailure<InvalidOperationException>(() => SynthesizeWithNoModel(speechAtLimit),
    "modelo Piper disponível", "a leitura aceita texto no limite UTF-8 e passa à escolha do modelo");
await CheckFailure<InvalidOperationException>(() => SynthesizeWithNoModel(speechAtLimit + "a"),
    "16 KiB", "um byte extra em UTF-8 é recusado antes de procurar o modelo Piper");
await CheckFailure<InvalidOperationException>(() => SynthesizeWithNoModel(new string('a', speechByteLimit + 1)),
    "trecho menor", "a leitura orienta a seleção de um trecho menor para texto ASCII longo");
await CheckFailure<ArgumentException>(() => SynthesizeWithNoModel(" \t\r\n"),
    "Escolha um texto", "o Piper recusa leitura em branco antes de procurar o modelo");
await CheckFailure<OperationCanceledException>(() => SynthesizeWithNoModel("Texto", new CancellationToken(canceled: true)),
    "", "a leitura pelo Piper respeita um cancelamento já solicitado");

var valid = JsonSerializer.Serialize(new
{
    message = new { content = """{"action":"chat","reply":"Resposta sintética","title":"","steps":[]}""" }
});
var defaultOllama = PetChatConfiguration.Read(_ => null);
using (var client = new HttpClient(new FakeHandler(request =>
{
    using var payload = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
    Check(request.Method == HttpMethod.Post && request.RequestUri?.AbsoluteUri == "http://127.0.0.1:11434/api/chat" &&
          payload.RootElement.GetProperty("model").GetString() == "qwen3:4b" &&
          defaultOllama.Timeout == TimeSpan.FromSeconds(120),
        "a consulta preserva o endereço local, o modelo e o prazo padrão do Ollama");
    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(valid) };
})))
{
    var reply = await PetChatService.AskAsync(client, "Texto sintético", defaultOllama, default);
    Check(reply.Action == "chat" && reply.Reply == "Resposta sintética", "uma resposta válida chega ao Panda");
}

// Testes da Etapa 1 Multi-Agente: PetAiPipelineConfig e TranscriptProofreaderService
var tempConfigDir = Directory.CreateTempSubdirectory("maestrini-petai-cfg-");
try
{
    var cfgPath = Path.Combine(tempConfigDir.FullName, "pipeline-config.json");
    var customCfg = new PetAiPipelineConfig
    {
        PrimaryModel = "qwen3:8b",
        KeepAlive = "15m",
        Proofreader = new ProofreaderStageConfig
        {
            Enabled = true,
            AutoRunAfterTranscription = false,
            Temperature = 3.5,
            Style = ProofreadStyle.Conservative,
            GlossaryHints = ["C#", "c#", "WPF", " "]
        }
    };
    PipelineConfigChecks.Run(Check);
    PetAiPipelineConfigStore.Save(customCfg, cfgPath);
    var loadedCfg = PetAiPipelineConfigStore.Load(cfgPath);
    Check(loadedCfg.PrimaryModel == "qwen3:8b" &&
          loadedCfg.KeepAlive == "15m" &&
          !loadedCfg.Proofreader.AutoRunAfterTranscription &&
          loadedCfg.Proofreader.Temperature == 1.0 &&
          loadedCfg.Proofreader.Style == ProofreadStyle.Conservative &&
          loadedCfg.Proofreader.GlossaryHints.SequenceEqual(["C#", "WPF"]),
        "a configuração do pipeline Pet AI é persistida, normalizada e deduplicada");
}
finally
{
    tempConfigDir.Delete(recursive: true);
}

var conservativePrompt = TranscriptProofreaderService.BuildDefaultSystemPrompt(ProofreadStyle.Conservative, ["Maestrini Dev"]);
var fluentPrompt = TranscriptProofreaderService.BuildDefaultSystemPrompt(ProofreadStyle.Fluent, ["Maestrini Dev"]);
Check(conservativePrompt.Contains("conservador", StringComparison.OrdinalIgnoreCase) &&
      conservativePrompt.Contains("Maestrini Dev", StringComparison.Ordinal) &&
      fluentPrompt.Contains("sintaxe", StringComparison.OrdinalIgnoreCase),
    "os prompts padrão de revisão PT-BR distinguem modo conservador e fluente e injetam o glossário");

var proofJson = JsonSerializer.Serialize(new
{
    message = new
    {
        content = """{"corrected_text":"Olá, pessoal, o sistema em C# já está funcionando.","changes_summary":["pontuação","termo técnico"],"ambiguous_terms":[]}"""
    }
});
var pipelineCfg = new PetAiPipelineConfig
{
    PrimaryModel = "qwen3:8b",
    KeepAlive = "10m",
    Proofreader = new ProofreaderStageConfig { Style = ProofreadStyle.Fluent }
};
using (var client = new HttpClient(new FakeHandler(request =>
{
    using var payload = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
    Check(payload.RootElement.GetProperty("model").GetString() == "qwen3:8b" &&
          payload.RootElement.GetProperty("keep_alive").GetString() == "10m",
        "a IA revisora compartilha o modelo principal e keep_alive configurados");
    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(proofJson) };
})))
{
    var proofResult = await TranscriptProofreaderService.ProofreadAsync(
        client, "ola pessoal o sistema em se charp ja ta funcionando", defaultOllama, pipelineCfg, default);
    Check(proofResult.CorrectedText == "Olá, pessoal, o sistema em C# já está funcionando." &&
          proofResult.ChangesSummary.Length == 2 &&
          proofResult.ModelUsed == "qwen3:8b",
        "a IA revisora devolve o texto corrigido em PT-BR com resumo das alterações");
}

// Testes da Etapa 2 e 3: CommandTriggerDetector, LiveDraftSession e LiveDraftAgentService
var trig1 = CommandTriggerDetector.Detect("Panda, anota isso: o editor de notas trava ao colar imagem.");
Check(trig1.Kind == TriggerKind.StartTicketTemplate &&
      trig1.RemainderText == "o editor de notas trava ao colar imagem.",
    "detecta 'Panda, anota isso' e extrai o restante da fala");

var trigFuzzy = CommandTriggerDetector.Detect("Panta anote isso erro no certificado");
Check(trigFuzzy.Kind == TriggerKind.StartTicketTemplate &&
      trigFuzzy.RemainderText == "erro no certificado",
    "tolera erro pequeno de transcrição em 'Panda'");

Check(CommandTriggerDetector.Detect("finaliza").Kind == TriggerKind.FinalizeDraft, "detecta finaliza");
Check(CommandTriggerDetector.Detect("desfaz").Kind == TriggerKind.UndoDraft, "detecta desfaz");
Check(CommandTriggerDetector.Detect("limpa tudo").Kind == TriggerKind.ClearDraft, "detecta limpa tudo");

var draftSession = new LiveDraftSession();
draftSession.StartTicketTemplate();
draftSession.ApplyPatches([
    new DraftPatchOp("set_field", "titulo", "Travamento ao colar print"),
    new DraftPatchOp("set_field", "sistema_modulo", "Editor de Notas"),
    new DraftPatchOp("add_item", null, "Testar imagem PNG 4K")
]);
draftSession.ApplyPatches([
    new DraftPatchOp("add_item", null, "Verificar consumo de RAM")
]);
Check(draftSession.Items.Count == 2 && draftSession.CanUndo, "aplica patches incrementais preservando itens anteriores");
Check(draftSession.Undo() && draftSession.Items.Count == 1 && draftSession.CanRedo, "desfaz apenas o último patch");
Check(draftSession.Redo() && draftSession.Items.Count == 2, "refaz o último patch");
Check(draftSession.GetMissingRequiredSlots().Count == 2, "identifica os 2 campos obrigatórios ainda faltantes");

var agentTurn = 0;
var agentJson1 = JsonSerializer.Serialize(new
{
    message = new
    {
        content = """{"patches":[{"op":"set_field","field":"titulo","value":"Bug no Print"},{"op":"set_field","field":"sistema_modulo","value":"Editor de Imagem"},{"op":"set_field","field":"problema_objetivo","value":"Não abre a prévia"}],"assistant_reply":"Anotei título, módulo e problema."}"""
    }
});
var agentJson2 = JsonSerializer.Serialize(new
{
    message = new
    {
        content = """{"patches":[{"op":"set_field","field":"comportamento_esperado","value":"Abrir prévia flutuante no canto inferior direito"}],"assistant_reply":"Atualizei o comportamento esperado!"}"""
    }
});
var agentSession = new LiveDraftSession();
agentSession.StartTicketTemplate();
using (var client = new HttpClient(new FakeHandler(_ =>
{
    agentTurn++;
    return new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(agentTurn == 1 ? agentJson1 : agentJson2)
    };
})))
{
    var r1 = await LiveDraftAgentService.ProcessTurnAsync(client, agentSession, "tá dando bug no print do editor de imagem", defaultOllama, pipelineCfg, default);
    Check(r1.MissingRequiredSlots.Count == 1 &&
          r1.MissingRequiredSlots[0].Key == "comportamento_esperado" &&
          r1.AssistantReply.Contains("comportamento esperado", StringComparison.OrdinalIgnoreCase),
        "no turno 1 preenche o que foi falado e pergunta automaticamente o campo obrigatório faltante");

    var r2 = await LiveDraftAgentService.ProcessTurnAsync(client, agentSession, "era pra abrir a prévia flutuante", defaultOllama, pipelineCfg, default);
    Check(r2.MissingRequiredSlots.Count == 0 &&
          agentSession.Fields["titulo"] == "Bug no Print" &&
          agentSession.Fields["comportamento_esperado"] == "Abrir prévia flutuante no canto inferior direito",
        "no turno 2 atualiza somente o campo faltante sem perder os anteriores");
}

// Testes da Etapa 4 e 5: RAG Híbrido do Pet AI (Chunking, BM25, Vetor/RRF e Upsert)
var ragTempDir = Directory.CreateTempSubdirectory("maestrini-petai-rag-");
try
{
    var dbPath = Path.Combine(ragTempDir.FullName, "knowledge-index.json");
    var db = new PetKnowledgeDatabase { EmbeddingModel = "nomic-embed-text" };

    var glossaryChunks = PetKnowledgeChunker.ChunkGlossaryLines(["se charp -> C#", "dablio pe efe -> WPF"]);
    Check(glossaryChunks.Count == 2 && glossaryChunks.All(c => c.Collection == PetKnowledgeCollections.Glossary),
        "chunker de glossário cria 1 chunk atômico por termo");

    var docMarkdown = "# Módulo de Notas\nQuando cola imagem grande no RichEditorBox pode ocorrer lentidão.\n\n# Editor de Imagem\nO Print Screen abre na prévia flutuante.";
    var docChunks = PetKnowledgeChunker.ChunkDocument(docMarkdown, "manual.md", PetKnowledgeCollections.WorkspaceDocs, maxChars: 200, overlapChars: 40);
    Check(docChunks.Count == 2 && docChunks[0].SectionTitle == "Módulo de Notas" && docChunks[1].SectionTitle == "Editor de Imagem",
        "chunker de documento preserva seções por heading");

    var docChunksWithEmb = new List<PetKnowledgeChunk>
    {
        docChunks[0] with { Embedding = [1f, 0f] },
        docChunks[1] with { Embedding = [0f, 1f] }
    };

    PetKnowledgeStore.UpsertSourceChunks(db, PetKnowledgeCollections.Glossary, "Glossário", glossaryChunks);
    PetKnowledgeStore.UpsertSourceChunks(db, PetKnowledgeCollections.WorkspaceDocs, "manual.md", docChunksWithEmb);
    PetKnowledgeStore.Save(db, dbPath);

    var reloadedDb = PetKnowledgeStore.Load(dbPath);
    var hits = PetKnowledgeStore.Search(reloadedDb, "imagem grande no editor", [PetKnowledgeCollections.WorkspaceDocs], queryEmbedding: [0.95f, 0.05f], topK: 2);
    Check(hits.Count > 0 &&
          hits[0].Chunk.SectionTitle == "Módulo de Notas" &&
          hits[0].MatchSource.Contains("Híbrido", StringComparison.Ordinal),
        "busca híbrida BM25 + Vetor (RRF) prioriza o chunk mais relevante");

    // Re-upsert com mesmo ContentHash preserva o embedding em cache
    PetKnowledgeStore.UpsertSourceChunks(reloadedDb, PetKnowledgeCollections.WorkspaceDocs, "manual.md", docChunks);
    Check(reloadedDb.Chunks.First(c => c.SectionTitle == "Módulo de Notas").Embedding is { Length: 2 },
        "upsert incremental preserva embedding quando o hash do conteúdo não mudou");

    foreach (var (label, contents) in new[]
    {
        ("JSON truncado", "{\"Chunks\":["),
        ("JSON nulo", "null"),
        ("lista ausente", "{}"),
        ("lista nula", "{\"Chunks\":null}"),
        ("chunk nulo", "{\"Chunks\":[null]}"),
        ("versão desconhecida", "{\"SchemaVersion\":2,\"Chunks\":[]}")
    })
    {
        var corruptPath = Path.Combine(ragTempDir.FullName, "corrupt-index.json");
        var original = Encoding.UTF8.GetBytes(contents);
        File.WriteAllBytes(corruptPath, original);
        await CheckFailure<InvalidDataException>(() => Task.FromResult(PetKnowledgeStore.Load(corruptPath)),
            "índice RAG", $"{label}: abertura do índice informa o erro em vez de retornar uma base vazia");
        await CheckFailure<InvalidDataException>(() => Task.Run(() => PetKnowledgeStore.Save(new PetKnowledgeDatabase(), corruptPath)),
            "índice RAG", $"{label}: gravar uma base vazia sobre um índice inválido falha");
        Check(File.ReadAllBytes(corruptPath).SequenceEqual(original), $"{label}: os bytes do índice inválido são preservados");
    }

    var knownGood = File.ReadAllBytes(dbPath);
    var replacement = Encoding.UTF8.GetBytes("{\"Chunks\":[");
    File.WriteAllBytes(dbPath, replacement);
    await CheckFailure<IOException>(() => Task.Run(() => PetKnowledgeStore.Save(reloadedDb, dbPath)),
        "mudou desde a abertura", "uma revisão válida em memória não sobrescreve a corrupção surgida em disco");
    Check(File.ReadAllBytes(dbPath).SequenceEqual(replacement),
        "a tentativa de atualizar uma leitura antiga preserva os bytes corrompidos");

    File.WriteAllBytes(dbPath, knownGood);
    if (OperatingSystem.IsWindows())
    {
        using (var locked = File.Open(dbPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await CheckFailure<IOException>(() => Task.FromResult(PetKnowledgeStore.Load(dbPath)),
                "ler o índice RAG", "um arquivo bloqueado não é confundido com um índice ausente");
            await CheckFailure<IOException>(() => Task.Run(() => PetKnowledgeStore.Save(reloadedDb, dbPath)),
                "", "a gravação recusa substituir um índice bloqueado que já estava aberto");
        }
        Check(File.ReadAllBytes(dbPath).SequenceEqual(knownGood),
            "a falha de acesso preserva byte a byte o índice válido anterior");
    }

    reloadedDb.Chunks.Add(docChunks[0] with { Text = new string('a', 40000), Embedding = [float.NaN] });
    await CheckFailure<ArgumentException>(() => Task.Run(() => PetKnowledgeStore.Save(reloadedDb, dbPath)),
        "", "falha ao serializar uma atualização parcial do índice é propagada");
    Check(File.ReadAllBytes(dbPath).SequenceEqual(knownGood) &&
          !Directory.EnumerateFiles(ragTempDir.FullName, "*.tmp").Any(),
        "falhas de gravação preservam o índice anterior e removem os arquivos temporários");

    reloadedDb.Chunks.RemoveAt(reloadedDb.Chunks.Count - 1);
    reloadedDb.EmbeddingModel = "modelo-atualizado";
    var staleDb = PetKnowledgeStore.Load(dbPath);
    PetKnowledgeStore.Save(reloadedDb, dbPath);
    var updatedBytes = File.ReadAllBytes(dbPath);
    await CheckFailure<IOException>(() => Task.Run(() => PetKnowledgeStore.Save(staleDb, dbPath)),
        "mudou desde a abertura", "uma segunda janela não sobrescreve o índice atualizado pela primeira");
    Check(File.ReadAllBytes(dbPath).SequenceEqual(updatedBytes) &&
          PetKnowledgeStore.Load(dbPath).EmbeddingModel == "modelo-atualizado",
        "uma nova tentativa após a falha grava o índice válido e resiste a uma revisão desatualizada");

    var newPath = Path.Combine(ragTempDir.FullName, "new", "knowledge-index.json");
    var emptyDb = PetKnowledgeStore.Load(newPath);
    Check(emptyDb.Chunks.Count == 0 && !File.Exists(newPath), "só um índice ausente inicia uma base vazia sem gravar no disco");
    PetKnowledgeStore.Save(emptyDb, newPath);
    Check(File.Exists(newPath) && PetKnowledgeStore.Load(newPath).Chunks.Count == 0,
        "uma base nova ou limpa pode ser salva e reaberta como vazia");

    var legacyPath = Path.Combine(ragTempDir.FullName, "legacy-index.json");
    File.WriteAllText(legacyPath, "{\"Chunks\":[]}", Encoding.Unicode);
    Check(PetKnowledgeStore.Load(legacyPath).SchemaVersion == 1,
        "um índice válido com BOM e sem versão explícita mantém a compatibilidade de leitura");
}
finally
{
    ragTempDir.Delete(recursive: true);
}

// Testes de preenchimento individual sem apagar outros campos + template + FormatRules
var directSession = new LiveDraftSession();
directSession.StartTicketTemplate();
directSession.SetFieldDirect("titulo", "Erro ao salvar nota");
directSession.SetFieldDirect("sistema_modulo", "ConsoleWindow");
directSession.SetFieldDirect("titulo", "Erro ao salvar nota RTF");
Check(directSession.Fields["titulo"] == "Erro ao salvar nota RTF" &&
      directSession.Fields["sistema_modulo"] == "ConsoleWindow",
    "SetFieldDirect atualiza apenas o campo selecionado sem apagar os demais");

var renderedCustom = directSession.RenderWithTemplate("# {titulo}\nMódulo: {sistema_modulo}\nUrgência: {urgencia}");
Check(renderedCustom.Contains("# Erro ao salvar nota RTF", StringComparison.Ordinal) &&
      renderedCustom.Contains("Módulo: ConsoleWindow", StringComparison.Ordinal) &&
      renderedCustom.Contains("Urgência: Média", StringComparison.Ordinal),
    "RenderWithTemplate substitui todos os placeholders preservando os campos");

// Testes dos 3 modos (Chamado, Tarefa, Texto) + parser estruturado do screenshot
Check(CommandTriggerDetector.Detect("Panda, chamado").Kind == TriggerKind.StartTicketTemplate, "detecta Panda, chamado");
Check(CommandTriggerDetector.Detect("Panda, tarefa").Kind == TriggerKind.StartTaskTemplate, "detecta Panda, tarefa");
Check(CommandTriggerDetector.Detect("Panda, texto").Kind == TriggerKind.StartTextTemplate, "detecta Panda, texto");

var screenshotInput = """
    Panda, anota isso
    # Cubos 3D

    **Sistema / Módulo:** Cubos flutuantes
    **Urgência:** Baixa!

    ## Problema / Objetivo
    Melhorar a acessibilidade e a navegação.

    ## Comportamento Esperado
    Fundo transparente e elemento discreto.

    ## Passos / Detalhes
    Adicione um fundo transparente e remova as informações adjacentes do cubo.
    """;
var trigScreenshot = CommandTriggerDetector.Detect(screenshotInput);
var structuredSession = new LiveDraftSession();
structuredSession.StartTicketTemplate();
var extractedFields = structuredSession.TryExtractStructuredFields(trigScreenshot.RemainderText);
Check(extractedFields == 6 &&
      structuredSession.Fields["titulo"] == "Cubos 3D" &&
      structuredSession.Fields["sistema_modulo"] == "Cubos flutuantes" &&
      structuredSession.Fields["urgencia"] == "Baixa!" &&
      structuredSession.GetMissingRequiredSlots().Count == 0,
    "parser estruturado extrai todos os 6 campos do Markdown sem repetir pergunta de título");

var taskModeSession = new LiveDraftSession();
taskModeSession.StartTaskTemplate();
taskModeSession.SetFieldDirect("titulo", "Checklist de Deploy");
taskModeSession.SetFieldDirect("passo_1", "Rodar testes unitários");
taskModeSession.SetFieldDirect("passo_2", "Gerar instalador assinado");
var (taskTitle, taskSteps) = taskModeSession.BuildTaskProposalData();
Check(taskTitle == "Checklist de Deploy" && taskSteps.Length == 2,
    "modo Tarefa monta título e lista de passos para o modal de tarefas");

var textModeSession = new LiveDraftSession();
textModeSession.StartTextTemplate();
var extraPara = textModeSession.AddDynamicSlot();
Check(extraPara != null && extraPara.Key == "paragrafo_4",
    "modo Texto permite adicionar parágrafos em branco dinamicamente");

// Testes de formatação determinística por gatilho de voz (VoiceFormattingRuleEngine)
var defaultInlineRules = PetAiPipelineConfig.CreateDefaultInlineRules();
Check(VoiceFormattingRuleEngine.Apply("passo 3 validar o login", defaultInlineRules) == "3. [ ] Validar o login",
    "formata 'passo 3' como checklist numerada");
Check(VoiceFormattingRuleEngine.Apply("passo três validar o login", defaultInlineRules) == "3. [ ] Validar o login",
    "formata 'passo três' por extenso");
Check(VoiceFormattingRuleEngine.Apply("terceiro passo: validar o login", defaultInlineRules) == "3. [ ] Validar o login",
    "formata 'terceiro passo' com ordinal e pontuação");

var multiSteps = VoiceFormattingRuleEngine.Apply(
    "primeiro passo abrir a tela segundo passo clicar em salvar terceiro passo validar o arquivo",
    defaultInlineRules);
var expectedMulti = "1. [ ] Abrir a tela\r\n2. [ ] Clicar em salvar\r\n3. [ ] Validar o arquivo";
Check(multiSteps.Replace("\r\n", "\n") == expectedMulti.Replace("\r\n", "\n"),
    $"quebra múltiplos passos seguidos na mesma fala em linhas separadas (obtido: '{multiSteps}')");

Check(VoiceFormattingRuleEngine.Apply("observação não esquecer do backup", defaultInlineRules) == "> **Observação:** Não esquecer do backup",
    "formata gatilho de observação");
Check(VoiceFormattingRuleEngine.Apply("Presta atenção no título desse item da nota fiscal", defaultInlineRules) == "Presta atenção no título desse item da nota fiscal",
    "regras inline de palavra única não corrompem frases cotidianas");

var safeSession = new LiveDraftSession();
safeSession.StartTaskTemplate();
safeSession.ApplyPatches([
    new DraftPatchOp("set_field", "titulo", "Teste Seguro"),
    new DraftPatchOp("set_field", "campo_alucinado", "Valor inválido")
]);
Check(!safeSession.Fields.ContainsKey("campo_alucinado") && safeSession.Fields["titulo"] == "Teste Seguro",
    "ApplyPatches ignora campos desconhecidos fora dos slots ativos");
var addedPasso4 = safeSession.AddDynamicSlot();
safeSession.SetFieldDirect(addedPasso4!.Key, "Quarto passo extra");
var taskTemplate = PetAiPipelineConfig.CreateDefaultFormatRules().First(r => r.TargetMode == "Task").OutputTemplate;
Check(safeSession.RenderWithTemplate(taskTemplate).Contains("Quarto passo extra", StringComparison.Ordinal),
    "RenderWithTemplate inclui slots dinâmicos adicionados pelo usuário");

var snapshotSession = new LiveDraftSession();
snapshotSession.StartTicketTemplate();
using (var computeClient = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
{
    Content = new StringContent(agentJson1)
})))
{
    var computed = await LiveDraftAgentService.ComputeTurnAsync(computeClient, snapshotSession, "bug no print", defaultOllama, pipelineCfg, default);
    Check(computed.AppliedPatches.Count > 0 && !snapshotSession.Fields.ContainsKey("titulo"),
        "ComputeTurnAsync não muta a sessão original em background antes da validação da UI");
    LiveDraftAgentService.ApplyComputedTurn(snapshotSession, "bug no print", computed);
    Check(snapshotSession.Fields["titulo"] == "Bug no Print",
        "ApplyComputedTurn aplica os patches na sessão na thread da UI");
}

using (var keepAliveClient = new HttpClient(new FakeHandler(request =>
{
    var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
    Check(body.Contains("\"keep_alive\":\"20m\"", StringComparison.Ordinal),
        "PetChatService envia keep_alive configurado no payload");
    return new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new
        {
            message = new { content = """{"action":"chat","reply":"Ok!","title":"","steps":[]}""" }
        }))
    };
})))
{
    await PetChatService.AskAsync(keepAliveClient, "Oi", defaultOllama, default, "20m");
}

{
    var waveStream = new MemoryStream();
    using (var w = new WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(waveStream), new WaveFormat(8000, 16, 1)))
        w.Write(new byte[320], 0, 320);
    waveStream.Position = 0;
    var player = new FakeWavePlayer(() => true);
    var playbackSession = PiperPlaybackSession.Start(player, PiperPlaybackAudio.Prepare(waveStream, default));
    player.SignalStopped();
    await playbackSession.Completion;
    Check(playbackSession.GetLevel() == 0, "GetLevel após encerramento retorna 0 sem exceção");
    playbackSession.RequestStop();
}

var serializedRules = VoiceFormattingRuleEngine.FormatRulesToLines(defaultInlineRules);
var parsedBack = VoiceFormattingRuleEngine.ParseRulesFromLines(serializedRules);
Check(parsedBack.Count == defaultInlineRules.Count, "serializa e faz parse de volta das regras configuradas");

// Testes do array dinâmico de regras personalizadas (FormatRules) + campos customizados
var customRules = new List<TriggerFormatRule>(PetAiPipelineConfig.CreateDefaultFormatRules())
{
    new TriggerFormatRule
    {
        Name = "Daily Pessoal",
        TargetMode = "FreeText",
        TriggerPhrase = "Panda, daily | Panda, resumo do dia",
        OutputTemplate = "# Daily — {titulo}\n\n**Feito:** {feito}\n**Bloqueios:** {bloqueios}"
    }
};

var matchAnota = CommandTriggerDetector.Detect("Panda, anota aí: lembrar de testar o certificado", customRules);
Check(matchAnota.Kind == TriggerKind.StartTextTemplate &&
      matchAnota.MatchedRule?.Name == "Anotação Rápida" &&
      matchAnota.RemainderText == "lembrar de testar o certificado",
    "array de gatilhos resolve múltiplas variantes separadas por |");

var matchDaily = CommandTriggerDetector.Detect("Panda, daily hoje finalizei o instalador", customRules);
Check(matchDaily.MatchedRule?.Name == "Daily Pessoal" &&
      matchDaily.RemainderText == "hoje finalizei o instalador",
    "regra pessoal adicionada no array é detectada");

var customRuleSession = new LiveDraftSession();
customRuleSession.StartFromRule(matchDaily.MatchedRule!);
Check(customRuleSession.ActiveSlots.Any(s => s.Key == "feito") &&
      customRuleSession.ActiveSlots.Any(s => s.Key == "bloqueios"),
    "StartFromRule cria cards individuais para placeholders personalizados");
customRuleSession.SetFieldDirect("titulo", "09/12");
customRuleSession.SetFieldDirect("feito", "Build do instalador");
customRuleSession.SetFieldDirect("bloqueios", "Nenhum");
var customRendered = customRuleSession.RenderWithTemplate(matchDaily.MatchedRule!.OutputTemplate);
Check(customRendered.Contains("**Feito:** Build do instalador", StringComparison.Ordinal) &&
      customRendered.Contains("**Bloqueios:** Nenhum", StringComparison.Ordinal),
    "RenderWithTemplate preenche todos os placeholders da regra pessoal selecionada");

// Regressão: tarefa estruturada completa com título, 3 passos em checklist e observações
var fullTaskMarkdown = """
    Panda, tarefa
    # Ajustar Modal de Configurações

    1. [ ] Corrigir o alinhamento dos botões no rodapé
    2. [ ] Aplicar transparência discreta no fundo do modal
    3. [ ] Validar o fechamento com a tecla Esc

    **Observações:** Testar também com zoom de 125% e 150% no Windows.
    """;
var taskTrigger = CommandTriggerDetector.Detect(fullTaskMarkdown, PetAiPipelineConfig.CreateDefaultFormatRules());
Check(taskTrigger.Kind == TriggerKind.StartTaskTemplate, "detecta gatilho de tarefa antes do bloco estruturado");
var fullTaskSession = new LiveDraftSession();
fullTaskSession.StartFromRule(taskTrigger.MatchedRule!);
var taskExtracted = fullTaskSession.TryExtractStructuredFields(taskTrigger.RemainderText);
Check(taskExtracted == 5 &&
      fullTaskSession.Fields["titulo"] == "Ajustar Modal de Configurações" &&
      fullTaskSession.Fields["passo_1"] == "Corrigir o alinhamento dos botões no rodapé" &&
      fullTaskSession.Fields["passo_2"] == "Aplicar transparência discreta no fundo do modal" &&
      fullTaskSession.Fields["passo_3"] == "Validar o fechamento com a tecla Esc" &&
      fullTaskSession.Fields["observacoes"] == "Testar também com zoom de 125% e 150% no Windows." &&
      fullTaskSession.GetMissingRequiredSlots().Count == 0,
    "parser estruturado extrai título, os 3 passos e observações de uma só vez");

const int transcriptByteLimit = 8 * 1024;
var maximumText = new string('é', (transcriptByteLimit - 4) / 2) + "🎧";
var sent = 0;
using (var client = new HttpClient(new FakeHandler(request =>
{
    sent++;
    if (sent == 1)
    {
        using var payload = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
        Check(payload.RootElement.GetProperty("messages")[1].GetProperty("content").GetString() == maximumText,
            "a transcrição no limite de bytes chega inteira, com acentos e emoji");
    }
    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(valid) };
})))
{
    await PetChatService.AskAsync(client, maximumText, defaultOllama, default);
    await CheckFailure<InvalidOperationException>(
        () => PetChatService.AskAsync(client, maximumText + "x", defaultOllama, default),
        "8 KiB", "um byte extra em UTF-8 excede o limite da transcrição");
    await CheckFailure<InvalidOperationException>(
        () => PetChatService.AskAsync(client, new string('a', transcriptByteLimit + 1), defaultOllama, default),
        "8 KiB", "uma transcrição ASCII acima do limite é rejeitada");
    await CheckFailure<ArgumentException>(
        () => PetChatService.AskAsync(client, "  \t\r\n", defaultOllama, default),
        "trecho da transcrição", "uma transcrição em branco é rejeitada");
    Check(sent == 1, "transcrições recusadas não chegam ao Ollama");
}

var ollamaOptions = new Dictionary<string, string>
{
    ["MAESTRINI_OLLAMA_PORT"] = "11435",
    ["MAESTRINI_OLLAMA_MODEL"] = "panda/teste:local",
    ["MAESTRINI_OLLAMA_TIMEOUT_SECONDS"] = "1"
};
var configuredOllama = PetChatConfiguration.Read(name => ollamaOptions.GetValueOrDefault(name));
using (var client = new HttpClient(new FakeHandler(request =>
{
    using var payload = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
    Check(request.RequestUri?.AbsoluteUri == "http://127.0.0.1:11435/api/chat" &&
          payload.RootElement.GetProperty("model").GetString() == "panda/teste:local",
        "a porta e o modelo configurados são usados na requisição local");
    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(valid) };
})))
    await PetChatService.AskAsync(client, "Texto sintético", configuredOllama, default);

foreach (var (variable, value, description) in new[]
{
    ("MAESTRINI_OLLAMA_PORT", "http://127.0.0.1:11434", "o campo de porta recusa uma URL completa"),
    ("MAESTRINI_OLLAMA_PORT", "65536", "uma porta fora do intervalo é rejeitada"),
    ("MAESTRINI_OLLAMA_MODEL", " ", "um modelo sem nome é rejeitado"),
    ("MAESTRINI_OLLAMA_TIMEOUT_SECONDS", "0", "um prazo que não seja positivo é rejeitado"),
    ("MAESTRINI_OLLAMA_TIMEOUT_SECONDS", "4294968", "um prazo fora do intervalo do temporizador é rejeitado")
})
    await CheckFailure<InvalidOperationException>(
        () => Task.FromResult(PetChatConfiguration.Read(name => name == variable ? value : null)), variable, description);

await Expect<InvalidDataException>(new ByteArrayContent(new byte[PetChatService.MaximumResponseBytes + 1]),
    "256 KiB", "a resposta acima do limite é recusada ao ler o cabeçalho");
await Expect<InvalidDataException>(new UndeclaredContent(new byte[PetChatService.MaximumResponseBytes + 1]),
    "256 KiB", "a resposta sem tamanho declarado também é limitada durante a leitura");
await Expect<InvalidDataException>(new StringContent("""{"message": {}}"""),
    "sem conteúdo", "um envelope sem conteúdo tem diagnóstico próprio");
await Expect<InvalidDataException>(new StringContent("""{"message":{"content":"{"}}"""),
    "JSON inválido", "uma resposta com JSON interno inválido tem diagnóstico próprio");

foreach (var (content, description) in new[]
{
    ("""{"action":"chat","reply":"Olá","title":""}""", "campos ausentes na resposta são rejeitados"),
    ("""{"action":"chat","reply":"Olá","title":null,"steps":[]}""", "campos nulos na resposta são rejeitados"),
    ("""{"action":"chat","reply":"Olá","title":"","steps":{}}""", "campos com tipo incorreto são rejeitados"),
    ("""{"action":"chat","reply":"Olá","title":"","steps":[],"extra":"texto"}""", "campos extras na resposta são rejeitados"),
    ("""{"action":"create_task","action":"chat","reply":"Olá","title":"","steps":[]}""",
        "ações duplicadas na resposta são rejeitadas")
})
    await Expect<InvalidDataException>(OllamaReply(content), "fora do formato esperado", description);

await Expect<InvalidDataException>(new StringContent("""{"message":{},"message":{"content":"{}"}}"""),
    "fora do formato esperado", "campos duplicados no envelope do Ollama são rejeitados");
await Expect<InvalidOperationException>(
    OllamaReply("""{"action":"desconhecida","reply":"Olá","title":"","steps":[]}"""),
    "resposta inválida", "a resposta só aceita ações previstas");
await Expect<InvalidOperationException>(
    OllamaReply("""{"action":"chat","reply":"Olá","title":"","steps":["Etapa"]}"""),
    "campos de tarefa", "uma conversa com itens de tarefa é rejeitada");

const string taskContent = """{"action":"create_task","reply":"Proposta","title":"Preparar entrega","steps":["Revisar"]}""";
using (var client = Respond(new StringContent("""{"error":"detalhe interno do servidor"}""")))
{
    try
    {
        await PetChatService.AskAsync(client, "Teste", defaultOllama, default);
        Check(false, "uma resposta HTTP 200 com erro deve ser recusada");
    }
    catch (InvalidOperationException error) when (error.Message == "O Ollama informou uma falha ao gerar a resposta. Tente novamente.")
    {
        Check(true, "uma resposta HTTP 200 com erro tem diagnóstico sem expor detalhes internos");
    }
}
await Expect<InvalidOperationException>(new StringContent(JsonSerializer.Serialize(new
{
    error = "falha de geração", done = true, message = new { content = taskContent }
})), "falha ao gerar a resposta", "um erro no envelope impede a proposta de tarefa mesmo com conteúdo válido");
foreach (var body in new[] { """{"error":null}""", """{"error":123}""", """{"error":" "}""" })
    await Expect<InvalidDataException>(new StringContent(body),
        "campo de erro inválido", "o campo de erro deve conter texto quando presente");

foreach (var content in new[] { taskContent, "{\"action\":\"create_task\"" })
    await Expect<InvalidDataException>(new StringContent(JsonSerializer.Serialize(new
    {
        done = true, done_reason = "length", message = new { content }
    })), "limite de tokens", "uma resposta que atingiu o limite de tokens é descartada mesmo quando o JSON parece válido");

await Expect<InvalidDataException>(new StringContent(JsonSerializer.Serialize(new
{
    done = false, message = new { content = taskContent }
})), "resposta incompleta", "uma geração inacabada não pode se tornar uma proposta de tarefa");
await Expect<InvalidDataException>(new StringContent("""{"done":"true"}"""),
    "indicador de conclusão inválido", "o indicador de conclusão deve ser booleano quando presente");
await Expect<InvalidDataException>(new StringContent("""{"done_reason":1}"""),
    "motivo de encerramento inválido", "o motivo de encerramento deve ser texto quando presente");

await Expect<InvalidOperationException>(new StringContent(JsonSerializer.Serialize(new
{
    done = true,
    message = new
    {
        role = "assistant", content = taskContent,
        tool_calls = new[] { new { function = new { name = "consultar_catalogo" } } }
    }
})), "retornou uma chamada de ferramenta", "uma chamada de ferramenta invalida até uma proposta bem formada");
await Expect<InvalidOperationException>(new StringContent("""{"message":{"role":"assistant","tool_calls":[{}]}}"""),
    "retornou uma chamada de ferramenta", "uma mensagem que só contém ferramenta tem diagnóstico próprio");
await Expect<InvalidDataException>(new StringContent("""{"message":{"role":"assistant","tool_calls":{}}}"""),
    "campo de chamadas de ferramenta inválido", "o campo de ferramentas deve ser uma lista quando preenchido");
await Expect<InvalidDataException>(new StringContent(JsonSerializer.Serialize(new
{
    done = true, message = new { role = "tool", content = taskContent }
})), "papel inesperado", "um resultado de ferramenta não pode virar proposta de tarefa");

foreach (var toolCalls in new object?[] { Array.Empty<object>(), null })
{
    using var client = Respond(new StringContent(JsonSerializer.Serialize(new
    {
        done = true, done_reason = "stop", message = new { role = "assistant", content = taskContent, tool_calls = toolCalls }
    })));
    var reply = await PetChatService.AskAsync(client, "Teste", defaultOllama, default);
    Check(reply is { Action: "create_task", Title: "Preparar entrega", Steps: ["Revisar"] },
        "uma proposta do assistente sem chamadas de ferramenta chega à confirmação");
}

using (var client = Respond(OllamaReply("""{"action":"create_task","reply":"Proposta","title":" ","steps":[]}""")))
{
    var reply = await PetChatService.AskAsync(client, "Teste", defaultOllama, default);
    Check(reply is { Action: "chat", Title: "", Steps: [] } && reply.Reply.Contains("diga o título", StringComparison.Ordinal),
        "uma proposta sem título válido orienta o usuário em formato de conversa");
}

await Expect<InvalidOperationException>(new StringContent("ignorado"),
    "HTTP 503", "um erro HTTP tem diagnóstico próprio", HttpStatusCode.ServiceUnavailable);

var busyRequests = 0;
using (var client = new HttpClient(new FakeHandler(_ =>
{
    busyRequests++;
    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
    {
        Content = new StringContent("""{"error":"server busy, please try again.  maximum pending requests exceeded"}""")
    };
})))
{
    await CheckFailure<InvalidOperationException>(() => PetChatService.AskAsync(client, "Teste", defaultOllama, default),
        "fila de consultas do Ollama está cheia", "a fila cheia do Ollama tem um diagnóstico específico");
    Check(busyRequests == 1, "uma fila cheia deixa a próxima tentativa a cargo do usuário");
}
await Expect<InvalidOperationException>(new StringContent("""{"error":"account unavailable"}"""),
    "respondeu com HTTP 503", "outro erro de indisponibilidade conserva o diagnóstico HTTP", HttpStatusCode.ServiceUnavailable);

await Expect<InvalidOperationException>(new StringContent("""{"error":"model 'qwen3:4b' not found"}"""),
    "modelo qwen3:4b", "a resposta de modelo ausente identifica o modelo configurado", HttpStatusCode.NotFound);
var missingCustomModel = JsonSerializer.Serialize(new { error = $"model \"{configuredOllama.Model}\" not found, try pulling it first" });
using (var client = Respond(new StringContent(missingCustomModel), HttpStatusCode.NotFound))
{
    await CheckFailure<InvalidOperationException>(() => PetChatService.AskAsync(client, "Teste", configuredOllama, default),
        "MAESTRINI_OLLAMA_MODEL", "a resposta de modelo ausente orienta a revisar a configuração local");
}
await Expect<InvalidOperationException>(new StringContent("404 page not found"),
    "HTTP 404", "um 404 sem o erro de modelo conserva o diagnóstico HTTP", HttpStatusCode.NotFound);
await Expect<InvalidOperationException>(new StringContent("""{"error":"model 'outro' not found"}"""),
    "HTTP 404", "um erro referente a outro modelo conserva o diagnóstico HTTP", HttpStatusCode.NotFound);
await Expect<InvalidOperationException>(new ByteArrayContent(new byte[PetChatService.MaximumResponseBytes + 1]),
    "HTTP 404", "um corpo 404 grande demais conserva o diagnóstico HTTP", HttpStatusCode.NotFound);

using (var client = new HttpClient(new FakeHandler(_ => throw new HttpRequestException("falha sintética"))))
{
    await CheckFailure<InvalidOperationException>(() => PetChatService.AskAsync(client, "Teste", defaultOllama, default),
        "está em execução", "a indisponibilidade do Ollama tem diagnóstico próprio");
}

using (var client = new HttpClient(new FakeHandler(_ => throw new HttpRequestException(
    HttpRequestError.ConnectionError, "falha sintética", new SocketException((int)SocketError.ConnectionRefused)))))
{
    await CheckFailure<InvalidOperationException>(() => PetChatService.AskAsync(client, "Teste", configuredOllama, default),
        $"recusada em 127.0.0.1:{configuredOllama.Port}", "a conexão recusada identifica a porta local configurada");
}
using (var client = new HttpClient(new FakeHandler(_ => throw new HttpRequestException(
    HttpRequestError.ResponseEnded, "resposta sintética incompleta"))))
{
    await CheckFailure<InvalidOperationException>(() => PetChatService.AskAsync(client, "Teste", defaultOllama, default),
        "interrompida durante a resposta", "o encerramento antes dos cabeçalhos tem diagnóstico de conexão interrompida");
}
using (var client = Respond(new StreamContent(new FailingOllamaBody())))
{
    await CheckFailure<InvalidOperationException>(() => PetChatService.AskAsync(client, "Teste", defaultOllama, default),
        "interrompida durante a resposta", "a falha de leitura após os cabeçalhos tem diagnóstico de conexão interrompida");
}

using (var blocked = new BlockingStream())
using (var client = Respond(new StreamContent(blocked)))
using (var cancellation = new CancellationTokenSource())
{
    var request = PetChatService.AskAsync(client, "Teste", defaultOllama, cancellation.Token);
    await blocked.Reading.WaitAsync(TimeSpan.FromSeconds(3));
    cancellation.Cancel();
    await CheckFailure<OperationCanceledException>(() => request, "", "o cancelamento interrompe a leitura do corpo");
}

using (var blocked = new BlockingStream())
using (var client = Respond(new StreamContent(blocked)))
{
    Check(configuredOllama.Timeout == TimeSpan.FromSeconds(1), "o prazo configurado é interpretado em segundos");
    await CheckFailure<TimeoutException>(() => PetChatService.AskAsync(client, "Teste", configuredOllama, default),
        "tempo limite", "o prazo configurado também cobre a leitura do corpo");
}

using (var late = new LateOllamaBody(Encoding.UTF8.GetBytes(valid)))
using (var client = Respond(new StreamContent(late)))
{
    await CheckFailure<TimeoutException>(() => PetChatService.AskAsync(client, "Teste", configuredOllama, default),
        "tempo limite", "uma resposta válida concluída após o prazo é descartada");
}

using (var late = new LateOllamaBody(Encoding.UTF8.GetBytes(valid)))
using (var client = Respond(new StreamContent(late)))
using (var cancellation = new CancellationTokenSource())
{
    var request = PetChatService.AskAsync(client, "Teste", defaultOllama, cancellation.Token);
    await late.WaitingForEnd.WaitAsync(TimeSpan.FromSeconds(3));
    cancellation.Cancel();
    await CheckFailure<OperationCanceledException>(() => request,
        "", "uma resposta válida concluída após o cancelamento também é descartada");
}

using (var client = new HttpClient(new FakeHandler(_ => throw new OperationCanceledException("cancelamento do transporte"))))
{
    await CheckFailure<OperationCanceledException>(() => PetChatService.AskAsync(client, "Teste", defaultOllama, default),
        "", "um cancelamento do transporte sem prazo vencido não é tratado como timeout");
}

var processInputBytes = Encoding.UTF8.GetBytes(new string('á', 40 * 1024));
using (var input = new MemoryStream(processInputBytes))
using (var output = new MemoryStream())
{
    await RunChild("echo", input, output, processInputBytes.Length, TimeSpan.FromSeconds(5));
    Check(output.ToArray().SequenceEqual(processInputBytes),
        "o processo recebe vários blocos intactos enquanto drena a saída e os diagnósticos");
}
foreach (var channel in new[] { "overflow", "error-overflow" })
{
    using var output = new MemoryStream();
    await CheckFailure<InvalidDataException>(
        () => RunChild(channel, Stream.Null, output, 1024, TimeSpan.FromSeconds(5)),
        "limite de saída", $"o processo é interrompido ao atingir o limite de {channel}");
}
try
{
    await RunChild("exit-error", Stream.Null, Stream.Null, 1024, TimeSpan.FromSeconds(5));
    Check(false, "o código de saída de um processo que falha deve ser propagado");
}
catch (PetProcessExitException error)
{
    Check(error.ExitCode == 73 && error.Message.Contains("Provedor sintético", StringComparison.Ordinal)
        && !error.Message.Contains("Dependência sintética ausente", StringComparison.Ordinal),
        "a falha do processo preserva o código de saída e o nome do provedor");
}

await CheckFailure<PetProcessExitException>(
    () => PetProcessRunner.RunAsync(StartChild("exit-error"), Stream.Null, Stream.Null, 1024,
        "Provedor sintético", TimeSpan.FromSeconds(5), CancellationToken.None, includeErrorDetail: true),
    "Dependência sintética ausente", "o diagnóstico solicitado inclui a mensagem do processo");

using (var tailOkOutput = new MemoryStream())
{
    await PetProcessRunner.RunAsync(StartChild("error-tail-ok"), Stream.Null, tailOkOutput, 1024,
        "Provedor sintético", TimeSpan.FromSeconds(5), CancellationToken.None,
        includeErrorDetail: true, retainErrorTailOnly: true);
    Check(Encoding.UTF8.GetString(tailOkOutput.ToArray()) == "ok",
        "o modo de cauda de stderr permite logs acima de 64 KiB sem abortar processo bem-sucedido");
}

await CheckFailure<PetProcessExitException>(
    () => PetProcessRunner.RunAsync(StartChild("error-tail-fail"), Stream.Null, Stream.Null, 1024,
        "Provedor sintético", TimeSpan.FromSeconds(5), CancellationToken.None,
        includeErrorDetail: true, retainErrorTailOnly: true),
    "TAIL_MARKER_FAIL", "o modo de cauda de stderr preserva a parte final do erro em falhas");

using (var input = new MemoryStream(new byte[2 * 1024 * 1024], writable: false))
{
    await CheckFailure<IOException>(
        () => RunChild("exit-without-reading", input, Stream.Null, 1024, TimeSpan.FromSeconds(5)),
        "Não foi possível enviar os dados completos", "um processo que sai sem ler a entrada inteira ainda produz erro de envio");
}

using (var cancellation = new CancellationTokenSource())
using (var input = new FailingProcessInput())
{
    var pending = RunChild("wait", input, Stream.Null, 1024, TimeSpan.FromSeconds(30), cancellation.Token);
    try
    {
        await CheckFailure<IOException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)),
            "Não foi possível ler a entrada", "falha de leitura da entrada encerra o processo e tem diagnóstico próprio");
    }
    finally
    {
        if (!pending.IsCompleted)
        {
            cancellation.Cancel();
            try { await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception) { /* The test asserted the result before cleanup. */ }
        }
    }
}

using (var wav = new MemoryStream(new byte[128 * 1024], writable: false))
{
    await CheckFailure<InvalidOperationException>(
        () => WslWhisperService.RunTranscriptionAsync(StartChild("exit-whisper-model"), wav, "medium", default),
        "O modelo medium não foi encontrado no cache local", "o faster-whisper identifica o modelo ausente mesmo com um WAV pendente");
}
await CheckFailure<InvalidOperationException>(
    () => WslWhisperService.RunTranscriptionAsync(StartChild("exit-whisper-runtime"), Stream.Null, "small", default),
    "MAESTRINI_WHISPER_PYTHON", "a falha de importação orienta a verificar o Python do WSL");
await CheckFailure<InvalidOperationException>(
    () => WslWhisperService.RunTranscriptionAsync(StartChild("exit-whisper-tokenizer"), Stream.Null, "small", default),
    "tokenizer.json do modelo small", "um tokenizer ausente ou inválido tem diagnóstico próprio");
await CheckFailure<InvalidDataException>(
    () => WslWhisperService.RunTranscriptionAsync(StartChild("exit-whisper-output-limit"), Stream.Null, "small", default),
    "excedeu 1 MiB", "a saída parcial do faster-whisper é descartada ao exceder o limite");
await CheckFailure<PetProcessExitException>(
    () => WslWhisperService.RunTranscriptionAsync(StartChild("exit-error"), Stream.Null, "small", default),
    "código 73", "outros erros do faster-whisper preservam o código de saída");
{
    var text = await WslWhisperService.RunTranscriptionAsync(StartChild("asr-result"), Stream.Null, "small", default);
    Check(text == "transcrição de teste", "o faster-whisper continua devolvendo o texto UTF-8 sem bordas em branco");
}

await AsrProfileChecks.RunAsync(Check);
await InferenceAdapterChecks.RunAsync(Check);
await InferenceResourceChecks.RunAsync(Check);
FishLocalChecks.Run(Check);
await FishResidentChecks.RunAsync(Check, StartChild("cancel"));
await PetSpeechArtifactChecks.RunAsync(Check);
var blankTranscript = new WhisperTranscript();
Check(blankTranscript.TryAppend(null) && blankTranscript.TryAppend(" \t ") && blankTranscript.ToString() == "",
    "o acumulador do Whisper mantém vazia uma transcrição sem fala");
var spokenTranscript = new WhisperTranscript();
Check(spokenTranscript.TryAppend(" coração ") && spokenTranscript.TryAppend(" ") &&
      spokenTranscript.TryAppend(" ação ") && spokenTranscript.ToString() == "coração ação",
    "os segmentos do Whisper são unidos com um espaço e preservam os acentos");

const int expectedTranscriptLimit = 1024 * 1024;
var boundedTranscript = new WhisperTranscript();
var firstPart = new string('é', expectedTranscriptLimit / 2 - 1);
Check(boundedTranscript.TryAppend(firstPart) && boundedTranscript.TryAppend("a") &&
      Encoding.UTF8.GetByteCount(boundedTranscript.ToString()) == expectedTranscriptLimit,
    "o limite de 1 MiB do Whisper inclui os bytes dos acentos e do separador");
Check(!boundedTranscript.TryAppend("a") && boundedTranscript.ToString() == firstPart + " a",
    "um segmento acima do limite não altera a transcrição acumulada");
var oversizedTranscript = new WhisperTranscript();
Check(!oversizedTranscript.TryAppend(new string('é', expectedTranscriptLimit / 2) + "a") &&
      oversizedTranscript.ToString() == "",
    "o primeiro segmento é rejeitado quando cabe em caracteres, mas excede o limite em UTF-8");

await CheckFailure<TimeoutException>(() => RunChild("wait", Stream.Null, Stream.Null, 1024, TimeSpan.FromMilliseconds(250)),
    "tempo limite", "o tempo limite interrompe um processo local ocupado");

foreach (var (failure, description) in new (Exception, string)[]
{
    (new ObjectDisposedException("saída de teste"), "falha inesperada na saída encerra o processo e preserva a causa"),
    (new OperationCanceledException("cancelamento da saída"), "cancelamento da saída permanece distinto do prazo do processo")
})
{
    using var cancellation = new CancellationTokenSource();
    using var output = new FailingProcessOutput(failure);
    var pending = RunChild("cancel", Stream.Null, output, 1024, TimeSpan.FromSeconds(30), cancellation.Token);
    Exception? observed = null;
    try { await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
    catch (Exception error) { observed = error; }
    finally
    {
        if (!pending.IsCompleted)
        {
            cancellation.Cancel();
            try { await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception) { /* The first observation is what the test checks. */ }
        }
    }
    Check(ReferenceEquals(failure, observed), description);
}

using (var output = new SignallingOutput())
using (var cancellation = new CancellationTokenSource())
{
    var pending = RunChild("cancel", Stream.Null, output, 1024, TimeSpan.FromSeconds(10), cancellation.Token);
    await output.Received.WaitAsync(TimeSpan.FromSeconds(5));
    cancellation.Cancel();
    await CheckFailure<OperationCanceledException>(() => pending, "", "o cancelamento interrompe um processo local em execução");
}

const string transcript = "Transcrição sintética";
var suggestion = new PetReply("create_task", "Proposta", "  Organizar testes  ", ["  Conferir saída  ", "Revisar relatórios"]);
Check(!PetTaskProposal.CanCreate(suggestion with { Action = "chat" }) &&
      !PetTaskProposal.CanCreate(suggestion with { Steps = [new string('x', 501)] }),
    "somente propostas de tarefa com campos válidos podem ser confirmadas");

var notesDirectory = Directory.CreateTempSubdirectory("panda-proposal-test-");
try
{
    var store = new TaskNoteStore(notesDirectory.FullName);
    var stale = PetTaskProposal.Create(suggestion, transcript, transcriptRevision: 3);
    Check(await stale.SaveConfirmedAsync(store, 5, default) == null &&
          await stale.SaveConfirmedAsync(store, 3, default) == null,
        "editar a transcrição invalida a proposta anterior mesmo se o texto voltar ao original");

    var canceledProposal = PetTaskProposal.Create(suggestion, transcript, transcriptRevision: 7);
    await CheckFailure<OperationCanceledException>(
        () => canceledProposal.SaveConfirmedAsync(store, 7, new CancellationToken(canceled: true)),
        "", "cancelar antes da gravação impede o salvamento");
    Check(await canceledProposal.SaveConfirmedAsync(store, 7, default) == null && store.LoadAll().Notes.Count == 0,
        "uma confirmação cancelada ou obsoleta não produz arquivo");

    var retryStore = new TaskNoteStore(Path.Combine(notesDirectory.FullName, "retry"));
    string? failedPath = null;
    retryStore.WriteInterceptor = (path, _) =>
    {
        failedPath = path;
        throw new IOException("falha de gravação sintética");
    };
    var failingProposal = PetTaskProposal.Create(suggestion, transcript, transcriptRevision: 8);
    await CheckFailure<IOException>(() => failingProposal.SaveConfirmedAsync(retryStore, 8, default),
        "falha de gravação sintética", "a falha de escrita chega ao chamador");
    Check(retryStore.LoadAll().Notes.Count == 0 && !Directory.EnumerateFiles(retryStore.DirectoryPath, "*.tmp").Any(),
        "uma falha de escrita não publica a nota e remove o temporário");
    retryStore.WriteInterceptor = null;
    var recovered = await failingProposal.SaveConfirmedAsync(retryStore, 8, default);
    Check(recovered is { } savedRetry && savedRetry.Path == failedPath && retryStore.Load(savedRetry.Path).Notes == transcript,
        "tentar novamente salva a proposta original no mesmo destino");
    Check(await failingProposal.SaveConfirmedAsync(retryStore, 8, default) == null && retryStore.LoadAll().Notes.Count == 1,
        "uma tentativa bem-sucedida consome a proposta e impede duplicatas");

    var concurrentNote = File.ReadAllBytes(recovered!.Value.Path);
    var conflictingProposal = PetTaskProposal.Create(suggestion, "Outra transcrição", transcriptRevision: 8);
    string? occupiedPath = null;
    retryStore.WriteInterceptor = (path, _) =>
    {
        occupiedPath = path;
        File.WriteAllBytes(path, concurrentNote);
    };
    await CheckFailure<TaskNoteConcurrencyException>(() => conflictingProposal.SaveConfirmedAsync(retryStore, 8, default),
        "Já existe um arquivo", "um arquivo criado enquanto o temporário é gravado gera um conflito");
    Check(occupiedPath is not null && File.ReadAllBytes(occupiedPath).SequenceEqual(concurrentNote) &&
          !Directory.EnumerateFiles(retryStore.DirectoryPath, "*.tmp").Any(),
        "o conflito preserva o arquivo concorrente e limpa o temporário");
    retryStore.WriteInterceptor = null;
    Check(await conflictingProposal.SaveConfirmedAsync(retryStore, 8, default) == null,
        "um conflito encerra as tentativas da proposta");

    using var canceledWrite = new CancellationTokenSource();
    var canceledDuringWrite = PetTaskProposal.Create(suggestion, transcript, transcriptRevision: 9);
    store.WriteInterceptor = (_, _) => canceledWrite.Cancel();
    await CheckFailure<OperationCanceledException>(
        () => canceledDuringWrite.SaveConfirmedAsync(store, 9, canceledWrite.Token),
        "", "cancelar enquanto o arquivo temporário é gravado impede a publicação");
    Check(store.LoadAll().Notes.Count == 0 && !notesDirectory.EnumerateFiles("*.tmp").Any(),
        "cancelar a gravação limpa o temporário sem deixar uma tarefa no destino");
    store.WriteInterceptor = null;
    Check(await canceledDuringWrite.SaveConfirmedAsync(store, 9, default) == null,
        "uma proposta cancelada durante a gravação não pode ser reutilizada");

    const string submittedExcerpt = "Trecho enviado\r\nAção com acento.";
    var proposal = PetTaskProposal.Create(suggestion, submittedExcerpt, transcriptRevision: 9);
    suggestion.Steps[0] = "Texto alterado após montar a proposta";
    var saving = proposal.SaveConfirmedAsync(store, 9, default);
    var repeated = proposal.SaveConfirmedAsync(store, 9, default);
    var saved = await saving;
    Check(saved is { Title: "Organizar testes" }, "uma gravação concluída retorna o resultado do salvamento");
    var document = store.Load(saved!.Value.Path);
    Check(document is { Title: "Organizar testes", Notes: submittedExcerpt } &&
          document.Checklist.Select(step => step.Text).SequenceEqual(new[] { "Conferir saída", "Revisar relatórios" }) &&
          proposal.Preview.Contains("1. Conferir saída", StringComparison.Ordinal),
        "o arquivo salvo contém os mesmos campos normalizados da prévia");
    Check(proposal.NotesPreview == submittedExcerpt && document.Notes == proposal.NotesPreview,
        "o texto exibido na confirmação é exatamente o que foi salvo nas anotações");
    Check(await repeated == null && store.LoadAll().Notes.Count == 1,
        "pedidos repetidos de gravação da mesma proposta só produzem uma nota");
}
finally
{
    notesDirectory.Delete(recursive: true);
}

var completed = await PetOperationDeadline.RunAsync(_ => Task.FromResult("concluída"), TimeSpan.FromSeconds(5),
    "Prazo da transcrição.", default);
Check(completed == "concluída", "uma operação concluída dentro do prazo entrega o resultado");

await CheckFailure<TimeoutException>(() => PetOperationDeadline.RunAsync(async token =>
{
    try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    return "resultado atrasado";
}, TimeSpan.FromMilliseconds(100), "Prazo da transcrição.", default),
    "Prazo da transcrição", "o prazo rejeita até um resultado que chega após o cancelamento interno");

using (var userCancellation = new CancellationTokenSource())
{
    await CheckFailure<OperationCanceledException>(() => PetOperationDeadline.RunAsync(_ =>
    {
        userCancellation.Cancel();
        return Task.FromResult("resultado cancelado");
    }, TimeSpan.FromSeconds(5), "Prazo da transcrição.", userCancellation.Token),
        "", "cancelamento solicitado pelo usuário permanece distinto de tempo esgotado");
}

var waveDirectory = Directory.CreateTempSubdirectory("panda-wave-test-");
try
{
    var modelPath = Path.Combine(waveDirectory.FullName, "modelo.bin");
    Check(!WhisperLocalModel.IsAvailable(modelPath), "o Whisper reconhece a ausência de um modelo local");
    await CheckFailure<FileNotFoundException>(() => Task.FromResult(WhisperLocalModel.Read(modelPath)),
        "local não encontrado", "um modelo ausente tem diagnóstico próprio");

    File.WriteAllBytes(modelPath, []);
    await CheckFailure<InvalidDataException>(() => Task.FromResult(WhisperLocalModel.Read(modelPath)),
        "vazio", "um modelo vazio é rejeitado antes de carregar o motor");
    Check(!WhisperLocalModel.IsAvailable(modelPath) && new FileInfo(modelPath).Length == 0,
        "um arquivo inválido fica intacto para o usuário substituir");

    File.WriteAllBytes(modelPath, [1, 2, 3]);
    var firstModel = WhisperLocalModel.Read(modelPath);
    Check(WhisperLocalModel.IsAvailable(modelPath) && firstModel.IsSameFileVersion(WhisperLocalModel.Read(modelPath)),
        "o cache pode reutilizar a mesma versão do arquivo");
    File.WriteAllBytes(modelPath, [4, 5, 6]);
    File.SetLastWriteTimeUtc(modelPath, firstModel.LastWriteTimeUtc.AddMinutes(1));
    Check(!firstModel.IsSameFileVersion(WhisperLocalModel.Read(modelPath)),
        "substituir o modelo no mesmo caminho invalida o cache");

    var changingModelPath = Path.Combine(waveDirectory.FullName, "modelo-em-troca.bin");
    using (var cache = new WhisperFactoryCache<FakeWhisperFactory>())
    {
        File.WriteAllBytes(changingModelPath, [1, 2, 3]);
        var replacementPath = Path.Combine(waveDirectory.FullName, "modelo-substituto.bin");
        File.WriteAllBytes(replacementPath, [4, 5, 6, 7]);
        var discarded = new FakeWhisperFactory();
        var inferenceStarted = false;
        await CheckFailure<IOException>(() => cache.UseAsync(changingModelPath, path =>
        {
            File.Move(replacementPath, path, overwrite: true);
            return discarded;
        }, (_, _, _) =>
        {
            inferenceStarted = true;
            return Task.FromResult("resultado");
        }, default), "mudou ou ficou indisponível durante a carga", "a troca de arquivo durante a carga é detectada");
        Check(discarded.DisposeCount == 1 && !inferenceStarted && File.ReadAllBytes(changingModelPath).Length == 4,
            "o modelo instável é liberado antes da inferência e o novo arquivo é preservado");

        var replacement = new FakeWhisperFactory();
        var loaded = await cache.UseAsync(changingModelPath, _ => replacement,
            (factory, _, _) => Task.FromResult(factory), default);
        Check(ReferenceEquals(loaded, replacement) && replacement.DisposeCount == 0,
            "uma nova transcrição pode carregar o arquivo substituto");
    }

    using (var cache = new WhisperFactoryCache<FakeWhisperFactory>())
    {
        var discarded = new FakeWhisperFactory();
        await CheckFailure<IOException>(() => cache.UseAsync(changingModelPath, path =>
        {
            File.Delete(path);
            return discarded;
        }, (_, _, _) => Task.FromResult("resultado"), default), "mudou ou ficou indisponível durante a carga",
            "a remoção do modelo durante a carga produz o mesmo diagnóstico");
        Check(discarded.DisposeCount == 1 && !File.Exists(changingModelPath),
            "um modelo removido durante a carga não fica no cache");
    }

    using (var cache = new WhisperFactoryCache<FakeWhisperFactory>())
    using (var loadingCancellation = new CancellationTokenSource())
    {
        var discarded = new FakeWhisperFactory();
        var inferenceStarted = false;
        await CheckFailure<OperationCanceledException>(() => cache.UseAsync(modelPath, _ =>
        {
            loadingCancellation.Cancel();
            return discarded;
        }, (_, _, _) =>
        {
            inferenceStarted = true;
            return Task.FromResult("resultado");
        }, loadingCancellation.Token), "", "o cancelamento durante a carga impede a inferência");
        Check(discarded.DisposeCount == 1 && !inferenceStarted, "o modelo carregado após cancelar é descartado");

        var current = new FakeWhisperFactory();
        var loadCount = 0;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var used = await cache.UseAsync(modelPath, _ =>
            {
                loadCount++;
                return current;
            }, (factory, _, _) => Task.FromResult(factory), default);
            if (!ReferenceEquals(current, used))
                throw new InvalidOperationException("O cache retornou um modelo diferente do esperado.");
        }
        Check(loadCount == 1 && current.DisposeCount == 0, "uma carga bem-sucedida segue reutilizável");
    }

    using (var cache = new WhisperFactoryCache<FakeWhisperFactory>())
    {
        var current = new FakeWhisperFactory();
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = cache.UseAsync(modelPath, _ => current, (_, _, _) => release.Task, default);
        var waiting = cache.UseAsync<string>(modelPath, _ => throw new InvalidOperationException("carga inesperada"),
            (_, _, _) => throw new InvalidOperationException("inferência inesperada"), default);
        cache.Dispose();
        Check(current.DisposeCount == 0 && !waiting.IsCompleted, "fechar o cache mantém o modelo em uso até a inferência terminar");
        release.SetResult("concluída");
        Check(await active.WaitAsync(TimeSpan.FromSeconds(5)) == "concluída", "a inferência em andamento pode terminar com segurança");
        await CheckFailure<ObjectDisposedException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(5)), "",
            "uma transcrição que aguardava o modelo é recusada após o fechamento");
        Check(current.DisposeCount == 1, "o modelo é liberado uma vez após a última operação");
    }

    var recordingPath = Path.Combine(waveDirectory.FullName, "gravado.wav");
    var recordingFormat = new WaveFormat(16000, 16, 1);
    var recordingDuration = TimeSpan.FromMilliseconds(7);
    var limit = new PcmRecordingLimit(recordingFormat, recordingDuration);
    var samples = new byte[512];
    using (var writer = new RecordingWaveFile(recordingPath, recordingFormat))
    {
        var first = limit.Take(101);
        var final = limit.Take(samples.Length);
        Check(first == 100 && final == 124 && limit.Reached && limit.Take(2) == 0,
            "o limite corta o último bloco em uma amostra completa e rejeita bytes extras");
        writer.Write(samples, first);
        writer.Write(samples, final);
        Check(!File.Exists(recordingPath), "o WAV definitivo só aparece após finalizar a captura");
        writer.Publish();
    }
    using (var recording = new WaveFileReader(recordingPath))
        Check(recording.Length == 224 && recording.TotalTime == recordingDuration,
            "a gravação limitada é finalizada com cabeçalho e duração coerentes");

    var savedRecording = File.ReadAllBytes(recordingPath);
    using (var abandoned = new RecordingWaveFile(recordingPath, recordingFormat))
        abandoned.Write(samples, 32);
    Check(File.ReadAllBytes(recordingPath).SequenceEqual(savedRecording) &&
          !Directory.EnumerateFiles(waveDirectory.FullName, "*.wav.tmp").Any(),
        "descartar a captura preserva o WAV anterior e remove o temporário");

    var blockedRecordingPath = Directory.CreateDirectory(Path.Combine(waveDirectory.FullName, "bloqueado.wav")).FullName;
    var publishFailed = false;
    try
    {
        using var blocked = new RecordingWaveFile(blockedRecordingPath, recordingFormat);
        blocked.Write(samples, 32);
        blocked.Publish();
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
    {
        publishFailed = true;
    }
    Check(publishFailed && Directory.Exists(blockedRecordingPath) &&
          !Directory.EnumerateFiles(waveDirectory.FullName, "*.wav.tmp").Any(),
        "uma falha ao publicar preserva o destino e remove o temporário");

    var quickStopPath = Path.Combine(waveDirectory.FullName, "parada-imediata.wav");
    var quickInput = new FakeWaveInput();
    using (var recorder = new AudioRecorderService(_ => quickInput, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)))
    {
        recorder.StartRecording(quickStopPath);
        var stopping = recorder.StopRecordingAsync();
        Check(!stopping.IsCompleted && quickInput.StopCount == 0 &&
              ReferenceEquals(stopping, recorder.StopRecordingAsync()),
            "uma parada imediata aguarda o primeiro bloco e compartilha a conclusão");
        quickInput.Emit(new byte[32]);
        Check(quickInput.StopCount == 1 && !stopping.IsCompleted && !File.Exists(quickStopPath),
            "o primeiro bloco libera a parada sem publicar o WAV antes da confirmação");
        quickInput.SignalStopped();
        Check(await stopping.WaitAsync(TimeSpan.FromSeconds(5)) == quickStopPath && !recorder.IsRecording &&
              quickInput.DisposeCount == 1, "a confirmação encerra a captura e publica o WAV");
        using var quickWave = new WaveFileReader(quickStopPath);
        Check(quickWave.Length == 32, "o WAV da parada imediata contém o primeiro bloco inteiro");
    }

    var quickStopBytes = File.ReadAllBytes(quickStopPath);
    var device = new FakeWaveInput();
    using (var source = new PetAudioInput(new AudioRecorderService(_ => device, TimeSpan.FromSeconds(3),
               TimeSpan.FromSeconds(3)), waveDirectory.FullName))
    {
        source.Import(quickStopPath);
        source.StartRecording(0, "resumo");
        device.Emit(new byte[320]);
        var stop = source.StopRecordingAsync();
        device.SignalStopped();
        source.Import(await stop);
        var selected = source.SelectedPath!;
        Check(source.Revision == 2 && selected != quickStopPath && File.Exists(selected),
            "trocar WAV importado por gravação concluída seleciona uma nova revisão");
        var invalid = Path.Combine(waveDirectory.FullName, "invalido.wav");
        File.WriteAllText(invalid, "inválido");
        try { source.Import(invalid); }
        catch (InvalidDataException) { }
        Check(source.SelectedPath == selected && source.Revision == 2,
            "falha na importação mantém a gravação selecionada");
    }
    var silentInput = new FakeWaveInput();
    using (var recorder = new AudioRecorderService(_ => silentInput, TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(5)))
    {
        recorder.StartRecording(quickStopPath);
        await CheckFailure<TimeoutException>(
            () => recorder.StopRecordingAsync().WaitAsync(TimeSpan.FromSeconds(5)),
            "não enviou áudio a tempo", "a parada termina com diagnóstico se o primeiro bloco nunca chegar");
        silentInput.Emit(new byte[32]);
        silentInput.SignalStopped();
        Check(!recorder.IsRecording && silentInput.StopCount == 0 && silentInput.DisposeCount == 1 &&
              File.ReadAllBytes(quickStopPath).SequenceEqual(quickStopBytes) &&
              !waveDirectory.EnumerateFiles("*.wav.tmp").Any(),
            "a captura sem áudio libera o dispositivo, descarta o temporário e preserva o WAV anterior");
    }

    foreach (var stopBeforeFirstBuffer in new[] { false, true })
    {
        var scenario = stopBeforeFirstBuffer ? "parada antes do primeiro bloco" : "parada após o primeiro bloco";
        var unconfirmedInput = new FakeWaveInput();
        var currentInput = unconfirmedInput;
        using var recorder = new AudioRecorderService(_ => currentInput,
            firstBufferTimeout: TimeSpan.FromSeconds(5), stopConfirmationTimeout: TimeSpan.FromMilliseconds(150));
        recorder.StartRecording(quickStopPath);
        if (!stopBeforeFirstBuffer)
            unconfirmedInput.Emit(new byte[64]);
        var stopping = recorder.StopRecordingAsync();
        if (stopBeforeFirstBuffer)
            unconfirmedInput.Emit(new byte[64]);
        Check(unconfirmedInput.StopCount == 1 && ReferenceEquals(stopping, recorder.StopRecordingAsync()),
            $"{scenario}: o dispositivo recebe um só pedido de parada");

        await CheckFailure<TimeoutException>(() => stopping.WaitAsync(TimeSpan.FromSeconds(5)),
            "não confirmou a parada", $"{scenario}: a ausência de RecordingStopped termina com timeout do serviço");
        Check(!recorder.IsRecording && unconfirmedInput.DisposeCount == 1,
            $"{scenario}: o timeout encerra a sessão e libera o dispositivo");
        Check(File.ReadAllBytes(quickStopPath).SequenceEqual(quickStopBytes) &&
              !Directory.EnumerateFiles(waveDirectory.FullName, "*.wav.tmp").Any(),
            $"{scenario}: o timeout preserva o WAV anterior e remove o temporário");

        var retryPath = Path.Combine(waveDirectory.FullName, $"nova-gravacao-{stopBeforeFirstBuffer}.wav");
        currentInput = new FakeWaveInput();
        recorder.StartRecording(retryPath);
        unconfirmedInput.Emit(new byte[64]);
        unconfirmedInput.SignalStopped();
        Check(recorder.IsRecording && !File.Exists(retryPath) &&
              File.ReadAllBytes(quickStopPath).SequenceEqual(quickStopBytes),
            $"{scenario}: eventos atrasados da sessão expirada não interferem na nova gravação");
        currentInput.Emit(new byte[32]);
        var retry = recorder.StopRecordingAsync();
        currentInput.SignalStopped();
        Check(await retry.WaitAsync(TimeSpan.FromSeconds(5)) == retryPath && !recorder.IsRecording,
            $"{scenario}: uma nova gravação confirmada é publicada normalmente");
    }

    var pausePath = Path.Combine(waveDirectory.FullName, "pausa-retomada.wav");
    var pauseInput = new FakeWaveInput();
    using (var recorder = new AudioRecorderService(_ => pauseInput, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)))
    {
        recorder.StartRecording(pausePath);
        pauseInput.Emit(new byte[32]);
        Check(recorder.PauseRecording() && recorder.IsPaused && !recorder.PauseRecording(),
            "pausar gravação ativa marca IsPaused e ignora pausa duplicada");
        pauseInput.Emit(new byte[64]);
        Check(recorder.ResumeRecording() && !recorder.IsPaused && !recorder.ResumeRecording(),
            "retomar gravação pausada limpa IsPaused");
        pauseInput.Emit(new byte[32]);
        var stop = recorder.StopRecordingAsync();
        pauseInput.SignalStopped();
        Check(await stop.WaitAsync(TimeSpan.FromSeconds(5)) == pausePath && !recorder.IsRecording && !recorder.IsPaused,
            "parar gravação após pausa/retomada publica o WAV normalmente");
        using var pausedWave = new WaveFileReader(pausePath);
        Check(pausedWave.Length == 64, "trechos emitidos durante a pausa não entram no WAV final");
    }

    var abortPath = Path.Combine(waveDirectory.FullName, "abortada.wav");
    var abortInput = new FakeWaveInput();
    using (var recorder = new AudioRecorderService(_ => abortInput, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)))
    {
        recorder.StartRecording(abortPath);
        abortInput.Emit(new byte[64]);
        var aborting = recorder.AbortRecordingAsync();
        abortInput.SignalStopped();
        await aborting.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!recorder.IsRecording && !recorder.IsPaused && abortInput.DisposeCount == 1 &&
              !File.Exists(abortPath) && !Directory.EnumerateFiles(waveDirectory.FullName, "*.wav.tmp").Any(),
            "abortar gravação descarta o temporário sem publicar o WAV e libera o dispositivo");
    }

    foreach (var abortBeforeFirstBuffer in new[] { false, true })
    {
        var abortWhilePausedPath = Path.Combine(waveDirectory.FullName, $"abort-pausada-{abortBeforeFirstBuffer}.wav");
        var currentInput = new FakeWaveInput();
        using var recorder = new AudioRecorderService(_ => currentInput, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        recorder.StartRecording(abortWhilePausedPath);
        if (!abortBeforeFirstBuffer)
        {
            currentInput.Emit(new byte[32]);
            Check(recorder.PauseRecording() && recorder.IsPaused, "pausa antes de abortar funciona");
        }
        var aborting = recorder.AbortRecordingAsync();
        if (abortBeforeFirstBuffer)
            currentInput.Emit(new byte[32]);
        currentInput.SignalStopped();
        await aborting.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!recorder.IsRecording && !recorder.IsPaused && currentInput.DisposeCount == 1 &&
              !File.Exists(abortWhilePausedPath) && !Directory.EnumerateFiles(waveDirectory.FullName, "*.wav.tmp").Any(),
            $"abortar ({(abortBeforeFirstBuffer ? "antes do 1o bloco" : "pausada")}) limpa estado sem salvar WAV");

        var nextPath = Path.Combine(waveDirectory.FullName, $"apos-abort-{abortBeforeFirstBuffer}.wav");
        currentInput = new FakeWaveInput();
        recorder.StartRecording(nextPath);
        currentInput.Emit(new byte[32]);
        var stop = recorder.StopRecordingAsync();
        currentInput.SignalStopped();
        Check(await stop.WaitAsync(TimeSpan.FromSeconds(5)) == nextPath,
            "nova gravação após abortar funciona normalmente");
    }

    var originalWave = Path.Combine(waveDirectory.FullName, "original.wav");
    using (var writer = new WaveFileWriter(originalWave, new WaveFormat(16000, 16, 1)))
        writer.Write(new byte[32], 0, 32);
    var originalBytes = File.ReadAllBytes(originalWave);
    using (var prepared = PreparedWaveInput.PrepareForWhisper(originalWave, default))
        Check(prepared.Path == originalWave, "um WAV compatível é usado diretamente");
    using (var source = PreparedWaveInput.OpenForTranscription(originalWave, default))
        Check(source.Position == 0 && source.ReadByte() == (byte)'R', "a transcrição no Ubuntu recebe o WAV validado desde o cabeçalho");
    Check(File.ReadAllBytes(originalWave).SequenceEqual(originalBytes), "finalizar a preparação preserva o arquivo fornecido");

    var partialFrame = Path.Combine(waveDirectory.FullName, "quadro-parcial.wav");
    using (var writer = new WaveFileWriter(partialFrame, new WaveFormat(16000, 16, 1)))
        writer.Write(new byte[31], 0, 31);
    var partialBytes = File.ReadAllBytes(partialFrame);
    await CheckFailure<InvalidDataException>(
        () => Task.FromResult(PreparedWaveInput.OpenForTranscription(partialFrame, default)),
        "quadro de áudio incompleto", "a entrada WSL rejeita um WAV com o último quadro parcial");
    await CheckFailure<InvalidDataException>(
        () => Task.FromResult(PreparedWaveInput.PrepareForWhisper(partialFrame, default)),
        "quadro de áudio incompleto", "a entrada Windows rejeita o mesmo WAV antes de transcrever");
    Check(File.ReadAllBytes(partialFrame).SequenceEqual(partialBytes), "o WAV inválido permanece intacto");

    var brokenWave = Path.Combine(waveDirectory.FullName, "wav-invalido.wav");
    File.WriteAllBytes(brokenWave, originalBytes[..^1]);
    await CheckFailure<InvalidDataException>(
        () => Task.FromResult(PreparedWaveInput.OpenForTranscription(brokenWave, default)),
        "vazio ou incompleto", "o WAV cortado antes do fim declarado é rejeitado");
    File.WriteAllBytes(brokenWave, originalBytes[..10]);
    await CheckFailure<InvalidDataException>(
        () => Task.FromResult(PreparedWaveInput.OpenForTranscription(brokenWave, default)),
        "cabeçalho do WAV", "um cabeçalho truncado recebe diagnóstico em português");
    var wrongFormat = originalBytes.ToArray();
    BinaryPrimitives.WriteInt16LittleEndian(wrongFormat.AsSpan(32), 0);
    File.WriteAllBytes(brokenWave, wrongFormat);
    await CheckFailure<InvalidDataException>(
        () => Task.FromResult(PreparedWaveInput.OpenForTranscription(brokenWave, default)),
        "cabeçalho do WAV", "o alinhamento zero é tratado como cabeçalho inválido");
    BinaryPrimitives.WriteInt16LittleEndian(wrongFormat.AsSpan(32), 2);
    BinaryPrimitives.WriteInt32LittleEndian(wrongFormat.AsSpan(28), 64000);
    File.WriteAllBytes(brokenWave, wrongFormat);
    await CheckFailure<InvalidDataException>(
        () => Task.FromResult(PreparedWaveInput.PrepareForWhisper(brokenWave, default)),
        "parâmetros de áudio", "a taxa de bytes PCM precisa ser coerente com o formato");

    using var speechInput = new MemoryStream(originalBytes, writable: false);
    using var speechStream = await WslPiperVoice.CaptureWaveAsync(StartChild("echo"), speechInput, default);
    var speechPath = speechStream.Name;
    Check(speechStream.Length == originalBytes.Length && speechStream.Position == 0,
        "a captura do Piper entrega o WAV em disco, inteiro e rebobinado");
    using (var playback = PiperPlaybackAudio.Prepare(speechStream, default))
    {
        Check(playback.Read(new byte[32], 0, 32) == 32 && playback.GetLevel(0) == 0 && speechStream.CanRead,
            "o WAV em disco é reproduzido com nível zero para silêncio");
    }
    Check(!speechStream.CanRead && !File.Exists(speechPath),
        "finalizar a reprodução fecha o leitor e remove o WAV temporário");

    const int sampleCount = 65;
    var pcm = new byte[sampleCount * sizeof(short)];
    for (var sample = 32; sample < sampleCount; sample++)
        pcm[sample * sizeof(short) + 1] = 0x10;
    using var meterWave = new MemoryStream();
    using (var writer = new WaveFileWriter(meterWave, new WaveFormat(1000, 16, 1)))
        writer.Write(pcm, 0, pcm.Length);
    var meterBytes = meterWave.ToArray();
    using var trackedWave = new TrackedWaveStream(meterBytes, meterBytes.Length - pcm.Length);
    using (var playback = PiperPlaybackAudio.Prepare(trackedWave, default))
    {
        Check(!trackedWave.SamplesWereRead, "a preparação do Piper lê o cabeçalho sem varrer as amostras");
        var received = new byte[pcm.Length + 4];
        var first = playback.Read(received, 4, 80);
        Check(first == 80 && trackedWave.SamplesWereRead && playback.GetLevel(0) == 0 &&
              Math.Abs(playback.GetLevel(64) - 0.55) < 0.000001,
            "a leitura calcula níveis de silêncio e de um quadro que ainda está sendo preenchido");
        var rest = playback.Read(received, 4 + first, pcm.Length - first);
        Check(first + rest == pcm.Length && received.AsSpan(4).SequenceEqual(pcm) &&
              Math.Abs(playback.GetLevel(64) - 0.55) < 0.000001 &&
              Math.Abs(playback.GetLevel(128) - 0.55) < 0.000001 && playback.GetLevel(192) == 0,
            "o medidor preserva o PCM e sincroniza os níveis mesmo com leituras de tamanhos diferentes");
    }

    speechInput.Position = 0;
    using var canceledSpeech = await WslPiperVoice.CaptureWaveAsync(StartChild("echo"), speechInput, default);
    var canceledSpeechPath = canceledSpeech.Name;
    await CheckFailure<OperationCanceledException>(() => Task.FromResult(
        PiperPlaybackAudio.Prepare(canceledSpeech, new CancellationToken(canceled: true))), "",
        "a preparação da reprodução respeita o cancelamento");
    Check(!canceledSpeech.CanRead && !File.Exists(canceledSpeechPath),
        "cancelar a preparação remove o WAV temporário");

    speechInput.Position = 0;
    using var stoppedWave = await WslPiperVoice.CaptureWaveAsync(StartChild("echo"), speechInput, default);
    var stoppedWavePath = stoppedWave.Name;
    var fakeOutput = new FakeWavePlayer(() => stoppedWave.CanRead);
    var session = PiperPlaybackSession.Start(fakeOutput, PiperPlaybackAudio.Prepare(stoppedWave, default));
    session.RequestStop();
    session.RequestStop();
    Check(fakeOutput.StopCount == 1 && fakeOutput.DisposeCount == 0 && stoppedWave.CanRead &&
          !session.Completion.IsCompleted,
        "pedir a parada mantém o WAV aberto até a confirmação do dispositivo");
    fakeOutput.SignalStopped();
    fakeOutput.SignalStopped();
    Check(await session.Completion == null && fakeOutput.DisposeCount == 1 && fakeOutput.AudioWasOpenAtDisposal &&
          !stoppedWave.CanRead && !File.Exists(stoppedWavePath),
        "a confirmação libera o dispositivo antes de eliminar o WAV e é tratada uma única vez");

    using var failedWave = new MemoryStream(originalBytes);
    var voiceTurn = new PetVoiceTurn();
    using (var speech = voiceTurn.BeginSpeech(default))
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var playback = voiceTurn.SynthesizeAndPlayAsync(_ => { entered.SetResult(); return delayed.Task; },
            speech, () => throw new InvalidOperationException("dispositivo aberto após cancelar"));
        await entered.Task;
        voiceTurn.StopSpeech();
        using var late = new MemoryStream(originalBytes);
        delayed.SetResult(late);
        try { await playback; throw new InvalidOperationException("fala cancelada foi aceita"); }
        catch (OperationCanceledException) when (speech.IsCancellationRequested) { }
        Check(!late.CanRead && voiceTurn.Playback is null && voiceTurn.LastFishOutput is null,
            "áudio tardio após cancelar é liberado sem tocar nem substituir o replay");
        voiceTurn.EndSpeech(speech);
    }
    var failedOutput = new FakeWavePlayer(() => failedWave.CanRead) { FailToStart = true };
    await CheckFailure<InvalidOperationException>(() => Task.FromResult(
        PiperPlaybackSession.Start(failedOutput, PiperPlaybackAudio.Prepare(failedWave, default))),
        "falha sintética", "uma falha ao iniciar a reprodução chega ao chamador");
    Check(failedOutput.DisposeCount == 1 && failedOutput.AudioWasOpenAtDisposal && !failedWave.CanRead,
        "uma falha ao iniciar também libera o dispositivo e o WAV");

    await CheckFailure<InvalidDataException>(
        () => WslPiperVoice.CaptureWaveAsync(StartChild("exit-error"), Stream.Null, default),
        "excedeu 64 MiB", "a captura mantém o diagnóstico para o teto do WAV");

    var longWave = Path.Combine(waveDirectory.FullName, "longo.wav");
    using (var writer = new WaveFileWriter(longWave, new WaveFormat(1, 8, 1)))
        writer.Write(new byte[901], 0, 901);
    await CheckFailure<InvalidDataException>(() => Task.FromResult(PreparedWaveInput.OpenForTranscription(longWave, default)),
        "15 minutos", "o limite de duração é aplicado antes da transcrição");

    var largeWave = Path.Combine(waveDirectory.FullName, "grande.wav");
    using (var file = File.Create(largeWave))
        file.SetLength(PreparedWaveInput.MaximumFileBytes + 1);
    await CheckFailure<InvalidDataException>(() => Task.FromResult(PreparedWaveInput.OpenForTranscription(largeWave, default)),
        "256 MiB", "o limite de bytes é aplicado antes de ler o cabeçalho");

    var incompatible = Path.Combine(waveDirectory.FullName, "converter.wav");
    using (var writer = new WaveFileWriter(incompatible, new WaveFormat(22050, 16, 1)))
        writer.Write(new byte[32], 0, 32);
    var incompatibleBytes = File.ReadAllBytes(incompatible);
    using var cancellation = new CancellationTokenSource();
    var fileCount = waveDirectory.EnumerateFiles().Count();
    foreach (var (resampler, message, description) in new[]
    {
        (new SyntheticResampler(), "não gerou áudio", "a conversão vazia é rejeitada"),
        (new SyntheticResampler(3), "quadro de áudio incompleto", "a conversão recusa um último quadro parcial"),
        (new SyntheticResampler(-1), "bloco de áudio inválido", "a conversão rejeita uma contagem de bytes inválida"),
        (new SyntheticResampler(2) { WaveFormat = new(22050, 16, 1) }, "formato esperado",
            "a conversão recusa áudio que não esteja no formato do Whisper")
    })
        await CheckFailure<InvalidDataException>(() =>
        {
            using var prepared = PreparedWaveInput.PrepareForWhisper(
                incompatible, default, waveDirectory.FullName, _ => resampler);
            return Task.CompletedTask;
        }, message, description);

    string convertedPath;
    using (var prepared = PreparedWaveInput.PrepareForWhisper(
        incompatible, default, waveDirectory.FullName, _ => new SyntheticResampler(1, 3)))
    {
        convertedPath = prepared.Path;
        using var converted = new WaveFileReader(convertedPath);
        Check(converted.Length == 4 && converted.WaveFormat.Equals(new WaveFormat(16000, 16, 1)),
            "o WAV convertido contém os quadros completos, mesmo quando um quadro cruza blocos de leitura");
    }
    Check(!File.Exists(convertedPath), "o WAV convertido é removido ao liberar a preparação");

    await CheckFailure<OperationCanceledException>(() => Task.FromResult(PreparedWaveInput.PrepareForWhisper(
        incompatible, cancellation.Token, waveDirectory.FullName,
        _ => new SyntheticResampler(2) { OnEndOfInput = cancellation.Cancel })),
        "", "o cancelamento é observado mesmo quando o conversor retorna o fim do áudio");
    Check(waveDirectory.EnumerateFiles().Count() == fileCount &&
          File.ReadAllBytes(incompatible).SequenceEqual(incompatibleBytes),
        "as conversões canceladas ou inválidas removem os temporários e preservam o original");
}
finally
{
    waveDirectory.Delete(recursive: true);
}

var fishAudioDirectory = Directory.CreateTempSubdirectory("panda-fish-audio");
try
{
    var fishConfigPath = Path.Combine(fishAudioDirectory.FullName, "pipeline-config.json");
    PetAiPipelineConfigStore.Save(new PetAiPipelineConfig
    {
        FishAudio = new FishAudioConfig
        {
            ApiKey = OperatingSystem.IsWindows() ? "test-key-123" : "",
            Model = "s3-pro-free",
            ReferenceId = "ref-abc",
            Format = ".MP3",
            SaveDirectory = fishAudioDirectory.FullName,
            EnablePromptFormatting = true,
            ListIntensity = FishAudioListIntensity.Explosive,
            CustomListTags = "[calm], serious"
        }
    }, fishConfigPath);
    var reloadedFishConfig = PetAiPipelineConfigStore.Load(fishConfigPath);
    Check(reloadedFishConfig.FishAudio.ApiKey == (OperatingSystem.IsWindows() ? "test-key-123" : "") &&
          reloadedFishConfig.FishAudio.Model == "s3-pro-free" &&
          reloadedFishConfig.FishAudio.ReferenceId == "ref-abc" &&
          reloadedFishConfig.FishAudio.Format == "mp3" &&
          reloadedFishConfig.FishAudio.SaveDirectory == fishAudioDirectory.FullName &&
          reloadedFishConfig.FishAudio.EnablePromptFormatting &&
          reloadedFishConfig.FishAudio.ListIntensity == FishAudioListIntensity.Explosive &&
          reloadedFishConfig.FishAudio.CustomListTags == "[calm], serious",
        "a configuração da Fish Audio é normalizada e persistida corretamente");
    reloadedFishConfig.FishAudio.ApiKey = "test-key-123";

    var previousEnvKey = Environment.GetEnvironmentVariable(FishAudioTtsService.ApiKeyEnvironmentVariable);
    try
    {
        Environment.SetEnvironmentVariable(FishAudioTtsService.ApiKeyEnvironmentVariable, null);
        using var unusedClient = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        await CheckFailure<InvalidOperationException>(
            () => FishAudioTtsService.SynthesizeToFileAsync(unusedClient, "Olá!", new FishAudioConfig { SaveDirectory = fishAudioDirectory.FullName }),
            "API Key",
            "a Fish Audio exige API Key configurada antes de enviar requisição");
    }
    finally
    {
        Environment.SetEnvironmentVariable(FishAudioTtsService.ApiKeyEnvironmentVariable, previousEnvKey);
    }

    string? capturedMethod = null;
    string? capturedUri = null;
    string? capturedAuth = null;
    string? capturedModelHeader = null;
    string? capturedBody = null;
    var syntheticMp3 = new byte[] { 0x49, 0x44, 0x33, 0x04, 0x00, 0x00, 0x01, 0x02 };

    using var fishSuccessClient = new HttpClient(new FakeHandler(request =>
    {
        capturedMethod = request.Method.Method;
        capturedUri = request.RequestUri?.ToString();
        capturedAuth = request.Headers.Authorization?.ToString();
        capturedModelHeader = request.Headers.TryGetValues("model", out var values) ? string.Join(",", values) : null;
        capturedBody = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(syntheticMp3)
        };
    }));

    var savedFishPath = await FishAudioTtsService.SynthesizeToFileAsync(
        fishSuccessClient,
        "[excited] Teste de voz!",
        reloadedFishConfig.FishAudio,
        "welcome");

    using var bodyJson = JsonDocument.Parse(capturedBody ?? "{}");
    Check(capturedMethod == "POST" &&
          capturedUri == FishAudioTtsService.Endpoint &&
          capturedAuth == "Bearer test-key-123" &&
          capturedModelHeader == "s3-pro-free" &&
          bodyJson.RootElement.GetProperty("text").GetString() == "[excited] Teste de voz!" &&
          bodyJson.RootElement.GetProperty("reference_id").GetString() == "ref-abc" &&
          bodyJson.RootElement.GetProperty("format").GetString() == "mp3" &&
          savedFishPath == Path.Combine(fishAudioDirectory.FullName, "welcome.mp3") &&
          File.ReadAllBytes(savedFishPath).SequenceEqual(syntheticMp3),
        "a Fish Audio envia os headers/JSON corretos e grava o áudio mp3 retornado no disco");

    using var fishErrorClient = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
    {
        Content = new StringContent("invalid token")
    }));
    await CheckFailure<InvalidOperationException>(
        () => FishAudioTtsService.SynthesizeToFileAsync(fishErrorClient, "Olá!", reloadedFishConfig.FishAudio),
        "401",
        "erros HTTP da Fish Audio reportam o status e detalhe da resposta");

    using var fishEmptyClient = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent([])
    }));
    await CheckFailure<InvalidOperationException>(
        () => FishAudioTtsService.SynthesizeToFileAsync(fishEmptyClient, "Olá!", reloadedFishConfig.FishAudio),
        "vazio",
        "resposta vazia da Fish Audio é rejeitada antes de gravar arquivo");

    var listInput = """
        ## Tarefas urgentes
        1. [ ] Primeiro ajuste
        2. [x] **Segundo** ajuste
        3. Terceiro ajuste
        4. Quarto ajuste
        5. Quinto ajuste
        """;

    var moderateFormatted = FishAudioPromptFormatter.Format(
        listInput,
        new FishAudioConfig { EnablePromptFormatting = true, ListIntensity = FishAudioListIntensity.Moderate });
    Check(moderateFormatted ==
          "Tarefas urgentes [break]\n" +
          "[calm] 1. Primeiro ajuste\n" +
          "[break] [serious] 2. Segundo ajuste\n" +
          "[break] [annoyed] 3. Terceiro ajuste\n" +
          "[break] [frustrated] 4. Quarto ajuste\n" +
          "[break] [angry] 5. Quinto ajuste",
        "a intensidade Moderada escala animosidade progressiva na listagem numerada e remove checkboxes/markdown");

    var bulletExplosive = FishAudioPromptFormatter.Format(
        "- Item um\n- Item dois\n- Item três\n- Item quatro\n- Item cinco",
        new FishAudioConfig { EnablePromptFormatting = true, ListIntensity = FishAudioListIntensity.Explosive });
    Check(bulletExplosive ==
          "[annoyed] Item um\n" +
          "[break] [frustrated] Item dois\n" +
          "[break] [angry] Item três\n" +
          "[break] [furious] Item quatro\n" +
          "[break] [shouting] Item cinco",
        "a intensidade Explosiva aplica escala de raiva até [shouting] em listas com marcadores");

    var subtleFormatted = FishAudioPromptFormatter.Format(
        "1. Calmo\n2. Curioso",
        new FishAudioConfig { EnablePromptFormatting = true, ListIntensity = FishAudioListIntensity.Subtle });
    Check(subtleFormatted == "[calm] 1. Calmo\n[break] [curious] 2. Curioso",
        "a intensidade Suave inicia em [calm] e evolui para [curious]");

    var offFormatted = FishAudioPromptFormatter.Format(
        "1. **Item**",
        new FishAudioConfig { EnablePromptFormatting = true, ListIntensity = FishAudioListIntensity.Off });
    Check(offFormatted == "1. Item",
        "com intensidade Off o formatador limpa Markdown sem injetar tags emocionais");

    var customFormatted = FishAudioPromptFormatter.Format(
        "- Primeiro\n- Segundo\n- Terceiro",
        new FishAudioConfig { EnablePromptFormatting = true, ListIntensity = FishAudioListIntensity.Moderate, CustomListTags = "whispering, serious, [laughing]" });
    Check(customFormatted == "[whispering] Primeiro\n[break] [serious] Segundo\n[break] [laughing] Terceiro",
        "tags personalizadas substituem a progressão padrão na lista");

    var idempotentFirst = FishAudioPromptFormatter.Format(
        "1. [excited] Já marcado\n2. Automático",
        new FishAudioConfig { EnablePromptFormatting = true, ListIntensity = FishAudioListIntensity.Intense });
    var idempotentSecond = FishAudioPromptFormatter.Format(
        idempotentFirst,
        new FishAudioConfig { EnablePromptFormatting = true, ListIntensity = FishAudioListIntensity.Intense });
    Check(idempotentFirst == "1. [excited] Já marcado\n[break] [annoyed] 2. Automático" &&
          idempotentSecond == idempotentFirst,
        "o formatador preserva tags manuais da Fish Audio e é idempotente ao rodar duas vezes");

    string? formattedPayloadText = null;
    using var fishFormattedClient = new HttpClient(new FakeHandler(request =>
    {
        var body = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? "{}";
        using var doc = JsonDocument.Parse(body);
        formattedPayloadText = doc.RootElement.GetProperty("text").GetString();
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(syntheticMp3)
        };
    }));

    await FishAudioTtsService.SynthesizeToFileAsync(
        fishFormattedClient,
        "1. Primeiro\n2. Segundo",
        new FishAudioConfig
        {
            ApiKey = "test-key",
            SaveDirectory = fishAudioDirectory.FullName,
            EnablePromptFormatting = true,
            ListIntensity = FishAudioListIntensity.Intense
        },
        "formatted-list");
    Check(formattedPayloadText == "[serious] 1. Primeiro\n[break] [annoyed] 2. Segundo",
        "FishAudioTtsService aplica automaticamente o formatador progressivo quando habilitado");

    await FishAudioTtsService.SynthesizeToFileAsync(
        fishFormattedClient,
        "1. Primeiro\n2. Segundo",
        new FishAudioConfig
        {
            ApiKey = "test-key",
            SaveDirectory = fishAudioDirectory.FullName,
            EnablePromptFormatting = false,
            ListIntensity = FishAudioListIntensity.Intense
        },
        "raw-list");
    Check(formattedPayloadText == "1. Primeiro\n2. Segundo",
        "FishAudioTtsService mantém o texto original quando a formatação automática está desativada");

    var normalizedTagSample = FishAudioPromptFormatter.NormalizeFishTagsAndEmojis(
        "[excited]Olá! 😊\n[angry][shouting]Chega!🌟\nPosso ajudar.[break]Vamos lá!");
    Check(normalizedTagSample ==
          "[excited] Olá!\n[angry][shouting] Chega!\nPosso ajudar. [break] Vamos lá!",
        "NormalizeFishTagsAndEmojis corrige espaço após tags, separa [break] e remove emojis");

    string? prosodyText = null;
    bool? prosodyNormalize = null;
    using var fishProsodyClient = new HttpClient(new FakeHandler(request =>
    {
        var body = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? "{}";
        using var doc = JsonDocument.Parse(body);
        prosodyText = doc.RootElement.GetProperty("text").GetString();
        prosodyNormalize = doc.RootElement.GetProperty("prosody").GetProperty("normalize_loudness").GetBoolean();
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(syntheticMp3)
        };
    }));

    await FishAudioTtsService.SynthesizeToFileAsync(
        fishProsodyClient,
        "[excited]Olá! 😊",
        new FishAudioConfig
        {
            ApiKey = "test-key",
            SaveDirectory = fishAudioDirectory.FullName,
            EnablePromptFormatting = false
        },
        "prosody-default");
    Check(prosodyText == "[excited] Olá!" && prosodyNormalize == false,
        "FishAudioTtsService envia normalize_loudness=false por padrão e normaliza espaço/emoji");

    await FishAudioTtsService.SynthesizeToFileAsync(
        fishProsodyClient,
        "Texto normal",
        new FishAudioConfig
        {
            ApiKey = "test-key",
            SaveDirectory = fishAudioDirectory.FullName,
            NormalizeLoudness = true
        },
        "prosody-normalized");
    Check(prosodyNormalize == true,
        "FishAudioTtsService envia normalize_loudness=true quando configurado");

    var directorPrompt = FishAudioEmotionDirectorService.BuildSystemPrompt(
        new FishAudioConfig { ListIntensity = FishAudioListIntensity.Explosive });
    Check(directorPrompt.Contains("[excited]", StringComparison.Ordinal) &&
          directorPrompt.Contains("[sarcastic]", StringComparison.Ordinal) &&
          directorPrompt.Contains("[whispering]", StringComparison.Ordinal) &&
          directorPrompt.Contains("[laughing]", StringComparison.Ordinal) &&
          directorPrompt.Contains("[long-break]", StringComparison.Ordinal) &&
          directorPrompt.Contains("<whisper>", StringComparison.Ordinal) &&
          directorPrompt.Contains("Explosive", StringComparison.Ordinal),
        "FishAudioEmotionDirectorService inclui catálogo oficial da Fish Audio e regras de espaçamento/intensidade");

    var llmContentJson = JsonSerializer.Serialize(new
    {
        directed_text = "[excited]Olá Maestro! 🌟[break][whispering]Segredo.",
        notes = new[] { "Abertura empolgada", "Transição para sussurro com pausa" }
    });
    using var directorClient = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = OllamaReply(llmContentJson)
    }));
    var directedResult = await FishAudioEmotionDirectorService.DirectAsync(
        directorClient,
        "Olá Maestro! Segredo.",
        PetChatConfiguration.Default,
        new PetAiPipelineConfig { PrimaryModel = "llama3.1:8b" },
        CancellationToken.None);
    Check(directedResult.DirectedText == "[excited] Olá Maestro! [break] [whispering] Segredo." &&
          directedResult.Notes.Length == 2 &&
          directedResult.ModelUsed == "llama3.1:8b",
        "FishAudioEmotionDirectorService analisa resposta do Ollama e normaliza tags/emojis no texto final");
}
finally
{
    fishAudioDirectory.Delete(recursive: true);
}

static Task RunChild(string mode, Stream input, Stream output, int limit, TimeSpan timeout, CancellationToken token = default) =>
    PetProcessRunner.RunAsync(StartChild(mode), input, output, limit, "Provedor sintético", timeout, token);

static ProcessStartInfo StartChild(string mode)
{
    var executable = Environment.ProcessPath!;
    var start = new ProcessStartInfo(executable)
    {
        UseShellExecute = false,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        CreateNoWindow = true
    };
    if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
    start.ArgumentList.Add("--child");
    start.ArgumentList.Add(mode);
    return start;
}

static StringContent OllamaReply(string content) => new(JsonSerializer.Serialize(new { message = new { content } }));

static HttpClient Respond(HttpContent content, HttpStatusCode status = HttpStatusCode.OK) =>
    new(new FakeHandler(_ => new HttpResponseMessage(status) { Content = content }));

static async Task Expect<T>(HttpContent content, string message, string description, HttpStatusCode status = HttpStatusCode.OK)
    where T : Exception
{
    using var client = Respond(content, status);
    await CheckFailure<T>(() => PetChatService.AskAsync(client, "Teste", PetChatConfiguration.Default, default), message, description);
}

static async Task CheckFailure<T>(Func<Task> request, string message, string description) where T : Exception
{
    try { await request(); }
    catch (T error)
    {
        Check(error.Message.Contains(message, StringComparison.Ordinal), description);
        return;
    }
    Check(false, description);
}

static void Check(bool condition, string description)
{
    if (!condition)
        throw new InvalidOperationException($"FAIL: {description}");
    Console.WriteLine($"PASS: {description}");
}

sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(respond(request));
}

sealed class UndeclaredContent(byte[] bytes) : ByteArrayContent(bytes)
{
    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}

sealed class FailingOllamaBody : MemoryStream
{
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromException<int>(new IOException("corpo de teste interrompido"));
}

sealed class LateOllamaBody(byte[] content) : MemoryStream(content, writable: false)
{
    private readonly TaskCompletionSource _waitingForEnd = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task WaitingForEnd => _waitingForEnd.Task;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (Position < Length)
            return await base.ReadAsync(buffer, cancellationToken);

        _waitingForEnd.TrySetResult();
        try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        return 0;
    }
}

sealed class BlockingStream : Stream
{
    private readonly TaskCompletionSource _reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Reading => _reading.Task;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        _reading.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        return 0;
    }
}

sealed class SignallingOutput : MemoryStream
{
    private readonly TaskCompletionSource _received = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Received => _received.Task;

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var write = base.WriteAsync(buffer, cancellationToken);
        _received.TrySetResult();
        return write;
    }
}

sealed class FailingProcessOutput(Exception error) : MemoryStream
{
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(error);
}

sealed class FailingProcessInput() : MemoryStream(new byte[64], writable: false)
{
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        Position < Length
            ? base.ReadAsync(buffer, cancellationToken)
            : ValueTask.FromException<int>(new IOException("falha sintética ao ler áudio"));
}

sealed class TrackedWaveStream(byte[] wave, long sampleStart) : MemoryStream(wave, writable: false)
{
    public bool SamplesWereRead { get; private set; }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var start = Position;
        var read = base.Read(buffer, offset, count);
        SamplesWereRead |= Position > Math.Max(start, sampleStart);
        return read;
    }

    public override int Read(Span<byte> buffer)
    {
        var start = Position;
        var read = base.Read(buffer);
        SamplesWereRead |= Position > Math.Max(start, sampleStart);
        return read;
    }
}

sealed class FakeWavePlayer(Func<bool> isAudioOpen) : IWavePlayer
{
    public int StopCount { get; private set; }
    public int DisposeCount { get; private set; }
    public bool AudioWasOpenAtDisposal { get; private set; }
    public bool FailToStart { get; init; }
    public float Volume { get; set; }
    public PlaybackState PlaybackState { get; private set; }
    public WaveFormat OutputWaveFormat { get; private set; } = null!;
    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    public void Init(IWaveProvider waveProvider) => OutputWaveFormat = waveProvider.WaveFormat;

    public void Play()
    {
        if (FailToStart)
            throw new InvalidOperationException("falha sintética ao iniciar");
        PlaybackState = PlaybackState.Playing;
    }

    public void Pause() => PlaybackState = PlaybackState.Paused;
    public void Stop() => StopCount++;

    public void SignalStopped()
    {
        PlaybackState = PlaybackState.Stopped;
        PlaybackStopped?.Invoke(this, new StoppedEventArgs());
    }

    public void Dispose()
    {
        DisposeCount++;
        AudioWasOpenAtDisposal = isAudioOpen();
    }
}

sealed class FakeWhisperFactory : IDisposable
{
    public int DisposeCount { get; private set; }
    public void Dispose() => DisposeCount++;
}

sealed class FakeWaveInput : IWaveIn
{
    public WaveFormat WaveFormat { get; set; } = null!;
    public int StopCount { get; private set; }
    public int DisposeCount { get; private set; }
    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;

    public void StartRecording() { }
    public void StopRecording() => StopCount++;
    public void Dispose() => DisposeCount++;
    public void Emit(byte[] buffer) => DataAvailable?.Invoke(this, new WaveInEventArgs(buffer, buffer.Length));
    public void SignalStopped() => RecordingStopped?.Invoke(this, new StoppedEventArgs());
}

sealed class SyntheticResampler(params int[] reads) : IWaveProvider
{
    private int _nextRead;
    public WaveFormat WaveFormat { get; init; } = new(16000, 16, 1);
    public Action? OnEndOfInput { get; init; }

    public int Read(byte[] buffer, int offset, int count)
    {
        if (_nextRead < reads.Length)
            return reads[_nextRead++];

        OnEndOfInput?.Invoke();
        return 0;
    }
}
