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
        foreach (var path in Directory.EnumerateFiles(Folder, "*.json"))
        {
            var owner = JsonSerializer.Deserialize<Owner>(File.ReadAllText(path)) ?? throw new IOException("Registro de certificado inválido.");
            try
            {
                using var process = Process.GetProcessById(owner.Pid);
                if (!process.HasExited && process.StartTime.ToUniversalTime().Ticks == owner.Started) continue;
            }
            catch (ArgumentException) { }
            Remove(owner.Thumbprint);
            File.Delete(path);
        }
    }
}
