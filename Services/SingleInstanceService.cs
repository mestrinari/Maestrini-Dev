using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MaestriniDev.Services;

public sealed class SingleInstanceService : IDisposable
{
    private const int MaxPayloadBytes = 64 * 1024;

    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private CancellationTokenSource? _cts;
    private Task? _listenTask;
    private bool _disposed;

    public bool IsPrimary { get; }

    public SingleInstanceService() : this("MaestriniDev") { }

    internal SingleInstanceService(string channel)
    {
        _mutex = new Mutex(initiallyOwned: true, name: $@"Local\{channel}.SingleInstance", out var createdNew);
        IsPrimary = createdNew;
        _pipeName = BuildPipeName(channel);
    }

    public bool TryForwardToPrimary(string[] args, string workingDirectory)
    {
        var payload = new ActivationPayload(args ?? Array.Empty<string>(), workingDirectory ?? string.Empty, DateTime.UtcNow);
        var json = JsonSerializer.Serialize(payload);

        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
                client.Connect(1500);

                using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                using var reader = new StreamReader(client, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);

                writer.WriteLine(json);
                var ack = reader.ReadLine();
                return string.Equals(ack, "OK", StringComparison.Ordinal);
            }
            catch (TimeoutException)
            {
            }
            catch (IOException)
            {
            }

            if (attempt < 3)
                Thread.Sleep(150);
        }

        return false;
    }

    public void StartListening(Action<string[], string> onActivated)
    {
        if (!IsPrimary || _listenTask != null)
            return;

        ArgumentNullException.ThrowIfNull(onActivated);
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _listenTask = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        _pipeName,
                        PipeDirection.InOut,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                    await server.WaitForConnectionAsync(token).ConfigureAwait(false);

                    using var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                    using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

                    var line = await reader.ReadLineAsync(token).ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(line) || Encoding.UTF8.GetByteCount(line) > MaxPayloadBytes)
                    {
                        await writer.WriteLineAsync("ERR").ConfigureAwait(false);
                        continue;
                    }

                    await writer.WriteLineAsync("OK").ConfigureAwait(false);

                    var payload = JsonSerializer.Deserialize<ActivationPayload>(line);
                    if (payload != null)
                    {
                        try
                        {
                            onActivated(payload.Args ?? Array.Empty<string>(), payload.WorkingDirectory ?? string.Empty);
                        }
                        catch
                        {
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    if (token.IsCancellationRequested)
                        break;
                    await Task.Delay(100, token).ConfigureAwait(false);
                }
            }
        }, token);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
        catch
        {
        }

        if (IsPrimary)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch
            {
            }
        }

        _mutex.Dispose();
    }

    private static string BuildPipeName(string channel)
    {
        var rawUser = Environment.UserName;
        var sb = new StringBuilder(rawUser.Length);
        foreach (var ch in rawUser)
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
        return $"{channel}.ActivationPipe.{sb}";
    }

    private sealed record ActivationPayload(string[] Args, string WorkingDirectory, DateTime TimestampUtc);
}

