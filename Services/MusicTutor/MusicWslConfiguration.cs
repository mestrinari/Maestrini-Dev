using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace MaestriniDev.Services.MusicTutor;

/// <summary>
/// Resolve e valida caminhos e variáveis de ambiente para executar o pipeline musical Python/Vamp no WSL Ubuntu.
/// </summary>
internal sealed class MusicWslConfiguration(Func<string, string?>? environment = null)
{
    private readonly Func<string, string?> _environment = environment ?? Environment.GetEnvironmentVariable;

    private const string DefaultPython = "/home/mestrinari/AI-LAB/venvs/audio-fast/bin/python";
    private const string DefaultStemsPython = "/home/mestrinari/AI-LAB/venvs/audio-stems/bin/python";
    private const string DefaultDemucsCache = "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/Audio/Demucs";
    private const string DefaultBtcRepo = "/home/mestrinari/AI-LAB/repos/BTC-ISMIR19";
    private const string DefaultBtcCheckpoint = "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/Audio/BTC/btc_model_large_voca.pt";
    private const string DefaultSonicAnnotator = "/usr/local/bin/sonic-annotator";
    private const string DefaultVampPath = "/usr/local/lib/vamp";

    public ProcessStartInfo BuildHealthStartInfo() =>
        Create("health", engines: null);

    internal ProcessStartInfo BuildPianoHealthStartInfo() =>
        BuildPianoProcessStartInfo("health", null);

    public ProcessStartInfo BuildStemsHealthStartInfo() =>
        CreateStems("health", inputWindowsPath: null, outputWindowsDir: null, model: "htdemucs_6s");

    public ProcessStartInfo BuildStemsSeparateStartInfo(string windowsInputPath, string windowsOutputDir, string model, DemucsParameters? parameters = null) =>
        CreateStems("separate", windowsInputPath, windowsOutputDir, model, parameters);

    internal ProcessStartInfo BuildStemsIdentityStartInfo(string model) =>
        CreateStems("identity", inputWindowsPath: null, outputWindowsDir: null, model);

    internal ProcessStartInfo BuildBeatWorkerStartInfo(string script) =>
        BuildPythonWorkerStartInfo(script, "MAESTRINI_BEAT_THIS_PYTHON", "/home/mestrinari/AI-LAB/venvs/audio-rhythm/bin/python");

    internal ProcessStartInfo BuildBanquetWorkerStartInfo(string script)
    {
        var start = BuildPythonWorkerStartInfo(script, "MAESTRINI_BANQUET_PYTHON",
            "/home/mestrinari/AI-LAB/venvs/audio-banquet/bin/python");
        start.ArgumentList.Add("--repo");
        start.ArgumentList.Add(WslDirectory("MAESTRINI_BANQUET_REPO",
            Read("MAESTRINI_BANQUET_REPO") ?? "/home/mestrinari/AI-LAB/repos/query-bandit"));
        start.ArgumentList.Add("--checkpoint");
        start.ArgumentList.Add(WslExecutable("MAESTRINI_BANQUET_CHECKPOINT",
            Read("MAESTRINI_BANQUET_CHECKPOINT") ??
            "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/Audio/Banquet/ev-pre-aug.ckpt"));
        return start;
    }

    private ProcessStartInfo BuildPythonWorkerStartInfo(string script, string pythonVariable, string defaultPath)
    {
        var windows = OperatingSystem.IsWindows();
        var python = Read(pythonVariable) ?? (windows ? defaultPath : "python3");
        var start = new ProcessStartInfo(windows ? "wsl.exe" : python)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        if (windows)
        {
            string[] prefix = ["-d", Read("MAESTRINI_WSL_DISTRO") ?? "Ubuntu",
                "-u", Read("MAESTRINI_WSL_USER") ?? "mestrinari",
                "--exec", WslExecutable(pythonVariable, python)];
            foreach (var argument in prefix)
                start.ArgumentList.Add(argument);
        }

        start.ArgumentList.Add("-X");
        start.ArgumentList.Add("utf8");
        start.ArgumentList.Add(windows ? ConvertWindowsPathToWsl(script) : script);
        return start;
    }

    public ProcessStartInfo BuildAnalysisStartInfo(MusicAnalysisOptions options)
    {
        if (options.Mode == MusicAnalysisMode.PianoTranscribe)
            return BuildPianoProcessStartInfo("transcribe", options.Piano);

        var mode = options.Mode switch
        {
            MusicAnalysisMode.Tuner => "tuner",
            MusicAnalysisMode.Chords => "chords",
            MusicAnalysisMode.Transcribe => "transcribe",
            _ => "full"
        };
        return Create(mode, options.Engines, options.HasCustomMusicConfig ? MusicAiParameterProfile.BuildMusicConfigJson(options) : null);
    }

