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
    private const string DefaultBtcRepo = "/home/mestrinari/AI-LAB/repos/BTC-ISMIR19";
    private const string DefaultBtcCheckpoint = "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/Audio/BTC/btc_model_large_voca.pt";
    private const string DefaultSonicAnnotator = "/usr/local/bin/sonic-annotator";
    private const string DefaultVampPath = "/usr/local/lib/vamp";

    public ProcessStartInfo BuildHealthStartInfo() =>
        Create("health", engines: null);

    public ProcessStartInfo BuildAnalysisStartInfo(MusicAnalysisOptions options)
    {
        var mode = options.Mode switch
        {
            MusicAnalysisMode.Tuner => "tuner",
            MusicAnalysisMode.Chords => "chords",
            MusicAnalysisMode.Transcribe => "transcribe",
            _ => "full"
        };
        return Create(mode, options.Engines);
    }

    private ProcessStartInfo Create(string mode, IReadOnlyList<string>? engines)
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

        return start;
    }

    internal string ResolveScriptWslPath()
    {
        var overridePath = Read("MAESTRINI_MUSIC_ANALYZER_SCRIPT_WSL");
        if (overridePath is not null)
            return WslExecutable("MAESTRINI_MUSIC_ANALYZER_SCRIPT_WSL", overridePath);

        var windowsScript = Path.Combine(AppContext.BaseDirectory, "Tools", "MusicAudio", "analyze_music.py");
        if (!File.Exists(windowsScript))
            throw new FileNotFoundException(
                "Script Tools\\MusicAudio\\analyze_music.py não encontrado junto ao executável.", windowsScript);

        return ConvertWindowsPathToWsl(windowsScript);
    }

    internal static string ConvertWindowsPathToWsl(string windowsPath)
    {
        var full = Path.GetFullPath(windowsPath);
        if (full.Length < 3 || full[1] != ':' || (full[2] != '\\' && full[2] != '/'))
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

