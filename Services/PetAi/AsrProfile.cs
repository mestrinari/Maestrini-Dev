using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.PetAi;

internal sealed record AsrFasterWhisperOptions(
    string Device, string ComputeType, int CpuThreads, int NumWorkers,
    int BeamSize, int BestOf, double Patience, IReadOnlyList<double> Temperatures,
    bool ConditionOnPreviousText, double? CompressionRatioThreshold, double? LogProbThreshold,
    double? NoSpeechThreshold, string? InitialPrompt, bool WordTimestamps, int? RandomSeed,
    bool VadEnabled, double? VadThreshold, int? MinSpeechDurationMs, int? MinSilenceDurationMs, int? SpeechPadMs);

internal sealed record AsrWhisperNetOptions(int? CpuThreads, string? InitialPrompt);

internal sealed record AsrProfile(
    int SchemaVersion, string Name, string Language, AsrFasterWhisperOptions FasterWhisper, AsrWhisperNetOptions WhisperNet)
{
    internal const string OverrideVariable = "MAESTRINI_ASR_PROFILE";
    internal const int MaximumBytes = 32 * 1024;
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static string UserPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev", "PetAi", "asr-profile.json");

    internal static (AsrProfile Profile, string Source) Resolve() =>
        Resolve(Environment.GetEnvironmentVariable(OverrideVariable), UserPath);

    internal static (AsrProfile Profile, string Source) Resolve(string? explicitPath, string userPath)
    {
        if (explicitPath is not null)
        {
            if (!Path.IsPathFullyQualified(explicitPath))
                throw new InvalidDataException($"{OverrideVariable} deve apontar para um arquivo com caminho absoluto.");
            return (ReadFile(explicitPath), "environment");
        }

        FileStream user;
        try { user = File.OpenRead(userPath); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            using var bundled = OpenBundled("default-profile.json");
            return (Read(bundled), "bundled");
        }
        using (user)
            return (Read(user), "user");
    }

    private static AsrProfile ReadFile(string path)
    {
        using var input = File.OpenRead(path);
        return Read(input);
    }

    internal static Stream OpenBundled(string name) =>
        typeof(AsrProfile).Assembly.GetManifestResourceStream($"Panda.Asr.{name}")
        ?? throw new InvalidOperationException($"Recurso ASR ausente: {name}.");

    internal static AsrProfile Read(Stream stream)
    {
        var bytes = new byte[MaximumBytes + 1];
        var count = stream.ReadAtLeast(bytes, bytes.Length, false);
        if (count > MaximumBytes)
            throw new InvalidDataException("O perfil ASR excede 32 KiB.");
        var json = bytes.AsSpan(0, count);
        if (json.StartsWith(new byte[] { 0xef, 0xbb, 0xbf }))
            json = json[3..];
        AsrProfile profile;
        try
        {
            profile = JsonSerializer.Deserialize<AsrProfile>(json, JsonOptions) ?? throw new JsonException();
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Perfil ASR inválido. Confira os nomes e tipos dos campos.", error);
        }
        profile.Validate();
        return profile with
        {
            FasterWhisper = profile.FasterWhisper with
            {
                Temperatures = Array.AsReadOnly(profile.FasterWhisper.Temperatures.ToArray())
            }
        };
    }

    private void Validate()
    {
        static void Require(bool condition, string field)
        {
            if (!condition)
                throw new InvalidDataException($"Valor inválido no perfil ASR: {field}.");
        }
        static bool PromptIsValid(string? prompt) => prompt is null || prompt is { Length: <= 1024 } && !prompt.Contains('\0');

        Require(SchemaVersion == 1, "schemaVersion");
        Require(Name is { Length: > 0 and <= 64 } &&
            Name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'), "name");
        Require(Language is { Length: 2 or 3 } && Language.All(char.IsAsciiLetterLower), "language");
        Require(FasterWhisper is not null && WhisperNet is not null, "fasterWhisper/whisperNet");
        var faster = FasterWhisper!;
        var native = WhisperNet!;
        Require(faster.Device == "cpu", "fasterWhisper.device");
        Require(faster.ComputeType is "auto" or "default" or "float32" or "int8" or "int8_float32" or "int16",
            "fasterWhisper.computeType");
        Require(faster.CpuThreads is >= 1 and <= 256, "fasterWhisper.cpuThreads");
        Require(faster.NumWorkers is >= 1 and <= 16, "fasterWhisper.numWorkers");
        Require(faster.BeamSize is >= 1 and <= 32, "fasterWhisper.beamSize");
        Require(faster.BestOf is >= 1 and <= 32, "fasterWhisper.bestOf");
        Require(faster.Patience is > 0 and <= 10, "fasterWhisper.patience");
        Require(faster.Temperatures is { Count: > 0 and <= 12 } &&
            faster.Temperatures.All(value => value is >= 0 and <= 1), "fasterWhisper.temperatures");
        Require(faster.CompressionRatioThreshold is null or > 0 and <= 100, "fasterWhisper.compressionRatioThreshold");
        Require(faster.LogProbThreshold is null or >= -100 and <= 0, "fasterWhisper.logProbThreshold");
        Require(faster.NoSpeechThreshold is null or >= 0 and <= 1, "fasterWhisper.noSpeechThreshold");
        Require(PromptIsValid(faster.InitialPrompt), "fasterWhisper.initialPrompt");
        Require(faster.RandomSeed is null or >= 0, "fasterWhisper.randomSeed");
        Require(faster.VadThreshold is null or >= 0 and <= 1, "fasterWhisper.vadThreshold");
        Require(faster.MinSpeechDurationMs is null or >= 0 and <= 60000, "fasterWhisper.minSpeechDurationMs");
        Require(faster.MinSilenceDurationMs is null or >= 0 and <= 60000, "fasterWhisper.minSilenceDurationMs");
        Require(faster.SpeechPadMs is null or >= 0 and <= 60000, "fasterWhisper.speechPadMs");
        Require(native.CpuThreads is null or >= 1 and <= 256, "whisperNet.cpuThreads");
        Require(PromptIsValid(native.InitialPrompt), "whisperNet.initialPrompt");
    }
}
