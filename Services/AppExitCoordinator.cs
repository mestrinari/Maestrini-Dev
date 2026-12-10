using System;
using System.Threading;
using System.Threading.Tasks;

namespace MaestriniDev.Services;

internal sealed class AppExitCoordinator(Func<Task<bool>> prepareExit, Action completeExit)
{
    private int _inProgress;
    internal bool IsInProgress => Volatile.Read(ref _inProgress) != 0;

    internal async Task RequestAsync(Func<AppShutdownReply, Task>? respond = null)
    {
        if (Interlocked.Exchange(ref _inProgress, 1) != 0)
        {
            if (respond is not null) await respond(AppShutdownReply.InProgress);
            return;
        }

        var approved = false;
        try
        {
            approved = await prepareExit();
            if (respond is not null)
                await respond(approved ? AppShutdownReply.Approved : AppShutdownReply.Declined);
        }
        finally
        {
            try { if (approved) completeExit(); }
            finally { Volatile.Write(ref _inProgress, 0); }
        }
    }
}
