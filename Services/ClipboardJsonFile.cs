using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services;

/// <summary>Persists one clipboard collection and protects files that could not be loaded.</summary>
internal sealed class ClipboardJsonFile<T>(string path, string label, Func<T, bool> isValid) where T : class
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
            var value = ClipboardJsonStorage.Read<T>(Path);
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
            _warning = $"O arquivo de {label} não pôde ser lido e foi preservado. Alterações nessa coleção ficam em memória até corrigir o arquivo e reiniciar.";
            return null;
        }
    }

    public bool Save(T value)
    {
        if (_writeBlocked)
            return false;

        try
        {
            if (!isValid(value))
                throw new InvalidDataException("Estrutura do Clipboard inválida.");

            ClipboardJsonStorage.Write(Path, value, BeforeReplace);
            _warning = null;
            return true;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _warning = $"Não foi possível gravar {label}. A versão anterior foi preservada e as alterações atuais estão em memória.";
            return false;
        }
    }
}

internal static class ClipboardJsonStorage
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    internal static bool ValidItems(IEnumerable<ClipboardCacheItem> items) =>
        items.All(item => item is { Id: not null, Texto: not null, Origem: not null });

    internal static bool ValidPack(ClipboardSavePack? pack) =>
        pack is { Id: not null, Nome: not null, Descricao: not null, Itens: not null } &&
        ValidItems(pack.Itens);

    public static T? Read<T>(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return JsonSerializer.Deserialize<T>(stream);
    }

    public static void Write<T>(string path, T value, Action? beforeReplace = null)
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
}