    private ProcessStartInfo Create(string mode, IReadOnlyList<string>? engines, string? configJson = null)
    {
        var distro = Read("MAESTRINI_WSL_DISTRO") ?? "Ubuntu";
        var user = Read("MAESTRINI_WSL_USER") ?? "mestrinari";
        var python = WslExecutable("MAESTRINI_AUDIO_FAST_PYTHON", Read("MAESTRINI_AUDIO_FAST_PYTHON") ?? DefaultPython);
        var scriptPath = ResolveScriptWslPath();
        var btcRepo = WslDirectory("MAESTRINI_BTC_REPO_WSL", Read("MAESTRINI_BTC_REPO_WSL") ?? DefaultBtcRepo);
        var btcCheckpoint = WslExecutable("MAESTRINI_BTC_CHECKPOINT_WSL", Read("MAESTRINI_BTC_CHECKPOINT_WSL") ?? DefaultBtcCheckpoint);
        var sonicAnnotator = WslExecutable("MAESTRINI_SONIC_ANNOTATOR_BIN", Read("MAESTRINI_SONIC_ANNOTATOR_BIN") ?? DefaultSonicAnnotator);
        var vampPath = WslDirectory("MAESTRINI_VAMP_PATH", Read("MAESTRINI_VAMP_PATH") ?? DefaultVampPath);

        var start = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        string[] prefix = ["-d", distro, "-u", user, "--exec", python, "-X", "utf8", scriptPath, "--mode", mode];
        foreach (var item in prefix)
            start.ArgumentList.Add(item);

        if (engines is { Count: > 0 })
        {
            start.ArgumentList.Add("--engines");
            start.ArgumentList.Add(string.Join(",", engines));
        }

        string[] tail =
        [
            "--btc-repo", btcRepo,
            "--btc-checkpoint", btcCheckpoint,
            "--sonic-annotator", sonicAnnotator,
            "--vamp-path", vampPath
        ];
        foreach (var item in tail)
            start.ArgumentList.Add(item);

        if (!string.IsNullOrEmpty(configJson))
        {
            start.ArgumentList.Add("--config-json");
            start.ArgumentList.Add(configJson);
        }

        return start;
    }

    private ProcessStartInfo BuildPianoStartInfo() =>
        BuildPianoProcessStartInfo("transcribe", null);

    private ProcessStartInfo BuildPianoProcessStartInfo(string mode, PianoParameters? piano)
    {
        const string pythonVariable = "MAESTRINI_PIANO_PYTHON";
        const string checkpointVariable = "MAESTRINI_PIANO_CHECKPOINT_WSL";
        var distro = Read("MAESTRINI_WSL_DISTRO") ?? "Ubuntu";
        var user = Read("MAESTRINI_WSL_USER") ?? "mestrinari";
        var python = WslExecutable(pythonVariable,
            Read(pythonVariable) ?? Read("MAESTRINI_AUDIO_FAST_PYTHON") ?? DefaultPython);
        var start = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        string[] args = ["-d", distro, "-u", user, "--exec", python, "-X", "utf8",
            ResolvePianoWslPath(), "--mode", mode, "--device", "cpu"];
        foreach (var arg in args) start.ArgumentList.Add(arg);

        if (Read(checkpointVariable) is { } checkpoint)
        {
            start.ArgumentList.Add("--checkpoint");
            start.ArgumentList.Add(WslExecutable(checkpointVariable, checkpoint));
        }

        if (mode == "transcribe" && piano is { IsDefault: false })
        {
            start.ArgumentList.Add("--config-json");
            start.ArgumentList.Add(piano.ToCanonicalJson());
        }

        return start;
    }

