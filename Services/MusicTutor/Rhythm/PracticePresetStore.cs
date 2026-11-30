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

internal sealed class PracticePresetStore(string directory)
{
    private readonly string _directory = Path.GetFullPath(directory);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal async Task SaveAsync(string audioPath, PracticePreset preset, CancellationToken token)
    {
        preset.Validate();
        var destination = await ResolvePathAsync(audioPath, token).ConfigureAwait(false);
        Directory.CreateDirectory(_directory);
        using var lease = await StageArtifactStore.AcquireAsync(destination + ".lock", token).ConfigureAwait(false);

        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(preset, Options), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal async Task<PracticePreset?> LoadAsync(string audioPath, CancellationToken token)
    {
        var destination = await ResolvePathAsync(audioPath, token).ConfigureAwait(false);
        try
        {
            using var lease = await StageArtifactStore.AcquireAsync(destination + ".lock", token).ConfigureAwait(false);
            await using var input = new FileStream(destination, FileMode.Open, FileAccess.Read,
                FileShare.Read, bufferSize: 4096, FileOptions.Asynchronous);
            if (input.Length > 4096)
                throw new InvalidDataException("O arquivo de ajuste de estudo está acima do tamanho esperado.");
            var preset = await JsonSerializer.DeserializeAsync<PracticePreset>(input, Options, token).ConfigureAwait(false)
                ?? throw new InvalidDataException("Ajuste de estudo vazio.");
            preset.Validate();
            return preset;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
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
