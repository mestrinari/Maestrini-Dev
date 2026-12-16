using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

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

public sealed class TriggerFormatRule
{
    public string Name { get; set; } = string.Empty;
    public string TargetMode { get; set; } = "Ticket";
    public string TriggerPhrase { get; set; } = string.Empty;
    public string OutputTemplate { get; set; } = string.Empty;
    public override string ToString() => $"{Name}  [{TriggerPhrase}]";
}

public sealed class VoiceInlineFormatRule
{
    public string Triggers { get; set; } = string.Empty;
    public string OutputFormat { get; set; } = string.Empty;
}

public enum FishAudioListIntensity
{
    Off,
    Subtle,
    Moderate,
    Intense,
    Explosive
}

public sealed class FishAudioConfig
{
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "s3-pro-free";
    public string ReferenceId { get; set; } = "d2c7aa12dde0499eb62cef1d43eb227c";
    public string Format { get; set; } = "mp3";
    public string SaveDirectory { get; set; } = string.Empty;
    public bool EnablePromptFormatting { get; set; } = true;
    public FishAudioListIntensity ListIntensity { get; set; } = FishAudioListIntensity.Moderate;
    public string CustomListTags { get; set; } = string.Empty;
    public bool NormalizeLoudness { get; set; } = false;
}

public sealed class DefaultVoiceConfig
{
    public string Engine { get; set; } = string.Empty;
    public string Region { get; set; } = "Brasil";
    public string VoiceId { get; set; } = string.Empty;
}

public sealed class PetAiPipelineConfig
{
    internal (string Path, string? Version)? FileSnapshot { get; set; }

    public string PrimaryModel { get; set; } = string.Empty;
    public string KeepAlive { get; set; } = "10m";
    public ProofreaderStageConfig Proofreader { get; set; } = new();
    public FishAudioConfig FishAudio { get; set; } = new();
    public DefaultVoiceConfig DefaultVoice { get; set; } = new();
    public bool AllowKnowledgeFallback { get; set; } = true;
    public bool EnableInlineFormattingRules { get; set; } = true;
    public List<VoiceInlineFormatRule> InlineFormatRules { get; set; } = CreateDefaultInlineRules();
    public List<TriggerFormatRule> FormatRules { get; set; } = CreateDefaultFormatRules();

    public static List<TriggerFormatRule> CreateDefaultFormatRules() =>
    [
        new TriggerFormatRule
        {
            Name = "Lista de Tarefas",
            TargetMode = "Task",
            TriggerPhrase = "Panda, tarefa | Panda, nova tarefa | Panda, lista de tarefas",
            OutputTemplate = """
                # {titulo}

                1. [ ] {passo_1}
                2. [ ] {passo_2}
                3. [ ] {passo_3}

                **Observações:** {observacoes}
                """
        },
        new TriggerFormatRule
        {
            Name = "Chamado / Prompt",
            TargetMode = "Ticket",
            TriggerPhrase = "Panda, chamado | Panda, abre chamado | Panda, monta chamado",
            OutputTemplate = """
                # {titulo}

                **Sistema / Módulo:** {sistema_modulo}
                **Urgência:** {urgencia}

                ## Problema / Objetivo
                {problema_objetivo}

                ## Comportamento Esperado
                {comportamento_esperado}

                ## Passos / Detalhes
                {passos_reproducao}
                """
        },
        new TriggerFormatRule
        {
            Name = "Anotação Rápida",
            TargetMode = "FreeText",
            TriggerPhrase = "Panda, anota aí | Panda, anota isso | Panda, anota | Panda, anotar | Panda, texto",
            OutputTemplate = """
                # {titulo}

                {paragrafo_1}

                {paragrafo_2}

                {paragrafo_3}
                """
        }
    ];

    public static List<VoiceInlineFormatRule> CreateDefaultInlineRules() =>
    [
        new VoiceInlineFormatRule { Triggers = "passo {n} | {n} passo", OutputFormat = "{n}. [ ] {texto}" },
        new VoiceInlineFormatRule { Triggers = "item | tópico | topico", OutputFormat = "- {texto}" },
        new VoiceInlineFormatRule { Triggers = "título | titulo | seção | secao", OutputFormat = "## {texto}" },
        new VoiceInlineFormatRule { Triggers = "observação | observacao | nota | atenção | atencao", OutputFormat = "> **Observação:** {texto}" }
    ];
}

