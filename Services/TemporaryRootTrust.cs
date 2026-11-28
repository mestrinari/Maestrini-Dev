using System.Diagnostics;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace MaestriniDev.Services;

public sealed class TemporaryRootTrust : IDisposable
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "capture-certificates");
    private sealed record Owner(int Pid, long Started, string Thumbprint);
    private readonly string _path;
    private readonly string _thumbprint;
    public TemporaryRootTrust(X509Certificate2 certificate)
    {
        _thumbprint = certificate.Thumbprint;
        Directory.CreateDirectory(Folder);
        _path = Path.Combine(Folder, _thumbprint + ".json");
        using var process = Process.GetCurrentProcess();
        File.WriteAllText(_path, JsonSerializer.Serialize(new Owner(process.Id, process.StartTime.ToUniversalTime().Ticks, _thumbprint)));
        try
        {
            using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadWrite);
            using var publicCertificate = X509CertificateLoader.LoadCertificate(certificate.Export(X509ContentType.Cert));
            store.Add(publicCertificate);
        }
        catch { Dispose(); throw; }
    }
    public void Dispose()
    {
        Remove(_thumbprint);
        File.Delete(_path);
    }
    private static void Remove(string thumbprint)
    {
        using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        foreach (var cert in store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, false))
        { store.Remove(cert); cert.Dispose(); }
    }
    public static void RecoverOrphaned()
    {
        if (!Directory.Exists(Folder)) return;
        var failures = new List<string>();
        // Each record is independent: one unreadable file must not block the removal of the others.
        foreach (var path in Directory.EnumerateFiles(Folder, "*.json").ToArray())
        {
            try
            {
                var owner = JsonSerializer.Deserialize<Owner>(File.ReadAllText(path));
                if (owner == null || string.IsNullOrWhiteSpace(owner.Thumbprint))
                {
                    // The thumbprint is also the file name; use it when the content is damaged.
                    var thumbprint = Path.GetFileNameWithoutExtension(path);
                    if (thumbprint.Length == 0 || !thumbprint.All(Uri.IsHexDigit)) throw new IOException("Registro de certificado inválido.");
                    Remove(thumbprint);
                    File.Delete(path);
                    continue;
                }
                try
                {
                    using var process = Process.GetProcessById(owner.Pid);
                    if (!process.HasExited && process.StartTime.ToUniversalTime().Ticks == owner.Started) continue;
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                Remove(owner.Thumbprint);
                File.Delete(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
                or System.Security.Cryptography.CryptographicException)
            {
                failures.Add($"{Path.GetFileName(path)}: {error.Message}");
            }
        }
        if (failures.Count > 0)
            throw new IOException("Alguns certificados temporários não puderam ser removidos:\n" + string.Join("\n", failures));
    }
}
