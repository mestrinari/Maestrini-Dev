using System.ComponentModel;
using System.Diagnostics;

namespace Maestrini.Setup.Core.Engine;

public static class GracefulAppClose
{
    public static async Task RequestAsync(Process process, CancellationToken deadline)
    {
        try
        {
            await RequestAsync(process.CloseMainWindow, process.WaitForExitAsync, deadline).ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            // The process may have exited or the OS may deny the window request.
        }
    }

    public static async Task RequestAsync(Func<bool> requestClose,
        Func<CancellationToken, Task> waitForExit, CancellationToken deadline)
    {
        if (!requestClose())
            return;

        try
        {
            await waitForExit(deadline).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            // The application still owns its shutdown. The caller checks whether it is running.
        }
    }
}
