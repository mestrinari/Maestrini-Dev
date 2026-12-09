using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services.PetAi;

public enum ProofreadStyle
{
    Conservative,
    Fluent
}

public sealed class ProofreaderStageConfig
{
    public bool Enabled { get; set; } = true;
    public bool AutoRunAfterTranscription { get; set; } = true;
    public string Model { get; set; } = string.Empty;
    public double Temperature { get; set; } = 0.1;
    public string KeepAlive { get; set; } = "10m";
    public ProofreadStyle Style { get; set; } = ProofreadStyle.Fluent;
    public string CustomSystemPrompt { get; set; } = string.Empty;
    public List<string> GlossaryHints { get; set; } =
    [
        "Maestrini Dev",
        "C#",
        ".NET",
        "WPF",
        "Ollama",
        "Whisper"
    ];
}

public sealed class PetAiPipelineConfig
{
    public string PrimaryModel { get; set; } = string.Empty;
    public string KeepAlive { get; set; } = "10m";
    public ProofreaderStageConfig Proofreader { get; set; } = new();
}

public static class PetAiPipelineConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev",
        "PetAi",
        "pipeline-config.json");

    public static PetAiPipelineConfig Load(string? path = null)
    {
        var target = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        try
        {
            if (!File.Exists(target))
                return Normalize(new PetAiPipelineConfig());

            var json = File.ReadAllText(target);
            var loaded = JsonSerializer.Deserialize<PetAiPipelineConfig>(json, JsonOptions);
            return Normalize(loaded ?? new PetAiPipelineConfig());
        }
        catch
        {
            return Normalize(new PetAiPipelineConfig());
        }
    }

    public static void Save(PetAiPipelineConfig config, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        var target = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        var dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var normalized = Normalize(config);
        var json = JsonSerializer.Serialize(normalized, JsonOptions);
        File.WriteAllText(target, json);
    }

    private static PetAiPipelineConfig Normalize(PetAiPipelineConfig config)
    {
        config.PrimaryModel = config.PrimaryModel?.Trim() ?? string.Empty;
        config.KeepAlive = string.IsNullOrWhiteSpace(config.KeepAlive) ? "10m" : config.KeepAlive.Trim();
        config.Proofreader ??= new ProofreaderStageConfig();

        var p = config.Proofreader;
        p.Model = p.Model?.Trim() ?? string.Empty;
        p.KeepAlive = string.IsNullOrWhiteSpace(p.KeepAlive) ? config.KeepAlive : p.KeepAlive.Trim();
        p.CustomSystemPrompt = p.CustomSystemPrompt?.Trim() ?? string.Empty;
        p.Temperature = double.IsFinite(p.Temperature) ? Math.Clamp(p.Temperature, 0.0, 1.0) : 0.1;
        p.GlossaryHints ??= new List<string>();
        p.GlossaryHints = p.GlossaryHints
            .Select(h => h?.Trim())
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Select(h => h!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return config;
    }
}

