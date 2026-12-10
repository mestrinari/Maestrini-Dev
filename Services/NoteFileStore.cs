using System.IO;
using System.Security.Cryptography;

namespace MaestriniDev.Services;

internal sealed class NoteFileConflictException()
    : IOException("O arquivo mudou ou foi removido desde a abertura. Use Salvar como para preservar a edição em outro arquivo.");

internal sealed class NoteFileStore(string? lockDirectory = null, string lockName = "editor-file-write")
{
    private readonly string _lockPath = Path.Combine(lockDirectory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev"), lockName);

    public static (byte[] Bytes, string Version) Read(string path)
    {
        // Parse and identify the same bytes, including BOM and line endings.
        var data = File.ReadAllBytes(path);
        return (data, Convert.ToHexString(SHA256.HashData(data)));
    }

    public static string? GetVersion(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (FileNotFoundException) { return null; }
    }

    public string Save(string path, string? expectedVersion, Action<Stream> write)
    {
        var destination = Path.GetFullPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".notes-{Guid.NewGuid():N}.tmp");
        using var lease = RecoveryJournalFile.AcquireLock(_lockPath, "Outra janela está salvando um arquivo. Tente novamente.");
        try
        {
            string version;
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
                stream.Position = 0;
                version = Convert.ToHexString(SHA256.HashData(stream));
            }
            if (GetVersion(destination) != expectedVersion) throw new NoteFileConflictException();
            File.Move(temporary, destination, overwrite: expectedVersion is not null);
            return version;
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
