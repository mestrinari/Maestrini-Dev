using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services;

internal sealed record ProxyExpandableString(string Text);

internal sealed record ProxySavedValue(string Name, bool Exists, string? Text, int? Number, bool Expandable = false)
{
    public static ProxySavedValue Capture(string name, object? value) => value switch
    {
        null => new(name, false, null, null),
        int number => new(name, true, null, number),
        string text => new(name, true, text, null),
        ProxyExpandableString expandable => new(name, true, expandable.Text, null, Expandable: true),
        _ => throw new InvalidDataException("Tipo de configuração de proxy não suportado: " + name)
    };

    public object? ToRegistryValue() => this switch
    {
        { Exists: false, Text: null, Number: null, Expandable: false } => null,
        { Exists: true, Text: null, Number: int number, Expandable: false } => number,
        { Exists: true, Text: string text, Number: null, Expandable: false } => text,
        { Exists: true, Text: string text, Number: null, Expandable: true } => new ProxyExpandableString(text),
        _ => throw new InvalidDataException("Backup contém um valor de proxy inválido.")
    };
}

internal sealed record ProxySettingsBackup(int Pid, long Started, string Server, ProxySavedValue[] Values)
{
    public static FileStream AcquireLock(string path)
    {
        var destination = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        // Keep the lock file in place so every process opens the same file.
        try { return File.Open(destination + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException error) when (IsLockContention(error))
        {
            throw new IOException("Outra instância está configurando ou restaurando o proxy do Windows. Tente novamente.", error);
        }
    }

    private static bool IsLockContention(IOException error)
    {
        var code = error.HResult & 0xffff;
        return OperatingSystem.IsWindows() ? code is 32 or 33 : code is 11 or 35;
    }

    public static ProxySettingsBackup? Load(string path)
    {
        FileStream stream;
        try { stream = File.OpenRead(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }

        using (stream)
            return JsonSerializer.Deserialize<ProxySettingsBackup>(stream)
                ?? throw new InvalidDataException("Backup de proxy inválido.");
    }

    public void Publish(string path)
    {
        using var lease = AcquireLock(path);
        PublishLocked(path);
    }

    // The caller holds the lock across the registry snapshot and update.
    public void PublishLocked(string path)
    {
        var destination = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".proxy-backup-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, this);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination, overwrite: false);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
