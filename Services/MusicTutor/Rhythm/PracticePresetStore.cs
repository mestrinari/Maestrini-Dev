using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed record PracticePreset(int SchemaVersion, double StartSeconds, double EndSeconds,
    bool Repeat, int SpeedPercent, double ClickVolumePercent)
{
    internal const int CurrentVersion = 1;

    internal void Validate()
    {
        if (SchemaVersion != CurrentVersion || !double.IsFinite(StartSeconds) || StartSeconds < 0
            || !double.IsFinite(EndSeconds) || EndSeconds < 0
            || Repeat && EndSeconds - StartSeconds + 1e-9 < LoopSampleProvider.MinimumDurationSeconds
            || SpeedPercent is not (100 or 85 or 75 or 60)
            || !double.IsFinite(ClickVolumePercent) || ClickVolumePercent is < 0 or > 100)
            throw new InvalidDataException("Ajuste de estudo inválido. Em repetição, escolha início e fim com pelo menos 0,1 s entre eles.");
    }
}

internal sealed record NamedPracticePreset(string Name, PracticePreset Preset);

internal sealed class PracticePresetStore(string directory)
{
    internal const string DefaultName = "Padrão";
    private const int MaximumPresets = 64;
    private const int CatalogVersion = 2;
    private readonly string _directory = Path.GetFullPath(directory);
    private sealed record Catalog(int SchemaVersion, NamedPracticePreset[] Presets);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return DefaultName;
        var trimmed = name.Trim();
        if (trimmed.Length > 48 || trimmed.Any(char.IsControl))
            throw new InvalidDataException("Use um nome de ajuste de até 48 caracteres.");
        return trimmed;
    }

    internal Task<NamedPracticePreset[]> SaveAsync(string audioPath, PracticePreset preset, CancellationToken token,
        string? name = null)
    {
        preset.Validate();
        var normalizedName = NormalizeName(name);
        return MutateAsync(audioPath, entries =>
        {
            var existing = Find(entries, normalizedName);
            var entry = new NamedPracticePreset(normalizedName, preset);
            if (existing >= 0)
                entries[existing] = entry;
            else
            {
                if (entries.Count >= MaximumPresets)
                    throw new InvalidDataException($"Este áudio já tem {MaximumPresets} ajustes salvos. Use um nome existente para atualizar.");
                entries.Add(entry);
            }
        }, token);
    }

    internal Task<NamedPracticePreset[]> RenameAsync(string audioPath, string name, string newName, CancellationToken token)
    {
        var current = RequireName(name);
        var replacement = RequireName(newName);
        return MutateAsync(audioPath, entries =>
        {
            var index = RequireExisting(entries, current);
            var target = Find(entries, replacement);
            if (target >= 0 && target != index)
                throw new InvalidDataException($"Já existe um ajuste chamado “{replacement}”.");

            entries[index] = entries[index] with { Name = replacement };
        }, token);
    }

    internal Task<NamedPracticePreset[]> DeleteAsync(string audioPath, string name, CancellationToken token)
    {
        var current = RequireName(name);
        return MutateAsync(audioPath, entries => entries.RemoveAt(RequireExisting(entries, current)), token);
    }

    private static string RequireName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException("Informe o nome do ajuste de estudo.");
        return NormalizeName(name);
    }

    private static int Find(List<NamedPracticePreset> entries, string name) =>
        entries.FindIndex(entry => StringComparer.OrdinalIgnoreCase.Equals(entry.Name, name));

    private static int RequireExisting(List<NamedPracticePreset> entries, string name)
    {
        var index = Find(entries, name);
        if (index < 0)
            throw new InvalidDataException($"O ajuste “{name}” não está mais disponível.");
        return index;
    }

    private async Task<NamedPracticePreset[]> MutateAsync(string audioPath, Action<List<NamedPracticePreset>> mutate,
        CancellationToken token)
    {
        var destination = await ResolvePathAsync(audioPath, token).ConfigureAwait(false);
        Directory.CreateDirectory(_directory);
        using var lease = await StageArtifactStore.AcquireAsync(destination + ".lock", token).ConfigureAwait(false);
        var entries = (await ReadCatalogAsync(destination, token).ConfigureAwait(false)).ToList();
        mutate(entries);

        var ordered = entries.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var json = JsonSerializer.Serialize(new Catalog(CatalogVersion, ordered), Options);
            await File.WriteAllTextAsync(temporary, json, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }

        return ordered;
    }

    internal async Task<PracticePreset?> LoadAsync(string audioPath, CancellationToken token, string? name = null)
    {
        var normalizedName = NormalizeName(name);
        var entries = await ListAsync(audioPath, token).ConfigureAwait(false);
        return entries.FirstOrDefault(entry => StringComparer.OrdinalIgnoreCase.Equals(entry.Name, normalizedName))?.Preset;
    }

    internal async Task<NamedPracticePreset[]> ListAsync(string audioPath, CancellationToken token)
    {
        var destination = await ResolvePathAsync(audioPath, token).ConfigureAwait(false);
        try
        {
            using var lease = await StageArtifactStore.AcquireAsync(destination + ".lock", token).ConfigureAwait(false);
            return await ReadCatalogAsync(destination, token).ConfigureAwait(false);
        }
        catch (DirectoryNotFoundException) { return []; }
    }

    private static async Task<NamedPracticePreset[]> ReadCatalogAsync(string path, CancellationToken token)
    {
        try
        {
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 4096, FileOptions.Asynchronous);
            if (input.Length > 65536)
                throw new InvalidDataException("O arquivo de ajustes de estudo está acima do tamanho esperado.");
            using var document = await JsonDocument.ParseAsync(input, cancellationToken: token).ConfigureAwait(false);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out var version))
                throw new InvalidDataException("Arquivo de ajustes de estudo inválido.");

            if (version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out var number)
                && number == PracticePreset.CurrentVersion)
            {
                var preset = root.Deserialize<PracticePreset>(Options)
                    ?? throw new InvalidDataException("Ajuste de estudo vazio.");
                preset.Validate();
                return [new NamedPracticePreset(DefaultName, preset)];
            }

            var catalog = root.Deserialize<Catalog>(Options);
            if (catalog?.SchemaVersion != CatalogVersion || catalog.Presets is null || catalog.Presets.Length > MaximumPresets)
                throw new InvalidDataException("Catálogo de ajustes de estudo inválido.");

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in catalog.Presets)
            {
                if (item?.Preset is null || item.Name != NormalizeName(item.Name) || !names.Add(item.Name))
                    throw new InvalidDataException("O catálogo de ajustes tem nomes inválidos ou repetidos.");
                item.Preset.Validate();
            }

            return catalog.Presets;
        }
        catch (FileNotFoundException) { return []; }
        catch (JsonException error)
        {
            throw new InvalidDataException("O ajuste de estudo salvo contém JSON inválido.", error);
        }
    }

    private async Task<string> ResolvePathAsync(string audioPath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var hash = await StageArtifactStore.HashFileAsync(audioPath, token).ConfigureAwait(false);
        return Path.Combine(_directory, hash + ".json");
    }
}
