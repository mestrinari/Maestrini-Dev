using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;

namespace MaestriniDev.Services.PetAi;

internal sealed class PetProcessExitException(string provider, int exitCode, string? detail = null)
    : InvalidOperationException($"{provider} encerrou com código {exitCode}."
        + (string.IsNullOrWhiteSpace(detail) ? "" : $" {detail}"))
{
    public int ExitCode { get; } = exitCode;
}

internal static class PetProcessRunner
{
    private const int MaximumErrorBytes = 64 * 1024;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> Workers = new();
    internal static (int Id, string Name)[] RunningWorkers() => Workers.Select(item => (item.Key, item.Value)).ToArray();
    private sealed class DiagnosticLines(string provider, InferenceRun? telemetry = null)
    {
        private readonly StringBuilder _line = new();
        internal void Add(ReadOnlySpan<char> chars)
        {
            foreach (var c in chars)
            {
                if (c is '\n' or '\r') Flush();
                else
                {
                    _line.Append(c);
                    if (_line.Length >= 2048) Flush();
                }
            }
        }
        internal void Flush()
        {
            if (_line.Length == 0) return;
            var line = _line.ToString();
            InferenceRun.Event($"{provider} · {line}");
            telemetry?.ObserveProgress(line);
            _line.Clear();
        }
    }

    internal static Task RunInferenceAsync(ProcessStartInfo start, Stream input, Stream output, int maximumOutputBytes,
        string provider, TimeSpan timeout, CancellationToken token, bool includeErrorDetail = false,
        bool retainErrorTailOnly = false, string? model = null) =>
        new InferenceRun(start.FileName == "wsl.exe" ? "wsl" : "process", provider, model).ExecuteAsync(async _ =>
        {
            await RunAsync(start, input, output, maximumOutputBytes, provider, timeout, token,
                includeErrorDetail, retainErrorTailOnly).ConfigureAwait(false);
            return true;
        }, token);

