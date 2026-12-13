using System.Diagnostics;
using MaestriniDev.Services.PetAi;

internal static class FishResidentChecks
{
    internal static async Task RunAsync(Action<bool, string> check, ProcessStartInfo child)
    {
        var maximum = FishVulkanHardware.Resolve(FishVulkanHardware.Default);
        var hybrid = FishVulkanHardware.Resolve(FishVulkanProfile.Hybrid);
        var start = new ProcessStartInfo();
        maximum.Apply(start);
        check(maximum.GpuLayers == 36 && maximum.Threads == Environment.ProcessorCount &&
              start.ArgumentList.Contains("--codec-follow-backend") && hybrid.GpuLayers == 24 && !hybrid.GpuCodec,
            "os perfis Máximo e Híbrido mantêm camadas, threads e política de codec");
        var root = Directory.CreateTempSubdirectory("panda-fish-cache-");
        try
        {
            const string key = "panda_fixture";
            var bytes = new byte[60];
            "S2VOICE\0"u8.CopyTo(bytes);
            var cache = new FishVulkanReferenceCache(root.FullName);
            using (var first = await cache.PrepareAsync(key, default))
            {
                using var cancel = new CancellationTokenSource();
                var queued = new FishVulkanReferenceCache(root.FullName).PrepareAsync(key, cancel.Token);
                check(!queued.IsCompleted, "duas sessões não publicam o mesmo perfil simultaneamente");
                cancel.Cancel();
                try { using var unexpected = await queued; check(false, "a espera pelo cache deve ser cancelável"); }
                catch (OperationCanceledException) { check(true, "é possível cancelar enquanto outra sessão grava a referência"); }

                var failure = Path.Combine(root.FullName, key + ".s2voice.sha256");
                await File.WriteAllBytesAsync(Path.Combine(first.DirectoryPath, key + ".s2voice"), bytes);
                Directory.CreateDirectory(failure);
                try { first.Publish(); check(false, "a publicação deve indicar falha de gravação"); }
                catch (IOException) { check(true, "falha na publicação do checksum mantém o cache recuperável"); }
                catch (UnauthorizedAccessException) { check(true, "falha na publicação do checksum mantém o cache recuperável"); }
                Directory.Delete(failure);
            }
            using (var retry = await cache.PrepareAsync(key, default))
            {
                check(!retry.Cached, "um perfil sem checksum nunca chega ao motor");
                await File.WriteAllBytesAsync(Path.Combine(retry.DirectoryPath, key + ".s2voice"), bytes);
                retry.Publish();
            }
            using (var ready = await cache.PrepareAsync(key, default))
            {
                await File.WriteAllBytesAsync(Path.Combine(root.FullName, key + ".s2voice"), [1, 2, 3]);
                using var rebuild = await cache.PrepareAsync(key, default);
                check(ready.Cached && !rebuild.Cached &&
                      File.ReadAllBytes(Path.Combine(ready.DirectoryPath, key + ".s2voice")).SequenceEqual(bytes),
                    "a leitura concorrente usa uma cópia íntegra e outro pedido reconstrói o perfil truncado");
            }
        }
        finally { root.Delete(recursive: true); }

        using var worker = new FishResidentProcess("worker sintético", usesInput: true);
        var process = worker.Start(child, _ => { });
        using var watcher = Process.GetProcessById(process.Id);
        _ = watcher.Handle;
        var stopped = worker.Shutdown;
        worker.Dispose();
        await watcher.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        check(stopped.IsCancellationRequested && worker.ProcessId is null,
            "fechar a sessão cancela os pedidos e encerra o processo residente");
    }
}