public sealed class PetAiConfigurationException(string message, Exception? inner = null) : IOException(message, inner);

public static class PetAiPipelineConfigStore
{
    private const int CurrentSchemaVersion = 1;
    private const string ProtectedKeyProperty = "FishApiKeyProtected";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        AllowDuplicateProperties = false
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev",
        "PetAi",
        "pipeline-config.json");

    public static PetAiPipelineConfig Load(string? path = null)
    {
        var target = ResolvePath(path);
        (byte[] Bytes, string Version) file;
        try
        {
            file = NoteFileStore.Read(target);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return new PetAiPipelineConfig { FileSnapshot = (target, null) };
        }
        catch (UnauthorizedAccessException error)
        {
            throw new PetAiConfigurationException("Acesso negado ao ler a configuração do Panda AI.", error);
        }
        catch (IOException error)
        {
            throw new PetAiConfigurationException("Não foi possível ler a configuração do Panda AI.", error);
        }

        try
        {
            using var input = new MemoryStream(file.Bytes, writable: false);
            using var reader = new StreamReader(input, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            using var document = JsonDocument.Parse(reader.ReadToEnd(), new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new JsonException();
            var versioned = root.TryGetProperty("SchemaVersion", out var version);
            if (versioned && (version.ValueKind != JsonValueKind.Number ||
                              !version.TryGetInt32(out var number) || number != CurrentSchemaVersion))
                throw new PetAiConfigurationException("Versão da configuração do Panda AI incompatível. Use uma versão do aplicativo que possa migrá-la.");

            var loaded = root.Deserialize<PetAiPipelineConfig>(JsonOptions) ?? throw new JsonException();
            if (versioned)
            {
                if (!string.IsNullOrWhiteSpace(loaded.FishAudio?.ApiKey))
                    throw new PetAiConfigurationException("A configuração atual requer uma chave Fish Audio protegida.");
                if (root.TryGetProperty(ProtectedKeyProperty, out var protectedKey))
                {
                    if (protectedKey.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(protectedKey.GetString()))
                        throw new JsonException();
                    loaded.FishAudio ??= new FishAudioConfig();
                    loaded.FishAudio.ApiKey = UnprotectKey(protectedKey.GetBytesFromBase64());
                }
            }
            Validate(loaded);
            loaded.FileSnapshot = (target, file.Version);
            return Normalize(loaded);
        }
        catch (Exception error) when (error is JsonException or DecoderFallbackException or FormatException)
        {
            throw new PetAiConfigurationException("A configuração do Panda AI está corrompida. Restaure uma cópia válida ou mova o arquivo antes de criar outra.", error);
        }
    }

    public static void Save(PetAiPipelineConfig config, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        var target = ResolvePath(path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var expectedVersion = config.FileSnapshot is { } snapshot && string.Equals(snapshot.Path, target, comparison)
            ? snapshot.Version
            : Load(target).FileSnapshot?.Version;

        var normalized = Normalize(config);
        Validate(normalized);
        var json = JsonSerializer.SerializeToNode(normalized, JsonOptions)!.AsObject();
        json[nameof(PetAiPipelineConfig.FishAudio)]!.AsObject().Remove(nameof(FishAudioConfig.ApiKey));
        json["SchemaVersion"] = CurrentSchemaVersion;
        if (normalized.FishAudio.ApiKey.Length > 0)
            json[ProtectedKeyProperty] = Convert.ToBase64String(ProtectKey(normalized.FishAudio.ApiKey));

        try
        {
            var store = new NoteFileStore(Path.GetDirectoryName(target), "pet-ai-config-write");
            var version = store.Save(target, expectedVersion, stream => JsonSerializer.Serialize(stream, json, JsonOptions));
            config.FileSnapshot = (target, version);
        }
        catch (NoteFileConflictException error)
        {
            throw new PetAiConfigurationException("A configuração do Panda AI mudou desde a abertura. Reabra a configuração antes de salvar.", error);
        }
        catch (UnauthorizedAccessException error)
        {
            throw new PetAiConfigurationException("Acesso negado ao salvar a configuração do Panda AI.", error);
        }
        catch (IOException error)
        {
            throw new PetAiConfigurationException("Não foi possível salvar a configuração do Panda AI. Tente novamente.", error);
        }
    }

    private static string ResolvePath(string? path) =>
        Path.GetFullPath(string.IsNullOrWhiteSpace(path) ? DefaultPath : path);

    private static void Validate(PetAiPipelineConfig config)
    {
        if (config.Proofreader is { } proofreader &&
            (!double.IsFinite(proofreader.Temperature) || proofreader.Temperature is < 0 or > 1))
            throw new PetAiConfigurationException("A temperatura do revisor deve estar entre 0 e 1.");
        if (config.Proofreader is { } stage && !Enum.IsDefined(stage.Style))
            throw new PetAiConfigurationException("Estilo de revisão inválido na configuração do Panda AI.");
    }

    private static byte[] ProtectKey(string key)
    {
        if (!OperatingSystem.IsWindows())
            throw new PetAiConfigurationException("A proteção da chave Fish Audio requer o Windows.");
        var bytes = Encoding.UTF8.GetBytes(key);
        try { return ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser); }
        catch (CryptographicException error)
        {
            throw new PetAiConfigurationException("Não foi possível proteger a chave Fish Audio nesta conta do Windows.", error);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static string UnprotectKey(byte[] ciphertext)
    {
        if (!OperatingSystem.IsWindows())
            throw new PetAiConfigurationException("A leitura da chave Fish Audio protegida requer o Windows.");
        byte[] bytes;
        try { bytes = ProtectedData.Unprotect(ciphertext, null, DataProtectionScope.CurrentUser); }
        catch (CryptographicException error)
        {
            throw new PetAiConfigurationException("Não foi possível abrir a chave Fish Audio protegida nesta conta do Windows.", error);
        }
        try { return Encoding.UTF8.GetString(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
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

        config.FormatRules ??= PetAiPipelineConfig.CreateDefaultFormatRules();
        config.FormatRules = config.FormatRules
            .Where(r => r != null && !string.IsNullOrWhiteSpace(r.TriggerPhrase))
            .Select(r => new TriggerFormatRule
            {
                Name = string.IsNullOrWhiteSpace(r.Name) ? "Regra personalizada" : r.Name.Trim(),
                TargetMode = r.TargetMode is "Task" or "FreeText" or "Ticket" ? r.TargetMode : "Ticket",
                TriggerPhrase = r.TriggerPhrase.Trim(),
                OutputTemplate = r.OutputTemplate?.Trim() ?? string.Empty
            })
            .ToList();

        config.InlineFormatRules ??= PetAiPipelineConfig.CreateDefaultInlineRules();
        config.InlineFormatRules = config.InlineFormatRules
            .Where(r => r != null && !string.IsNullOrWhiteSpace(r.Triggers) && !string.IsNullOrWhiteSpace(r.OutputFormat))
            .Select(r => new VoiceInlineFormatRule
            {
                Triggers = r.Triggers.Trim(),
                OutputFormat = r.OutputFormat.Trim()
            })
            .ToList();

        config.FishAudio ??= new FishAudioConfig();
        config.FishAudio.ApiKey = config.FishAudio.ApiKey?.Trim() ?? string.Empty;
        config.FishAudio.Model = string.IsNullOrWhiteSpace(config.FishAudio.Model) ? "s3-pro-free" : config.FishAudio.Model.Trim();
        config.FishAudio.ReferenceId = string.IsNullOrWhiteSpace(config.FishAudio.ReferenceId)
            ? "d2c7aa12dde0499eb62cef1d43eb227c"
            : config.FishAudio.ReferenceId.Trim();
        config.FishAudio.Format = string.IsNullOrWhiteSpace(config.FishAudio.Format)
            ? "mp3"
            : config.FishAudio.Format.Trim().TrimStart('.').ToLowerInvariant();
        config.FishAudio.SaveDirectory = config.FishAudio.SaveDirectory?.Trim() ?? string.Empty;
        config.FishAudio.CustomListTags = config.FishAudio.CustomListTags?.Trim() ?? string.Empty;
        if (!Enum.IsDefined(config.FishAudio.ListIntensity))
            config.FishAudio.ListIntensity = FishAudioListIntensity.Moderate;

        config.DefaultVoice ??= new DefaultVoiceConfig();
        config.DefaultVoice.Engine = config.DefaultVoice.Engine?.Trim() ?? string.Empty;
        config.DefaultVoice.Region = string.IsNullOrWhiteSpace(config.DefaultVoice.Region)
            ? "Brasil"
            : config.DefaultVoice.Region.Trim();
        config.DefaultVoice.VoiceId = config.DefaultVoice.VoiceId?.Trim() ?? string.Empty;

        return config;
    }
}

