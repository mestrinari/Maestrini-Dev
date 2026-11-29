using System.Diagnostics;

namespace MaestriniDev.Services.PetAi;

internal sealed class PetWslConfiguration(Func<string, string?>? environment = null)
{
    private readonly Func<string, string?> _environment = environment ?? Environment.GetEnvironmentVariable;

    public ProcessStartInfo Whisper(string script, string model) =>
        Create("MAESTRINI_WHISPER_PYTHON", "/home/mestrinari/AI-LAB/venvs/ia-base/bin/python", script, model);

    public ProcessStartInfo Piper(string script, string modelPath) =>
        Create("MAESTRINI_PIPER_PYTHON", "/home/mestrinari/AI-LAB/venvs/tts-piper/bin/python", script, modelPath);

    private ProcessStartInfo Create(string pythonVariable, string defaultPython, string script, string argument)
    {
        var distro = Read("MAESTRINI_WSL_DISTRO", "Ubuntu");
        var user = Read("MAESTRINI_WSL_USER", "mestrinari");
        var python = Read(pythonVariable, defaultPython);
        if (!python.StartsWith('/') || python.EndsWith('/'))
            throw new InvalidOperationException($"{pythonVariable} deve apontar para um executável com caminho absoluto no WSL.");

        var start = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var value in new[] { "-d", distro, "-u", user, "--exec", python, "-X", "utf8", "-c", script, argument })
            start.ArgumentList.Add(value);

        return start;
    }

    private string Read(string name, string fallback)
    {
        var value = _environment(name) ?? fallback;
        if (string.IsNullOrWhiteSpace(value) || value[0] == '-' || value != value.Trim() || value.Any(char.IsControl))
            throw new InvalidOperationException($"{name} contém um valor inválido.");

        return value;
    }
}
