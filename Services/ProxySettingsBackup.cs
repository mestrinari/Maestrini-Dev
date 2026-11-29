using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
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
    public Guid? SessionId { get; init; }

    private const string ServerPrefix = "http=127.0.0.1:";

    public static string ServerForPort(int port) =>
        FormattableString.Invariant($"{ServerPrefix}{port};https=127.0.0.1:{port}");

    private void Validate()
    {
        if (Pid <= 0 || Started <= 0 || Started > DateTime.MaxValue.Ticks)
            throw new InvalidDataException("Backup de proxy tem um identificador de processo inválido.");

        if (SessionId == Guid.Empty)
            throw new InvalidDataException("Backup de proxy tem um identificador de sessão inválido.");

        var separator = Server?.IndexOf(';') ?? -1;
        if (separator <= ServerPrefix.Length || !Server!.StartsWith(ServerPrefix, StringComparison.Ordinal)
            || !int.TryParse(Server.AsSpan(ServerPrefix.Length, separator - ServerPrefix.Length),
                NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            || port is < 1 or > 65535 || Server != ServerForPort(port))
            throw new InvalidDataException("Backup de proxy tem um endereço de sessão inválido.");

        var expected = ProxySettingsRollback.InstalledValues(Server).Keys.ToHashSet(StringComparer.Ordinal);
        if (Values is null || Values.Length != expected.Count)
            throw new InvalidDataException("Backup de proxy tem configurações incompletas.");

        foreach (var value in Values)
        {
            if (value is null || !expected.Remove(value.Name))
                throw new InvalidDataException("Backup de proxy tem configurações desconhecidas ou repetidas.");
            _ = value.ToRegistryValue();
        }
    }

    public bool IsOwnerRunning()
    {
        Process owner;
        try { owner = Process.GetProcessById(Pid); }
        catch (ArgumentException) { return false; } // The PID no longer exists.

        using (owner)
            return MatchesRunningOwner(Started, () => owner.HasExited, () => owner.StartTime.ToUniversalTime().Ticks);
    }

    internal static bool MatchesRunningOwner(long expectedStart, Func<bool> hasExited, Func<long> readStart)
    {
        if (hasExited()) return false;

        long actualStart;
        try { actualStart = readStart(); }
        catch (Exception error) when ((error is InvalidOperationException or Win32Exception) && hasExited())
        {
            // The process may exit after the first liveness check.
            return false;
        }
        return actualStart == expectedStart && !hasExited();
    }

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
        {
            var backup = JsonSerializer.Deserialize<ProxySettingsBackup>(stream)
                ?? throw new InvalidDataException("Backup de proxy inválido.");
            backup.Validate();
            return backup;
        }
    }

    public static ProxySettingsBackup LoadOwned(string path, ProxySettingsBackup expected)
    {
        var current = Load(path) ?? throw new IOException("Backup ativo de proxy não encontrado.");
        if (expected.SessionId is null || current.SessionId != expected.SessionId
            || current.Pid != expected.Pid || current.Started != expected.Started || current.Server != expected.Server
            || !current.Values.SequenceEqual(expected.Values))
            throw new IOException("O backup do proxy mudou desde a ativação. A restauração foi interrompida.");
        return current;
    }

    public void Publish(string path)
    {
        using var lease = AcquireLock(path);
        PublishLocked(path);
    }

    // The caller holds the lock across the registry snapshot and update.
    public void PublishLocked(string path)
    {
        Validate();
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
