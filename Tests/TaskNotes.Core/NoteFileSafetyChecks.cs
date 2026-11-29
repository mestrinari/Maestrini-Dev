using System.Text;
using MaestriniDev.Services;

internal static class NoteFileSafetyChecks
{
    public static void Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var store = new NoteFileStore(directory);
        var path = Path.Combine(directory, "original.txt");
        var copy = Path.Combine(directory, "copia.txt");
        var utf16 = Encoding.Unicode;
        var original = utf16.GetPreamble().Concat(utf16.GetBytes("Título\r\n")).ToArray();
        File.WriteAllBytes(path, original);
        var snapshot = NoteFileStore.Read(path);
        Check(snapshot.Bytes.SequenceEqual(original) && snapshot.Version == NoteFileStore.GetVersion(path),
            "Notes identifies the same file bytes it opens, including BOM and line endings");

        File.WriteAllText(path, "versão externa");
        ExpectConflict(() => store.Save(path, snapshot.Version, stream => Write(stream, "edição local")));
        Check(File.ReadAllText(path) == "versão externa" && !Directory.EnumerateFiles(directory, "*.tmp").Any(),
            "Notes refuses to overwrite an external edit and cleans the staged file");

        var copyVersion = store.Save(copy, expectedVersion: null, stream => Write(stream, "edição local"));
        Check(File.ReadAllText(copy) == "edição local" && copyVersion == NoteFileStore.GetVersion(copy),
            "Save As preserves the local copy and returns the published revision");

        ExpectConflict(() => store.Save(copy, copyVersion, stream =>
        {
            Write(stream, "edição mais nova");
            File.WriteAllText(copy, "alterado durante a gravação");
        }));
        Check(File.ReadAllText(copy) == "alterado durante a gravação",
            "Notes checks the destination again after staging and preserves a write made meanwhile");

        var latest = NoteFileStore.GetVersion(copy);
        try
        {
            store.Save(copy, latest, stream =>
            {
                Write(stream, "incompleto");
                throw new IOException("simulated write failure");
            });
            throw new InvalidOperationException("Expected a staged write failure.");
        }
        catch (IOException error) when (error.Message == "simulated write failure")
        {
            Check(File.ReadAllText(copy) == "alterado durante a gravação"
                && !Directory.EnumerateFiles(directory, "*.tmp").Any(), "A partial write leaves the previous note intact");
        }

        File.Delete(copy);
        ExpectConflict(() => store.Save(copy, latest, stream => Write(stream, "não recriar")));
        Check(!File.Exists(copy), "A deleted open file stays deleted on stale save");
    }

    private static void Write(Stream stream, string text) => stream.Write(Encoding.UTF8.GetBytes(text));

    private static void ExpectConflict(Action action)
    {
        try { action(); }
        catch (NoteFileConflictException) { return; }
        throw new InvalidOperationException("Expected an external note file conflict.");
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        Console.WriteLine($"PASS: {description}");
    }
}
