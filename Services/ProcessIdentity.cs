using System.ComponentModel;
using System.Diagnostics;

namespace MaestriniDev.Services;

internal static class ProcessIdentity
{
    public static bool IsRunning(int pid, long started)
    {
        Process owner;
        try { owner = Process.GetProcessById(pid); }
        catch (ArgumentException) { return false; } // The PID no longer exists.

        using (owner)
            return MatchesRunningOwner(started, () => owner.HasExited, () => owner.StartTime.ToUniversalTime().Ticks);
    }

    internal static bool MatchesRunningOwner(long expectedStart, Func<bool> hasExited, Func<long> readStart)
    {
        if (hasExited()) return false;

        long actualStart;
        try { actualStart = readStart(); }
        catch (Exception error) when ((error is InvalidOperationException or Win32Exception) && hasExited())
        {
            // The process may exit after the first liveness check.
            return false;
        }
        return actualStart == expectedStart && !hasExited();
    }
}
