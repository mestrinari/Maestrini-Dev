using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace MaestriniDev.Services.PetAi;

internal static class OllamaRuntimeService
{
    private static readonly SemaphoreSlim StartupLock = new(1, 1);
    private static readonly HttpClient ProbeClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false
    }) { Timeout = TimeSpan.FromMilliseconds(1200) };

    public static async Task<bool> EnsureRunningAsync(int port = 11434, CancellationToken cancellationToken = default)
    {
        if (await IsHealthyAsync(port, cancellationToken).ConfigureAwait(false))
            return true;

        await StartupLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (await IsHealthyAsync(port, cancellationToken).ConfigureAwait(false))
                return true;

            var exe = ResolveOllamaExecutable();
            if (string.IsNullOrWhiteSpace(exe))
                return false;

            var startInfo = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = "serve",
                UseShellExecute = false,
                CreateNoWindow = true
            };

            if (port != 11434)
                startInfo.Environment["OLLAMA_HOST"] = $"127.0.0.1:{port}";

            try
            {
                using var started = Process.Start(startInfo);
            }
            catch
            {
                return false;
            }

            for (var attempt = 0; attempt < 40; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
                if (await IsHealthyAsync(port, cancellationToken).ConfigureAwait(false))
                    return true;
            }

            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
        finally
        {
            StartupLock.Release();
        }
    }

    private static async Task<bool> IsHealthyAsync(int port, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await ProbeClient.GetAsync($"http://127.0.0.1:{port}/api/tags", cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private static string? ResolveOllamaExecutable()
    {
        var env = Environment.GetEnvironmentVariable("MAESTRINI_OLLAMA_EXE");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
            return env;

        var localAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Ollama", "ollama.exe");
        if (File.Exists(localAppData))
            return localAppData;

        var programFiles = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Ollama", "ollama.exe");
        if (File.Exists(programFiles))
            return programFiles;

        return "ollama.exe";
    }
}

