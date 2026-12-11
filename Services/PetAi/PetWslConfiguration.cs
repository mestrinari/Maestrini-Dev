using System.Diagnostics;
using System.IO;

namespace MaestriniDev.Services.PetAi;

internal sealed class PetWslConfiguration(Func<string, string?>? environment = null)
{
    private readonly Func<string, string?> _environment = environment ?? Environment.GetEnvironmentVariable;

    public ProcessStartInfo Whisper(string script, string model, string profileJson)
    {
        const string cacheVariable = "MAESTRINI_WHISPER_CACHE";
        var cache = Read(cacheVariable);
        var start = Create("MAESTRINI_WHISPER_PYTHON", "/home/mestrinari/AI-LAB/venvs/ia-base/bin/python", script,
            "--model", model, "--profile-json=" + profileJson);
        if (cache is not null)
        {
            start.ArgumentList.Add("--cache-dir");
            start.ArgumentList.Add(WslDirectory(cacheVariable, cache));
        }
        return start;
    }

    public string PiperWindowsModelsDirectory()
    {
        const string variable = "MAESTRINI_PIPER_MODELS_WINDOWS";
        var directory = Read(variable);
        if (directory is null)
            return @"D:\Laboratorio\03-Inteligencia-Artificial\Modelos\Piper";

        if (!Path.IsPathFullyQualified(directory))
            throw new InvalidOperationException($"{variable} deve apontar para uma pasta com caminho absoluto no Windows.");

        return directory;
    }

    public ProcessStartInfo Piper(string script, string region, string model)
    {
        const string variable = "MAESTRINI_PIPER_MODELS_WSL";
        var directory = WslDirectory(variable, Read(variable) ?? "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/Piper");
        var modelPath = $"{directory.TrimEnd('/')}/{region}/{model}.onnx";
        return Create("MAESTRINI_PIPER_PYTHON", "/home/mestrinari/AI-LAB/venvs/tts-piper/bin/python", script, modelPath);
    }

    private ProcessStartInfo Create(string pythonVariable, string defaultPython, string script, params string[] arguments)
    {
        var distro = Read("MAESTRINI_WSL_DISTRO") ?? "Ubuntu";
        var user = Read("MAESTRINI_WSL_USER") ?? "mestrinari";
        var python = Read(pythonVariable) ?? defaultPython;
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
        foreach (var value in new[] { "-d", distro, "-u", user, "--exec", python, "-X", "utf8", "-c", script })
            start.ArgumentList.Add(value);

        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        return start;
    }

    private string? Read(string name)
    {
        var value = _environment(name);
        if (value is not null &&
            (string.IsNullOrWhiteSpace(value) || value[0] == '-' || value != value.Trim() || value.Any(char.IsControl)))
            throw new InvalidOperationException($"{name} contém um valor inválido.");

        return value;
    }

    private static string WslDirectory(string name, string directory)
    {
        if (!directory.StartsWith('/'))
            throw new InvalidOperationException($"{name} deve apontar para uma pasta com caminho absoluto no WSL.");

        return directory;
    }
}
