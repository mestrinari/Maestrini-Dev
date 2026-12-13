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
        var relative = PiperRelease.IsVersioned(model) ? $"{PiperRelease.DirectoryName}/{model}/voice.onnx" : $"{model}.onnx";
        var modelPath = $"{directory.TrimEnd('/')}/{region}/{relative}";
        return Create("MAESTRINI_PIPER_PYTHON", "/home/mestrinari/AI-LAB/venvs/tts-piper/bin/python", script, modelPath);
    }

    public string FishWindowsReferencesDirectory()
    {
        const string variable = "MAESTRINI_FISH_REFERENCES_WINDOWS";
        var directory = Read(variable) ?? @"D:\Laboratorio\03-Inteligencia-Artificial\Modelos\FishSpeech\Referencias";
        if (!Path.IsPathFullyQualified(directory))
            throw new InvalidOperationException($"{variable} deve apontar para uma pasta com caminho absoluto no Windows.");
        return directory;
    }

    public ProcessStartInfo Fish(string script, string voice) =>
        Create("MAESTRINI_FISH_PYTHON", "/home/mestrinari/AI-LAB/venvs/fish-speech-local/bin/python", script,
            FishDirectory("MAESTRINI_FISH_SOURCE_WSL", "/home/mestrinari/AI-LAB/repos/fish-speech-v1.5.1"),
            FishDirectory("MAESTRINI_FISH_CHECKPOINT_WSL", "/home/mestrinari/AI-LAB/experimentos/panda-fish-local/checkpoints/fish-speech-1.5"),
            FishDirectory("MAESTRINI_FISH_REFERENCES_WSL", "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/FishSpeech/Referencias"),
            voice);

    public ProcessStartInfo FishS2(string script, string voice, bool gpuCodec = false)
    {
        const string cpuPython = "MAESTRINI_FISH_S2_PYTHON";
        const string gpuPython = "MAESTRINI_FISH_S2_GPU_PYTHON";
        var pythonVariable = gpuCodec && Read(gpuPython) is not null ? gpuPython : cpuPython;
        var start = Create(pythonVariable, "/home/mestrinari/AI-LAB/venvs/fish-speech-s2/bin/python", script,
            FishDirectory("MAESTRINI_FISH_S2_SOURCE_WSL", "/home/mestrinari/AI-LAB/repos/fish-speech-v2"),
            FishDirectory("MAESTRINI_FISH_S2_CHECKPOINT_WSL", "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/FishSpeech/checkpoints/s2-pro"),
            FishDirectory("MAESTRINI_FISH_REFERENCES_WSL", "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/FishSpeech/Referencias"),
            voice, "s2");
        if (gpuCodec)
            start.ArgumentList.Add("--gpu-codec");
        return start;
    }

    private string FishDirectory(string variable, string fallback) => WslDirectory(variable, Read(variable) ?? fallback);

    public ProcessStartInfo Monitoring(string script) =>
        Create("MAESTRINI_WHISPER_PYTHON", "/home/mestrinari/AI-LAB/venvs/ia-base/bin/python", script);

    private ProcessStartInfo Create(string pythonVariable, string defaultPython, string script, params string[] arguments)
    {
        var distro = Read("MAESTRINI_WSL_DISTRO") ?? "Ubuntu";
        var user = Read("MAESTRINI_WSL_USER") ?? "mestrinari";
        var python = Read(pythonVariable) ?? defaultPython;
        if (!python.StartsWith('/') || python.EndsWith('/'))
            throw new InvalidOperationException($"{pythonVariable} deve apontar para um executável com caminho absoluto no WSL.");

        return WslPythonProcess.Create(distro, user, python, ["-c", script, .. arguments]);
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
