using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace MaestriniDev.Services.PetAi;

internal sealed class FishResidentProcess(string name, bool usesInput = false) : IDisposable
{
    private readonly object _sync = new();
    private readonly Queue<string> _logs = new();
    private readonly CancellationTokenSource _shutdown = new();
    private volatile Process? _process;
    private bool _disposed;
    internal CancellationToken Shutdown => _shutdown.Token;
    internal Process? Current => _process is { } process && IsAlive(process) ? process : null;
    internal int? ProcessId
    {
        get
        {
            try { return Current?.Id; }
            catch (Exception error) when (error is InvalidOperationException or Win32Exception) { return null; }
        }
    }
    internal string? LastDiagnostic { get; private set; }
    internal string? Codec { get; private set; }
    internal string RecentLogs { get { lock (_sync) return string.Join(Environment.NewLine, _logs); } }
    internal void ClearLogs() { lock (_sync) _logs.Clear(); }

    internal Process Start(ProcessStartInfo start, Action<string> observe, bool highPriority = false)
    {
        Stop();
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            LastDiagnostic = null;
            Codec = null;
            var process = Process.Start(start) ?? throw new InvalidOperationException($"Não foi possível iniciar {name}.");
            if (highPriority)
            {
                try
                {
                    process.PriorityClass = ProcessPriorityClass.High;
                    process.PriorityBoostEnabled = true;
                }
                catch (Exception error) when (error is InvalidOperationException or Win32Exception or NotSupportedException) { }
            }
            _process = process;
            Record($"processo iniciado · PID {process.Id}");

            void RecordOutput(object sender, DataReceivedEventArgs e)
            {
                if (e.Data is not { Length: > 0 } message) return;
                lock (_sync)
                {
                    if (_process != process) return;
                    if (!message.StartsWith("[END]", StringComparison.Ordinal))
                        LastDiagnostic = message.Length > 1024 ? message[^1024..] : message;
                    const string codecPrefix = "[Codec] Backend: ";
                    if (message.StartsWith(codecPrefix, StringComparison.Ordinal)) Codec = message[codecPrefix.Length..];
                    Record(message);
                }
                observe(message);
            }

            process.ErrorDataReceived += RecordOutput;
            process.BeginErrorReadLine();
            if (!usesInput)
            {
                process.OutputDataReceived += RecordOutput;
                process.BeginOutputReadLine();
            }
            process.Exited += (_, _) => ThreadPool.QueueUserWorkItem(_ =>
            {
                int exitCode;
                try { exitCode = process.ExitCode; }
                catch (InvalidOperationException) { return; }
                lock (_sync)
                    if (_process == process)
                        Record($"processo encerrou · código {exitCode}");
            });
            process.EnableRaisingEvents = true;
            return process;
        }
    }

    private void Record(string message)
    {
        var entry = $"{name} · {message}";
        _logs.Enqueue(entry);
        while (_logs.Count > 200) _logs.Dequeue();
        InferenceRun.Event(entry);
    }

    internal void Interrupt(Process process)
    {
        // EOF also reaches the Python worker if wsl.exe is the only process visible on Windows.
        if (usesInput)
        {
            try { process.StandardInput.BaseStream.Close(); }
            catch (Exception error) when (error is IOException or InvalidOperationException) { }
        }
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException) { }
    }

    internal void Stop()
    {
        Process? process;
        lock (_sync)
        {
            process = _process;
            if (process is null) return;
            _process = null;
            Record("liberando processo residente");
        }
        Interrupt(process);
        process.Dispose();
    }

    private static bool IsAlive(Process process)
    {
        try { return !process.HasExited; }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception) { return false; }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _shutdown.Cancel();
        Stop();
    }
}