    internal Dictionary<string, string> DescribeAnalysisCacheParameters(MusicAnalysisOptions options)
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["distro"] = Read("MAESTRINI_WSL_DISTRO") ?? "Ubuntu",
            ["mode"] = options.Mode.ToString(),
            ["engines"] = options.Engines is { Count: > 0 } ? string.Join(",", options.Engines) : ""
        };
        if (options.Mode == MusicAnalysisMode.PianoTranscribe)
        {
            parameters["python"] = Read("MAESTRINI_PIANO_PYTHON") ?? Read("MAESTRINI_AUDIO_FAST_PYTHON") ?? DefaultPython;
            parameters["checkpoint"] = Read("MAESTRINI_PIANO_CHECKPOINT_WSL") ?? "";
            if (options.HasCustomPianoConfig)
                parameters["config"] = options.Piano!.ToCanonicalJson();
        }
        else
        {
            parameters["python"] = Read("MAESTRINI_AUDIO_FAST_PYTHON") ?? DefaultPython;
            parameters["btc_checkpoint"] = Read("MAESTRINI_BTC_CHECKPOINT_WSL") ?? DefaultBtcCheckpoint;
            if (options.HasCustomMusicConfig)
                parameters["config"] = MusicAiParameterProfile.BuildMusicConfigJson(options);
        }
        return parameters;
    }

    internal Dictionary<string, string> DescribeStemsCacheParameters(string model, string outputWindowsDir, DemucsParameters? parameters = null)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["user"] = Read("MAESTRINI_WSL_USER") ?? "mestrinari",
            ["script_override"] = Read("MAESTRINI_STEMS_SCRIPT_WSL") ?? "",
            ["distro"] = Read("MAESTRINI_WSL_DISTRO") ?? "Ubuntu",
            ["python"] = Read("MAESTRINI_STEMS_PYTHON") ?? DefaultStemsPython,
            ["cache_dir"] = Read("MAESTRINI_DEMUCS_CACHE_WSL") ?? DefaultDemucsCache,
            ["model"] = model,
            ["output_dir"] = Path.GetFullPath(outputWindowsDir)
        };
        if (parameters is { IsDefault: false })
            dict["config"] = parameters.ToCanonicalJson();
        return dict;
    }

    internal string ResolveScriptWslPath() =>
        ResolveBundledScript("MAESTRINI_MUSIC_ANALYZER_SCRIPT_WSL", "analyze_music.py");
    internal string ResolvePianoWslPath() =>
        ResolveBundledScript("MAESTRINI_MUSIC_ANALYZER_Piano_WSL", "analyze_piano.py");
    internal string ResolveStemsScriptWslPath() =>
        ResolveBundledScript("MAESTRINI_STEMS_SCRIPT_WSL", "separate_stems.py");

    private string ResolveBundledScript(string envVar, string fileName)
    {
        var overridePath = Read(envVar);
        if (overridePath is not null)
            return WslExecutable(envVar, overridePath);

        var windowsScript = Path.Combine(AppContext.BaseDirectory, "Tools", "MusicAudio", fileName);
        if (!File.Exists(windowsScript))
            throw new FileNotFoundException(
                $"Script Tools\\MusicAudio\\{fileName} não encontrado junto ao executável.", windowsScript);

        return ConvertWindowsPathToWsl(windowsScript);
    }

    private ProcessStartInfo CreateStems(string mode, string? inputWindowsPath, string? outputWindowsDir, string model, DemucsParameters? parameters = null)
    {
        var distro = Read("MAESTRINI_WSL_DISTRO") ?? "Ubuntu";
        var user = Read("MAESTRINI_WSL_USER") ?? "mestrinari";
        var python = WslExecutable("MAESTRINI_STEMS_PYTHON", Read("MAESTRINI_STEMS_PYTHON") ?? DefaultStemsPython);
        var scriptPath = ResolveStemsScriptWslPath();
        var cacheDir = WslDirectory("MAESTRINI_DEMUCS_CACHE_WSL", Read("MAESTRINI_DEMUCS_CACHE_WSL") ?? DefaultDemucsCache);

        var start = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        string[] args =
        [
            "-d", distro, "-u", user, "--exec", python, "-X", "utf8", scriptPath,
            "--mode", mode, "--model", model, "--cache-dir", cacheDir
        ];
        foreach (var item in args)
            start.ArgumentList.Add(item);

        if (inputWindowsPath is not null && outputWindowsDir is not null)
        {
            start.ArgumentList.Add("--input");
            start.ArgumentList.Add(ConvertWindowsPathToWsl(inputWindowsPath));
            start.ArgumentList.Add("--output-dir");
            start.ArgumentList.Add(ConvertWindowsPathToWsl(outputWindowsDir));
        }

        if (mode == "separate" && parameters is { IsDefault: false })
        {
            start.ArgumentList.Add("--config-json");
            start.ArgumentList.Add(parameters.ToCanonicalJson());
        }

        return start;
    }

    internal static string ConvertWslPathToWindows(string wslPath)
    {
        if (wslPath.StartsWith("/mnt/", StringComparison.Ordinal) &&
            wslPath.Length >= 7 &&
            char.IsLetter(wslPath[5]) &&
            wslPath[6] == '/')
        {
            var drive = char.ToUpperInvariant(wslPath[5]);
            var rest = wslPath[7..].Replace('/', '\\');
            return $"{drive}:\\{rest}";
        }

        return wslPath;
    }

    internal static string ConvertWindowsPathToWsl(string windowsPath)
    {
        var full = OperatingSystem.IsWindows() ? Path.GetFullPath(windowsPath) : windowsPath;
        if (full.Length < 3 || !char.IsAsciiLetter(full[0]) || full[1] != ':' || (full[2] != '\\' && full[2] != '/'))
            throw new InvalidOperationException($"Caminho Windows inválido para conversão WSL: {windowsPath}");

        var drive = char.ToLowerInvariant(full[0]);
        var rest = full[2..].Replace('\\', '/');
        return $"/mnt/{drive}{rest}";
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

    private static string WslExecutable(string name, string path)
    {
        if (!path.StartsWith('/') || path.EndsWith('/'))
            throw new InvalidOperationException($"{name} deve apontar para um arquivo com caminho absoluto no WSL.");

        return path;
    }
}

