using System.Text.Json;
using MaestriniDev.Services.PetAi;

internal static class InferenceResourceChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        var scheduler = new InferenceScheduler(1, 1, false);
        using var active = await scheduler.AcquireAsync(default);
        using var cancel = new CancellationTokenSource();
        var waiting = scheduler.AcquireAsync(cancel.Token);
        check(!waiting.IsCompleted, "uma operação aguarda o limite global sem bloquear o chamador");
        check(await Reject(() => scheduler.AcquireAsync(default)) == "queueFull", "a fila local tem capacidade limitada");
        cancel.Cancel();
        try { using var unexpected = await waiting; check(false, "a espera deveria ser cancelada"); }
        catch (OperationCanceledException) { check(true, "cancelar a espera libera sua posição na fila"); }
        var replacement = scheduler.AcquireAsync(default);
        active.Dispose();
        active.Dispose();
        using (await replacement.WaitAsync(TimeSpan.FromSeconds(3)))
            check(await Reject(() => new InferenceScheduler(1, 0, false, 100, () => 99).AcquireAsync(default)) == "lowMemory",
                "a reserva opcional usa memória física medida e uma liberação repetida é segura");

        var immediate = new InferenceScheduler(1, 64, true);
        using (await immediate.AcquireAsync(default))
            check(await Reject(() => immediate.AcquireAsync(default)) == "busy", "a política reject evita iniciar uma segunda operação");

        long available = 1;
        var memory = new InferenceScheduler(1, 0, false, 2, () => available);
        _ = await Reject(() => memory.AcquireAsync(default));
        available = 2;
        using (await memory.AcquireAsync(default))
            check(true, "rejeitar por memória insuficiente devolve a vaga");

        var directory = Directory.CreateTempSubdirectory("panda-inference-metrics-");
        try
        {
            using (InferenceRun.BeginPipeline())
            {
                await new InferenceRun("ollama", "chat", "fixture", directory.FullName).ExecuteAsync(run =>
                {
                    using var response = JsonDocument.Parse("""{"load_duration":0,"total_duration":40000000,"eval_duration":20000000,"eval_count":10}""");
                    OllamaClient.ObserveMetrics(response.RootElement, run.Metrics);
                    return Task.FromResult(0);
                }, default, scheduler);
                try
                {
                    await new InferenceRun("wsl", "analysis", null, directory.FullName).ExecuteAsync<int>(run =>
                    {
                        run.Stage = "worker";
                        throw new IOException("um texto privado que não pode aparecer no log");
                    }, default, scheduler);
                }
                catch (IOException) { }
            }
            var executed = false;
            using (await immediate.AcquireAsync(default))
            {
                try
                {
                    await new InferenceRun("wsl", "analysis", null, directory.FullName).ExecuteAsync(_ =>
                    {
                        executed = true;
                        return Task.FromResult(0);
                    }, default, immediate);
                }
                catch (InferenceRejectedException) { }
            }
            var logs = Directory.GetFiles(directory.FullName).Select(File.ReadAllText).ToArray();
            var entries = logs.Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
            var complete = entries.Single(value => value.GetProperty("status").GetString() == "Completed");
            var failure = entries.Single(value => value.GetProperty("status").GetString() == "Failed");
            var rejected = entries.Single(value => value.GetProperty("status").GetString() == "Rejected");
            check(!executed && rejected.GetProperty("stage").GetString() == "queued" &&
                  rejected.GetProperty("errorCode").GetString() == "busy",
                "a recusa é registrada sem chamar o adaptador");
            var metrics = complete.GetProperty("metrics");
            check(metrics.GetProperty("modelLoadMs").GetInt32() == 0 &&
                  metrics.GetProperty("inputTokens").ValueKind == JsonValueKind.Null &&
                  metrics.GetProperty("outputTokensPerSecond").GetDouble() == 500,
                "o registro converte nanossegundos e distingue zero de uma métrica ausente");
            check(complete.GetProperty("pipelineId").GetGuid() == failure.GetProperty("pipelineId").GetGuid() &&
                  failure.GetProperty("stage").GetString() == "worker" && logs.All(log => !log.Contains("texto privado")),
                "o mesmo pipeline correlaciona motores e registra estágio e tipo de falha sem conteúdo privado");
            using (await scheduler.AcquireAsync(default)) { }
            check(true, "a operação que falhou liberou a vaga para uma nova execução");
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task<string?> Reject(Func<Task<IDisposable>> acquire)
    {
        try { using var lease = await acquire(); return null; }
        catch (InferenceRejectedException error) { return error.Reason; }
    }
}
