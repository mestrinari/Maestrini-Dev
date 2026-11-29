using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services;

internal sealed record ProxySavedValue(string Name, bool Exists, string? Text, int? Number);

internal sealed record ProxySettingsBackup(int Pid, long Started, string Server, ProxySavedValue[] Values)
{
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
