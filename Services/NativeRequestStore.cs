using System.IO;
using System.Text.Json;
using System.Security.Cryptography;
using MaestriniDev.Models;

namespace MaestriniDev.Services;

public sealed class NativeRequestConflictException(string message) : InvalidOperationException(message);

public sealed class NativeRequestStore
{
    private static readonly object WriteGate = new();
    private const int CurrentVersion = 1;
    private readonly string _path;

    private readonly Func<byte[], byte[]> _protect;
    private readonly Func<byte[], byte[]> _unprotect;

    public NativeRequestStore(string path) : this(path, ProtectForCurrentUser, UnprotectForCurrentUser) { }

    internal NativeRequestStore(string path, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect)
    {
        _path = Path.GetFullPath(path);
        _protect = protect;
        _unprotect = unprotect;
    }

    private sealed record ProtectedRequests(int Version, byte[] Payload);

    public static string StorePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev", "Native", "requests.json");

    public List<ApiRequest> Load()
    {
        FileStream stream;
        try { stream = File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }

        using (stream)
        {
            using var document = JsonDocument.Parse(stream);
            var requests = document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.Deserialize<List<ApiRequest>>()
                : ReadProtected(document.RootElement);
            if (requests is null || requests.Any(request => request is null)
                || requests.Select(request => request.Id).Distinct().Count() != requests.Count)
                throw new InvalidDataException("O arquivo de chamadas contém registros inválidos ou duplicados.");
            return requests;
        }
    }

    private List<ApiRequest>? ReadProtected(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || root.Deserialize<ProtectedRequests>() is not { Version: CurrentVersion, Payload.Length: > 0 } envelope)
            throw new InvalidDataException("Formato de chamadas protegidas inválido ou incompatível.");

        var plaintext = _unprotect(envelope.Payload);
        try { return JsonSerializer.Deserialize<List<ApiRequest>>(plaintext); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    public List<ApiRequest> Add(ApiRequest request) => Mutate(request.Id, expected: null, replacement: request);

    public List<ApiRequest> Update(ApiRequest expected, ApiRequest replacement)
    {
        if (expected.Id != replacement.Id)
            throw new ArgumentException("A atualização deve preservar a identidade da chamada.", nameof(replacement));
        return Mutate(expected.Id, expected, replacement);
    }

    public List<ApiRequest> Delete(ApiRequest expected) => Mutate(expected.Id, expected, replacement: null);

    private List<ApiRequest> Mutate(Guid id, ApiRequest? expected, ApiRequest? replacement)
    {
        lock (WriteGate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            // Keep the lock file so all processes coordinate on the same file.
            using var lease = File.Open(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var latest = Load();
            var index = latest.FindIndex(request => request.Id == id);
            if (expected is null)
            {
                if (index >= 0)
                    throw new NativeRequestConflictException("Já existe uma chamada com esse identificador.");
                latest.Add(replacement!);
            }
            else
            {
                if (index < 0 || !JsonSerializer.SerializeToUtf8Bytes(expected).AsSpan()
                    .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(latest[index])))
                    throw new NativeRequestConflictException("A chamada foi alterada ou excluída em outra janela.");

                if (replacement is null) latest.RemoveAt(index);
                else latest[index] = replacement;
            }

            WriteAtomically(latest);
            return latest;
        }
    }

    private void WriteAtomically(List<ApiRequest> requests)
    {
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(requests);
        byte[] encrypted;
        try { encrypted = _protect(plaintext); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }

        var temporary = _path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new ProtectedRequests(CurrentVersion, encrypted));
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
    private static byte[] ProtectForCurrentUser(byte[] plaintext)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("A proteção das chamadas requer Windows.");
        return ProtectedData.Protect(plaintext, optionalEntropy: null, DataProtectionScope.CurrentUser);
    }

    private static byte[] UnprotectForCurrentUser(byte[] encrypted)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("A proteção das chamadas requer Windows.");
        return ProtectedData.Unprotect(encrypted, optionalEntropy: null, DataProtectionScope.CurrentUser);
    }
}
