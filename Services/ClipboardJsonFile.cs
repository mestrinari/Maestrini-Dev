using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services;

/// <summary>Persists one clipboard collection and protects files that could not be loaded.</summary>
internal sealed class ClipboardJsonFile<T>(
    string path,
    string label,
    Func<T, bool> isValid,
    long maximumBytes = ClipboardJsonStorage.MaximumFileBytes) where T : class
{
    private bool _writeBlocked;
    private volatile string? _warning;
    public string? Warning => _warning;
    public string Path { get; } = System.IO.Path.GetFullPath(path);
    internal Action? BeforeReplace { get; set; }

    public T? Load()
    {
        try
        {
            var value = ClipboardJsonStorage.Read<T>(Path, maximumBytes);
            if (value == null || !isValid(value))
                throw new InvalidDataException("Estrutura do arquivo de Clipboard inválida.");

            _writeBlocked = false;
            _warning = null;
            return value;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            _writeBlocked = false;
            _warning = null;
            return null;
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _writeBlocked = true;
            var reason = error switch
            {
                ClipboardFileTooLargeException => "excede o limite de tamanho",
                JsonException or InvalidDataException => "contém JSON ou dados inválidos",
                UnauthorizedAccessException => "está com acesso negado",
                _ => "não pôde ser lido"
            };
            _warning = $"O arquivo de {label} {reason} e foi preservado. Corrija o arquivo e reinicie para voltar a gravar nessa coleção.";
            return null;
        }
    }

    public bool Save(T value)
    {
        if (_writeBlocked)
            return false;

        try
        {
            WriteValidated(value);
            _warning = null;
            return true;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            var reason = error is ClipboardFileTooLargeException ? " O conteúdo excede o limite de tamanho." : "";
            _warning = $"Não foi possível gravar {label}.{reason} A versão anterior foi preservada e as alterações atuais estão em memória.";
            return false;
        }
    }

    public void SaveConfirmed(T value)
    {
        if (_writeBlocked)
            throw new IOException("A gravação está bloqueada até corrigir o arquivo e reiniciar.");

        try
        {
            WriteValidated(value);
            _warning = null;
        }
        catch (ClipboardFileTooLargeException)
        {
            throw;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Não foi possível gravar {label}. O arquivo anterior foi preservado.", error);
        }
    }

    private void WriteValidated(T value)
    {
        if (!isValid(value))
            throw new InvalidDataException("Estrutura do Clipboard inválida.");

        ClipboardJsonStorage.Write(Path, value, BeforeReplace, maximumBytes);
    }
}

internal static class ClipboardJsonStorage
{
    internal const long MaximumFileBytes = 32L * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    internal static bool ValidItems(IEnumerable<ClipboardCacheItem> items) =>
        items.All(item => item is { Id: not null, Texto: not null, Origem: not null });

    internal static bool ValidPack(ClipboardSavePack? pack) =>
        pack is { Id: not null, Nome: not null, Descricao: not null, Itens: not null } &&
        ValidItems(pack.Itens);

    public static T? Read<T>(string path, long maximumBytes = MaximumFileBytes)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        CheckLength(stream, maximumBytes);
        return JsonSerializer.Deserialize<T>(stream);
    }

    public static void Write<T>(string path, T value, Action? beforeReplace = null, long maximumBytes = MaximumFileBytes)
    {
        var fullPath = System.IO.Path.GetFullPath(path);
        var directory = System.IO.Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var temporary = System.IO.Path.Combine(directory, $".clipboard-{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, Options);
                CheckLength(stream, maximumBytes);
                stream.Flush(flushToDisk: true);
            }

            beforeReplace?.Invoke();
            File.Move(temporary, fullPath, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void CheckLength(FileStream stream, long maximumBytes)
    {
        if (stream.Length > maximumBytes)
            throw new ClipboardFileTooLargeException(maximumBytes);
    }
}

internal sealed class ClipboardFileTooLargeException(long maximumBytes)
    : IOException($"O arquivo excede o limite de {maximumBytes:N0} bytes.");
