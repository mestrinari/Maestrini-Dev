using System.IO;

namespace MaestriniDev.Services;

internal static class ProxySettingsRollback
{
    public static Dictionary<string, object?> InstalledValues(string server) => new()
    {
        ["ProxyServer"] = server,
        ["ProxyEnable"] = 1,
        ["ProxyOverride"] = "<-loopback>",
        ["AutoConfigURL"] = null
    };

    public static void Restore(string server, IReadOnlyDictionary<string, object?> saved,
        Func<string, object?> read, Action<string, object?> write, Action refresh)
    {
        var installed = InstalledValues(server);
        if (saved.Count != installed.Count || installed.Keys.Any(name => !saved.ContainsKey(name)))
            throw new InvalidDataException("Backup de proxy contém configurações inválidas.");

        var currentServer = read("ProxyServer");
        if (Equals(currentServer, server))
        {
            foreach (var (name, installedValue) in installed)
            {
                if (name == "ProxyServer") continue;
                var currentValue = read(name);
                if (!Equals(currentValue, installedValue) || Equals(currentValue, saved[name])) continue;
                if (!Equals(read("ProxyServer"), server)) return;
                write(name, saved[name]);
            }

            // Restore the owner marker last, so a failed field write can be retried.
            if (!Equals(read("ProxyServer"), server)) return;
            if (!Equals(currentServer, saved["ProxyServer"]))
                write("ProxyServer", saved["ProxyServer"]);

            if (Equals(read("ProxyServer"), saved["ProxyServer"])) refresh();
        }
        else if (Equals(currentServer, saved["ProxyServer"]))
        {
            // Field writes may already be complete from a previous attempt whose refresh failed.
            refresh();
        }
    }
}
