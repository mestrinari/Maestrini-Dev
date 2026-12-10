using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using MaestriniDev.Services;

namespace Maestrini.Setup.Core.Engine;

public static class GracefulAppClose
{
    [SupportedOSPlatform("windows")]
    public static async Task<AppShutdownReply> RequestAsync(Process process, CancellationToken deadline)
    {
        try
        {
            if (process.HasExited) return AppShutdownReply.NoResponse;
            return await RequestAsync(token => AppShutdownPipe.RequestAsync(process.Id, token),
                process.WaitForExitAsync, deadline).ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            return AppShutdownReply.NoResponse;
        }
    }

    public static async Task<AppShutdownReply> RequestAsync(Func<CancellationToken, Task<AppShutdownReply>> requestClose,
        Func<CancellationToken, Task> waitForExit, CancellationToken deadline)
    {
        var reply = await requestClose(deadline).ConfigureAwait(false);
        if (reply != AppShutdownReply.Approved) return reply;

        try
        {
            await waitForExit(deadline).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            // The application still owns its shutdown. The caller checks whether it is running.
        }
        return reply;
    }
}
