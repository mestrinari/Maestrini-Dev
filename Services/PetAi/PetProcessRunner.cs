using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace MaestriniDev.Services.PetAi;

internal sealed class PetProcessExitException(string provider, int exitCode)
    : InvalidOperationException($"{provider} encerrou com código {exitCode}.")
{
    public int ExitCode { get; } = exitCode;
}

internal static class PetProcessRunner
{
    private const int MaximumErrorBytes = 64 * 1024;

    public static async Task RunAsync(ProcessStartInfo start, Stream input, Stream output,
        int maximumOutputBytes, string provider, TimeSpan timeout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        using var process = StartProcess(start, provider);
        using var stopOnCancellation = deadline.Token.Register(() => TryKill(process));
        try
        {
            var write = WriteInputAsync(process.StandardInput.BaseStream, input, deadline.Token);
            var read = DrainAsync(process.StandardOutput.BaseStream, output, maximumOutputBytes, provider, deadline);
            var errors = DrainAsync(process.StandardError.BaseStream, Stream.Null, MaximumErrorBytes, provider, deadline);
            var exit = process.WaitForExitAsync(deadline.Token);
            await Task.WhenAll(write, read, errors, exit).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();

            if (process.ExitCode != 0)
                throw new PetProcessExitException(provider, process.ExitCode);
            if (await write.ConfigureAwait(false) is { } pipeError)
                throw new IOException($"Não foi possível enviar os dados completos a {provider}.", pipeError);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"{provider} excedeu o tempo limite.");
        }
        finally
        {
            await StopProcessAsync(process).ConfigureAwait(false);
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

    private static async Task<IOException?> WriteInputAsync(Stream pipe, Stream input, CancellationToken cancellationToken)
    {
        try
        {
            using (pipe)
                await input.CopyToAsync(pipe, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (IOException error)
        {
            return error;
        }
    }

    private static async Task DrainAsync(Stream pipe, Stream destination, int maximumBytes, string provider,
        CancellationTokenSource deadline)
    {
        var buffer = new byte[8192];
        var remaining = maximumBytes;
        try
        {
            while (true)
            {
                int read = await pipe.ReadAsync(buffer.AsMemory(), deadline.Token).ConfigureAwait(false);
                if (read == 0)
                    return;
                if (read > remaining)
                    throw new InvalidDataException($"{provider} excedeu o limite de saída.");

                remaining -= read;
                await destination.WriteAsync(buffer.AsMemory(0, read), deadline.Token).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            deadline.Cancel();
            throw;
        }
    }

    private static async Task StopProcessAsync(Process process)
    {
        TryKill(process);
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or TimeoutException)
        {
            Debug.WriteLine($"Encerramento do processo local: {error.GetType().Name}");
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            Debug.WriteLine($"Encerramento do processo local: {error.GetType().Name}");
        }
    }
}
