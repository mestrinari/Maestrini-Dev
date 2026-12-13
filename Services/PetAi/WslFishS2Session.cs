using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace MaestriniDev.Services.PetAi;

internal sealed class WslFishS2Session : IDisposable
{
    private const int MaximumWaveBytes = 64 * 1024 * 1024;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly PetWslConfiguration _configuration = new();
    private readonly FishResidentProcess _worker = new("Fish S2 WSL", usesInput: true);
    private bool _gpuCodec;
    private InferenceRun? _activeRun;
    internal string RecentLogs => _worker.RecentLogs;
    internal void ClearLogs() => _worker.ClearLogs();

    internal Task<Stream> SynthesizeAsync(string text, string voice, CancellationToken token, bool gpuCodec)
    {
        if (text.Trim().EnumerateRunes().Count() is 0 or > 6000)
            throw new ArgumentException("O Fish S2 aceita de 1 a 6000 caracteres por fala.");
        if (!WslFishVoice.ListVoices(_configuration).Contains(voice, StringComparer.Ordinal))
            throw new InvalidOperationException("Selecione uma voz Fish com referência e transcrição disponíveis.");

        return new InferenceRun("fishSpeech", "speechSynthesis", voice)
            .ExecuteAsync(run => RunAsync(text, voice, gpuCodec, run, token), token);
    }

    private async Task<Stream> RunAsync(string text, string voice, bool gpuCodec, InferenceRun run, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _worker.Shutdown);
        var queuedAt = Stopwatch.GetTimestamp();
        await _gate.WaitAsync(lifetime.Token).ConfigureAwait(false);
        run.Details["sessionQueueMs"] = Stopwatch.GetElapsedTime(queuedAt).TotalMilliseconds;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(50));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, deadline.Token);
        var watch = Stopwatch.StartNew();
        try
        {
            stop.Token.ThrowIfCancellationRequested();
            _activeRun = run;
            var resident = _worker.Current;
            var reused = resident is not null && _gpuCodec == gpuCodec;
            var process = reused ? resident! : StartWorker(voice, gpuCodec);
            InferenceRun.Event($"Fish S2 WSL · {voice} · {(reused ? "modelo residente" : "iniciando modelo")} · PID {process.Id}");
            run.Details["modelVersion"] = "S2 Pro";
            run.Details["device"] = "cpu";
            run.Details["gpuCodecRequested"] = gpuCodec;
            run.Details["workerReused"] = reused;
            run.Details["workerProcessId"] = process.Id;
            run.Stage = "worker";

            using var abort = stop.Token.Register(() => _worker.Interrupt(process));
            var input = process.StandardInput.BaseStream;
            var request = JsonSerializer.SerializeToUtf8Bytes(new { text, voice });
            await input.WriteAsync(request, stop.Token).ConfigureAwait(false);
            await input.WriteAsync("\n"u8.ToArray(), stop.Token).ConfigureAwait(false);
            await input.FlushAsync(stop.Token).ConfigureAwait(false);

            var output = process.StandardOutput.BaseStream;
            var header = new byte[sizeof(int)];
            await output.ReadExactlyAsync(header, stop.Token).ConfigureAwait(false);
            var size = BinaryPrimitives.ReadInt32LittleEndian(header);
            if (size == -1) throw new FishRequestException("O Fish S2 aceita de 1 a 6000 caracteres por fala.");
            if (size == -2) throw new FishRequestException("O Fish S2 não conseguiu ler o WAV ou a transcrição de referência.");
            if (size is <= 44 or > MaximumWaveBytes)
                throw new InvalidDataException("O Fish S2 retornou um WAV com tamanho inválido.");
            var wav = PetSpeechArtifact.CreateBuffer(size);
            try
            {
                var buffer = new byte[Math.Min(65536, size)];
                var remaining = size;
                while (remaining > 0)
                {
                    var read = await output.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), stop.Token).ConfigureAwait(false);
                    if (read == 0)
                        throw new EndOfStreamException("O Fish S2 encerrou antes de entregar todo o áudio WAV.");
                    await wav.WriteAsync(buffer.AsMemory(0, read), stop.Token).ConfigureAwait(false);
                    remaining -= read;
                }
                stop.Token.ThrowIfCancellationRequested();
                wav.Position = 0;
                return wav;
            }
            catch
            {
                wav.Dispose();
                throw;
            }
        }
        catch (FishRequestException) { throw; }
        catch (Exception error)
        {
            var lastDiagnostic = _worker.LastDiagnostic;
            _worker.Stop();
            lifetime.Token.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
                throw new TimeoutException("O Fish S2 no WSL excedeu o tempo limite.", error);
            if (error is IOException && !string.IsNullOrWhiteSpace(lastDiagnostic))
                throw new IOException($"O processo Fish S2 encerrou antes de entregar o áudio. {lastDiagnostic}", error);
            throw;
        }
        finally
        {
            _activeRun = null;
            run.Metrics.ProviderTotalMs = watch.Elapsed.TotalMilliseconds;
            _gate.Release();
        }
    }

    private sealed class FishRequestException(string message) : ArgumentException(message);

    private Process StartWorker(string voice, bool gpuCodec)
    {
        var start = _configuration.FishS2(WslFishVoice.WorkerCode, voice, gpuCodec);
        start.ArgumentList.Add("--resident");
        var process = _worker.Start(start, message => _activeRun?.ObserveProgress(message));
        _gpuCodec = gpuCodec;
        return process;
    }

    public void Dispose() => _worker.Dispose();
}