    public static async Task RunAsync(ProcessStartInfo start, Stream input, Stream output,
        int maximumOutputBytes, string provider, TimeSpan timeout, CancellationToken cancellationToken,
        bool includeErrorDetail = false, bool retainErrorTailOnly = false, bool monitorStandardOutput = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = new CancellationTokenSource(timeout);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        var telemetry = InferenceRun.Current;
        if (telemetry is not null) telemetry.Stage = "runtimeStartup";
        var wslTarget = PrepareWslKillTarget(start);
        var started = Stopwatch.GetTimestamp();
        using var process = StartProcess(start, provider);
        Workers[process.Id] = provider;
        if (telemetry is not null)
        {
            telemetry.Metrics.RuntimeStartupMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            telemetry.Stage = "worker";
        }
        using var stopOnCancellation = stop.Token.Register(() => TryKill(process, wslTarget));
        ExceptionDispatchInfo? firstStreamFailure = null;
        void StopForStreamFailure(Exception error)
        {
            if (!stop.IsCancellationRequested &&
                Interlocked.CompareExchange(ref firstStreamFailure, ExceptionDispatchInfo.Capture(error), null) is null)
                stop.Cancel();
        }

        using var standardError = includeErrorDetail ? new MemoryStream() : null;
        try
        {
            var write = WriteInputAsync(process.StandardInput.BaseStream, input, provider, stop.Token, StopForStreamFailure);
            var read = DrainAsync(process.StandardOutput.BaseStream, output, maximumOutputBytes, provider, stop.Token, StopForStreamFailure, monitorStandardOutput);
            var errors = retainErrorTailOnly
                ? DrainErrorTailAsync(process.StandardError.BaseStream, standardError, MaximumErrorBytes, provider, stop.Token, StopForStreamFailure, telemetry)
                : DrainAsync(process.StandardError.BaseStream, (Stream?)standardError ?? Stream.Null, MaximumErrorBytes, provider, stop.Token, StopForStreamFailure, monitor: true);
            var exit = process.WaitForExitAsync(stop.Token);
            await Task.WhenAll(write, read, errors, exit).ConfigureAwait(false);
            stop.Token.ThrowIfCancellationRequested();

            if (telemetry is not null) telemetry.ExitCode = process.ExitCode;
            if (process.ExitCode != 0)
            {
                var detail = standardError is null ? null
                    : Encoding.UTF8.GetString(standardError.GetBuffer(), 0, (int)standardError.Length).Trim();
                const int maximumDetailLength = 2048;
                if (detail?.Length > maximumDetailLength)
                    detail = "…" + detail[^maximumDetailLength..];
                throw new PetProcessExitException(provider, process.ExitCode, detail);
            }
            if (await write.ConfigureAwait(false) is { } pipeError)
                throw new IOException($"Não foi possível enviar os dados completos a {provider}.", pipeError);
        }
        catch (Exception error)
        {
            Volatile.Read(ref firstStreamFailure)?.Throw();
            cancellationToken.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
                throw new TimeoutException($"{provider} excedeu o tempo limite.", error);
            throw;
        }
        finally
        {
            Workers.TryRemove(process.Id, out _);
            await StopProcessAsync(process, wslTarget).ConfigureAwait(false);
            if (telemetry is not null)
                telemetry.Metrics.ProviderTotalMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
    }

    private static Process StartProcess(ProcessStartInfo start, string provider)
    {
        try
        {
            return Process.Start(start) ?? throw new InvalidOperationException($"Não foi possível iniciar {provider}.");
        }
        catch (Win32Exception error)
        {
            throw new InvalidOperationException($"Não foi possível iniciar {provider}. Verifique a instalação local.", error);
        }
    }

    private static async Task<IOException?> WriteInputAsync(
        Stream pipe, Stream input, string provider, CancellationToken cancellationToken, Action<Exception> onFailure)
    {
        try
        {
            using (pipe)
            {
                var buffer = new byte[64 * 1024];
                while (true)
                {
                    int read;
                    try
                    {
                        read = await input.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                    }
                    catch (IOException error)
                    {
                        onFailure(new IOException($"Não foi possível ler a entrada para {provider}.", error));
                        return null;
                    }

                    if (read == 0)
                        return null;

                    await pipe.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (IOException error)
        {
            // A closed stdin may be the consequence of a provider error. Read its exit code first.
            return error;
        }
        catch (Exception error)
        {
            onFailure(error);
            throw;
        }
    }

    private static async Task DrainAsync(Stream pipe, Stream destination, int maximumBytes, string provider,
        CancellationToken cancellationToken, Action<Exception> onFailure, bool monitor = false)
    {
        var buffer = new byte[8192];
        var decoder = monitor ? Encoding.UTF8.GetDecoder() : null;
        var lines = monitor ? new DiagnosticLines(provider) : null;
        var chars = monitor ? new char[8192] : null;
        var remaining = maximumBytes;
        try
        {
            while (true)
            {
                int read = await pipe.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    lines?.Flush();
                    return;
                }
                if (read > remaining)
                    throw new InvalidDataException($"{provider} excedeu o limite de saída.");

                remaining -= read;
                if (decoder is not null && chars is not null)
                {
                    var length = decoder.GetChars(buffer, 0, read, chars, 0);
                    lines!.Add(chars.AsSpan(0, length));
                }
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception error)
        {
            onFailure(error);
            throw;
        }
    }

    private static async Task DrainErrorTailAsync(Stream pipe, MemoryStream? destination, int maximumTailBytes, string provider,
        CancellationToken cancellationToken, Action<Exception> onFailure, InferenceRun? telemetry)
    {
        var buffer = new byte[8192];
        var decoder = Encoding.UTF8.GetDecoder();
        var lines = new DiagnosticLines(provider, telemetry);
        var chars = new char[8192];
        byte[]? tail = destination is not null && maximumTailBytes > 0 ? new byte[maximumTailBytes] : null;
        var head = 0;
        var count = 0;
        try
        {
            while (true)
            {
                int read = await pipe.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    break;
                var decoded = decoder.GetChars(buffer, 0, read, chars, 0);
                if (decoded > 0)
                {
                    lines.Add(chars.AsSpan(0, decoded));
                }
                if (tail is null)
                    continue;

                if (read >= tail.Length)
                {
                    Buffer.BlockCopy(buffer, read - tail.Length, tail, 0, tail.Length);
                    head = 0;
                    count = tail.Length;
                    continue;
                }

                var firstCopy = Math.Min(read, tail.Length - head);
                Buffer.BlockCopy(buffer, 0, tail, head, firstCopy);
                var remainingCopy = read - firstCopy;
                if (remainingCopy > 0)
                    Buffer.BlockCopy(buffer, firstCopy, tail, 0, remainingCopy);
                head = (head + read) % tail.Length;
                count = Math.Min(tail.Length, count + read);
            }

            lines.Flush();
            if (destination is not null && tail is not null && count > 0)
            {
                var start = (head - count + tail.Length) % tail.Length;
                var firstSegment = Math.Min(count, tail.Length - start);
                destination.Write(tail, start, firstSegment);
                if (firstSegment < count)
                    destination.Write(tail, 0, count - firstSegment);
            }
        }
        catch (Exception error)
        {
            onFailure(error);
            throw;
        }
    }

    private sealed record WslKillTarget(string? Distro, string? User, string RunId);

    private static WslKillTarget? PrepareWslKillTarget(ProcessStartInfo start)
    {
        if (!OperatingSystem.IsWindows() || !IsWslExecutable(start.FileName))
            return null;

        var runId = Guid.NewGuid().ToString("N");
        start.Environment["MAESTRINI_RUN_ID"] = runId;
        start.Environment["WSLENV"] = AppendWslEnv(start.Environment.TryGetValue("WSLENV", out var existing) ? existing : null, "MAESTRINI_RUN_ID/u");

        string? distro = null;
        string? user = null;
        var args = start.ArgumentList;
        for (var i = 0; i + 1 < args.Count; i++)
        {
            if (args[i] == "-d" && distro is null) distro = args[i + 1];
            else if (args[i] == "-u" && user is null) user = args[i + 1];
            else if (args[i] == "--exec") break;
        }
        return new WslKillTarget(distro, user, runId);
    }

    private static bool IsWslExecutable(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        var name = Path.GetFileName(fileName);
        return name.Equals("wsl.exe", StringComparison.OrdinalIgnoreCase)
            || name.Equals("wsl", StringComparison.OrdinalIgnoreCase);
    }

    private static string AppendWslEnv(string? existing, string entry)
    {
        if (string.IsNullOrWhiteSpace(existing)) return entry;
        var parts = existing.Split(':', StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(p => p.Equals(entry, StringComparison.OrdinalIgnoreCase))
            ? existing
            : $"{existing}:{entry}";
    }

    private static async Task StopProcessAsync(Process process, WslKillTarget? wslTarget)
    {
        var wasRunning = TryKill(process, wslTarget);
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or TimeoutException)
        {
            Debug.WriteLine($"Encerramento do processo local: {error.GetType().Name}");
        }
        if (wasRunning && wslTarget is not null)
            KillWslProcessGroup(wslTarget);
    }

    private static bool TryKill(Process process, WslKillTarget? wslTarget)
    {
        var killed = false;
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                killed = true;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            Debug.WriteLine($"Encerramento do processo local: {error.GetType().Name}");
        }
        if (killed && wslTarget is not null)
            KillWslProcessGroup(wslTarget);
        return killed;
    }

    private static void KillWslProcessGroup(WslKillTarget target)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var cleanup = new ProcessStartInfo("wsl.exe")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                cleanup.Environment["WSL_UTF8"] = "1";
                if (!string.IsNullOrWhiteSpace(target.Distro))
                {
                    cleanup.ArgumentList.Add("-d");
                    cleanup.ArgumentList.Add(target.Distro);
                }
                if (!string.IsNullOrWhiteSpace(target.User))
                {
                    cleanup.ArgumentList.Add("-u");
                    cleanup.ArgumentList.Add(target.User);
                }
                cleanup.ArgumentList.Add("--exec");
                cleanup.ArgumentList.Add("sh");
                cleanup.ArgumentList.Add("-c");
                cleanup.ArgumentList.Add(
                    "needle=\"MAESTRINI_RUN_ID=$1\"; pids=\"\"; " +
                    "for f in /proc/[0-9]*/environ; do " +
                    "  [ -r \"$f\" ] || continue; " +
                    "  if tr '\\0' '\\n' < \"$f\" 2>/dev/null | grep -Fxq \"$needle\"; then " +
                    "    p=\"${f#/proc/}\"; pids=\"$pids ${p%%/*}\"; " +
                    "  fi; " +
                    "done; " +
                    "if [ -n \"$pids\" ]; then kill -TERM $pids 2>/dev/null || true; sleep 0.4; kill -KILL $pids 2>/dev/null || true; fi");
                cleanup.ArgumentList.Add("sh");
                cleanup.ArgumentList.Add(target.RunId);

                using var proc = Process.Start(cleanup);
                if (proc is not null)
                    await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
            }
            catch
            {
                // Melhor esforço para limpar processos órfãos no WSL2 sem mascarar cancelamento.
            }
        });
    }
}
