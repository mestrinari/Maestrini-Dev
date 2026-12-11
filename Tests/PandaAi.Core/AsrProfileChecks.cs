using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MaestriniDev.Services.PetAi;

internal static class AsrProfileChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        var root = Directory.CreateTempSubdirectory("panda-asr-");
        try
        {
            var user = Path.Combine(root.FullName, "user.json");
            var explicitPath = Path.Combine(root.FullName, "explicit.json");
            var (defaults, source) = AsrProfile.Resolve(null, user);
            check(source == "bundled" && defaults.Language == "pt" && defaults.FasterWhisper.BeamSize == 5 &&
                  defaults.FasterWhisper.CpuThreads == 8 && defaults.WhisperNet.CpuThreads is null,
                "o perfil distribuído preserva os parâmetros ASR operacionais");

            var custom = defaults with { FasterWhisper = defaults.FasterWhisper with { BeamSize = 2 } };
            File.WriteAllText(user, JsonSerializer.Serialize(custom, AsrProfile.JsonOptions));
            var (userSnapshot, userSource) = AsrProfile.Resolve(null, user);
            File.WriteAllText(explicitPath, JsonSerializer.Serialize(defaults, AsrProfile.JsonOptions));
            var (explicitSnapshot, explicitSource) = AsrProfile.Resolve(explicitPath, user);
            File.Copy(explicitPath, user, overwrite: true);
            check(userSource == "user" && explicitSource == "environment" &&
                  userSnapshot.FasterWhisper.BeamSize == 2 && explicitSnapshot.FasterWhisper.BeamSize == 5,
                "a seleção explícita prevalece e editar o perfil no disco não altera um snapshot aberto");

            var json = JsonSerializer.SerializeToNode(defaults, AsrProfile.JsonOptions)!.AsObject();
            var requests = json["fasterWhisper"]!.AsObject();
            requests["beamSize"] = 0;
            CheckRejected(() => Read(json), check, "o ASR rejeita beam fora dos limites");
            requests["beamSize"] = 5;
            json["unknown"] = true;
            CheckRejected(() => Read(json), check, "o ASR rejeita chaves desconhecidas");
            json.Remove("unknown");
            requests.Remove("temperatures");
            CheckRejected(() => Read(json), check, "o ASR rejeita um campo obrigatório omitido");
            File.WriteAllText(user, "{ inválido");
            CheckRejected(() => AsrProfile.Resolve(null, user), check,
                "o ASR sinaliza um perfil selecionado inválido sem voltar silenciosamente aos padrões");

            var history = Path.Combine(root.FullName, "runs");
            await new AsrRun("faster-whisper", "small", history).ExecuteAsync(run =>
            {
                run.Observation = new("transcrição confidencial", JsonSerializer.SerializeToElement(new { computeType = "int8_float32" }),
                    null, "audio", "model", "revision", 1.5);
                return Task.FromResult(0);
            });
            await CaptureExpectedAsync<OperationCanceledException>(() =>
                new AsrRun("faster-whisper", "small", history).ExecuteAsync<int>(_ => throw new OperationCanceledException()));
            await CaptureExpectedAsync<TimeoutException>(() =>
                new AsrRun("whisper.net", "base.bin", history).ExecuteAsync<int>(_ => throw new TimeoutException()));
            await CaptureExpectedAsync<IOException>(() =>
                new AsrRun("faster-whisper", "small", history).ExecuteAsync<int>(_ => throw new IOException()));
            var logs = Directory.GetFiles(history).Select(File.ReadAllText).ToArray();
            var entries = logs.Select(log => JsonSerializer.Deserialize<JsonElement>(log)).ToArray();
            check(entries.Select(entry => entry.GetProperty("status").GetString()).Order()
                      .SequenceEqual(new[] { "Cancelled", "Completed", "Failed", "TimedOut" }) &&
                  logs.All(log => !log.Contains("transcrição confidencial") && !log.Contains("\"transcript\"")) &&
                  entries.Single(entry => entry.GetProperty("status").GetString() == "Completed")
                      .GetProperty("effectiveConfiguration").GetProperty("computeType").GetString() == "int8_float32",
                "o histórico registra sucesso, cancelamento, erro e timeout sem incluir a transcrição");

            var invalidAudio = Path.Combine(root.FullName, "invalid.wav");
            var failedRuns = Path.Combine(root.FullName, "failed-runs");
            File.WriteAllBytes(invalidAudio, [1, 2, 3]);
            var previous = Environment.GetEnvironmentVariable(AsrProfile.OverrideVariable);
            try
            {
                Environment.SetEnvironmentVariable(AsrProfile.OverrideVariable, explicitPath);
                await CaptureExpectedAsync<InvalidDataException>(() =>
                    WslWhisperService.TranscribeAsync(invalidAudio, "small", default, failedRuns));
            }
            finally
            {
                Environment.SetEnvironmentVariable(AsrProfile.OverrideVariable, previous);
            }
            using var failed = JsonDocument.Parse(File.ReadAllBytes(Directory.GetFiles(failedRuns).Single()));
            var record = failed.RootElement;
            check(record.GetProperty("status").GetString() == "Failed" &&
                  record.GetProperty("profileSource").GetString() == "environment" &&
                  record.GetProperty("requestedConfiguration").GetProperty("language").GetString() == "pt" &&
                  record.GetProperty("effectiveConfiguration").ValueKind == JsonValueKind.Null,
                "um WAV rejeitado antes da inferência preserva o perfil solicitado, com configuração efetiva desconhecida");
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static AsrProfile Read(JsonNode json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json.ToJsonString()));
        return AsrProfile.Read(stream);
    }

    private static void CheckRejected(Action action, Action<bool, string> check, string description)
    {
        try { action(); }
        catch (InvalidDataException) { check(true, description); return; }
        check(false, description);
    }

    private static async Task CaptureExpectedAsync<T>(Func<Task> execute) where T : Exception
    {
        try { await execute(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Esperava a exceção {typeof(T).Name}.");
    }
}
