using System.Diagnostics;

namespace MaestriniDev.Services.PetAi;

internal static class WslPythonProcess
{
    internal static ProcessStartInfo Create(string distro, string user, string python, params string[] arguments)
    {
        var start = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var value in new[] { "-d", distro, "-u", user, "--exec", python, "-X", "utf8" })
            start.ArgumentList.Add(value);
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        return start;
    }
}
