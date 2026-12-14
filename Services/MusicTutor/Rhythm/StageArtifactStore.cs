using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed record StageArtifact(string Path, string Sha256, bool CacheHit);

internal sealed class StageArtifactStore(string root)
{
    private readonly string _root = Path.GetFullPath(root);

    private sealed record Manifest(string Key, string Sha256);

    internal static string StageKey(string audioHash, string stage, string version, string model,
        IReadOnlyDictionary<string, string> parameters)
    {
        var ordered = parameters.OrderBy(parameter => parameter.Key, StringComparer.Ordinal).ToArray();
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { Audio = audioHash, Stage = stage, Version = version, Model = model, Parameters = ordered })));
    }

    internal async Task<StageArtifact> GetOrCreateAsync(string key,
        Func<string, CancellationToken, Task> produce, CancellationToken token = default,
        Func<string, CancellationToken, Task<bool>>? validateCached = null)
    {
        if (key.Length != 64 || key.Any(character => !Uri.IsHexDigit(character)) || key != key.ToLowerInvariant())
            throw new ArgumentException("Chave SHA-256 inválida.", nameof(key));

        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_root);
        var destination = Path.Combine(_root, key);
        using var lease = await AcquireAsync(destination + ".lock", token).ConfigureAwait(false);
        var cached = await VerifyAsync(destination, key, token).ConfigureAwait(false);
        if (cached is not null && (validateCached is null || await validateCached(cached.Path, token).ConfigureAwait(false)))
            return cached;

        var staging = destination + ".tmp";
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);

        try
        {
            var output = Path.Combine(staging, "artifact");
            await produce(output, token).ConfigureAwait(false);
            if (new FileInfo(output).Length == 0)
                throw new InvalidDataException("O estágio produziu um artefato vazio.");

            var hash = await HashFileAsync(output, token).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(staging, "manifest.json"),
                JsonSerializer.Serialize(new Manifest(key, hash)), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (Directory.Exists(destination))
                await RetryIoAsync(() => Directory.Delete(destination, recursive: true), token).ConfigureAwait(false);
            await RetryIoAsync(() => Directory.Move(staging, destination), token).ConfigureAwait(false);
            return new StageArtifact(Path.Combine(destination, "artifact"), hash, false);
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"Limpeza de staging temporário: {error.Message}");
            }
        }
    }

    internal static async Task<string> HashFileAsync(string path, CancellationToken token)
    {
        await using var input = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(input, token).ConfigureAwait(false));
    }

    private static async Task<StageArtifact?> VerifyAsync(string directory, string key, CancellationToken token)
    {
        var output = Path.Combine(directory, "artifact");
        try
        {
            var manifest = JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(
                Path.Combine(directory, "manifest.json"), token).ConfigureAwait(false));
            if (manifest?.Key == key && new FileInfo(output).Length > 0
                && manifest.Sha256 == await HashFileAsync(output, token).ConfigureAwait(false))
                return new StageArtifact(output, manifest.Sha256, true);
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (JsonException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return null;
    }

    private static async Task RetryIoAsync(Action action, CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception error) when (attempt < 3 && error is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(50 * (attempt + 1), token).ConfigureAwait(false);
            }
        }
    }

    internal static async Task<FileStream> AcquireAsync(string path, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
                throw new TimeoutException($"Tempo limite excedido ao aguardar lock de estágio: {Path.GetFileName(path)}");
            try
            {
                // O arquivo de lock permanece para que todos os processos usem a mesma identidade.
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException error) when ((error.HResult & 0xffff) is 11 or 32 or 33)
            {
                await Task.Delay(50, deadline.Token).ConfigureAwait(false);
            }
        }
    }
}
