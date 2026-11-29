using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace MaestriniDev.Services;

public sealed class TemporaryRootTrust : IDisposable
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "capture-certificates");
    private sealed record Owner(int Pid, long Started, string Thumbprint, string? Sha256 = null);
    private readonly string _path;
    private readonly Owner _owner;
    private readonly Action<string, string?> _remove;
    private bool _disposed;

    public TemporaryRootTrust(X509Certificate2 certificate)
        : this(certificate, Folder, () => IsAlreadyTrusted(certificate), () => Add(certificate), Remove) { }

    internal TemporaryRootTrust(X509Certificate2 certificate, string folder, Func<bool> isAlreadyTrusted,
        Action add, Action<string, string?> remove)
    {
        var thumbprint = certificate.Thumbprint;
        _path = Path.Combine(folder, thumbprint + ".json");
        _remove = remove;
        using var process = Process.GetCurrentProcess();
        _owner = new Owner(process.Id, process.StartTime.ToUniversalTime().Ticks, thumbprint,
            certificate.GetCertHashString(HashAlgorithmName.SHA256));

        using var lease = AcquireLock(_path);
        if (File.Exists(_path) || isAlreadyTrusted())
            throw new InvalidOperationException("O certificado temporário já existe. A confiança existente foi preservada.");

        RecoveryJournalFile.PublishLocked(_path, _owner);
        try { add(); }
        catch (Exception installError)
        {
            try { RemoveOwnedLocked(); }
            catch (Exception cleanupError)
            {
                throw new AggregateException("Falha ao instalar e remover a confiança temporária.", installError, cleanupError);
            }
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        using var lease = AcquireLock(_path);
        if (!_disposed) RemoveOwnedLocked();
    }

    private void RemoveOwnedLocked()
    {
        if (ReadOwner(_path) != _owner)
            throw new IOException("O registro de confiança temporária mudou desde a instalação.");
        _remove(_owner.Thumbprint, _owner.Sha256);
        File.Delete(_path);
        _disposed = true;
    }

    private static FileStream AcquireLock(string path) => RecoveryJournalFile.AcquireLock(
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "certificate-recovery"),
        "Outra instância está processando os certificados temporários.");

    private static bool IsAlreadyTrusted(X509Certificate2 certificate)
    {
        using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);
        var existing = store.Certificates.Find(X509FindType.FindByThumbprint, certificate.Thumbprint, false);
        try { return existing.Count > 0; }
        finally { foreach (var candidate in existing) candidate.Dispose(); }
    }

    private static void Add(X509Certificate2 certificate)
    {
        using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        using var publicCertificate = X509CertificateLoader.LoadCertificate(certificate.Export(X509ContentType.Cert));
        store.Add(publicCertificate);
    }

    internal static bool MatchesCertificate(X509Certificate2 certificate, string thumbprint, string? sha256) =>
        string.Equals(certificate.Thumbprint, thumbprint, StringComparison.OrdinalIgnoreCase)
        && (sha256 is null || string.Equals(certificate.GetCertHashString(HashAlgorithmName.SHA256),
            sha256, StringComparison.OrdinalIgnoreCase));

    private static void Remove(string thumbprint, string? sha256)
    {
        using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        var candidates = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, false);
        try
        {
            var matched = false;
            foreach (var certificate in candidates)
            {
                if (!MatchesCertificate(certificate, thumbprint, sha256)) continue;
                store.Remove(certificate);
                matched = true;
            }
            if (candidates.Count > 0 && !matched)
                throw new CryptographicException("A impressão SHA-256 do certificado encontrado difere do registro da sessão.");
        }
        finally
        {
            foreach (var certificate in candidates) certificate.Dispose();
        }
    }
    private static Owner ReadOwner(string path)
    {
        var owner = JsonSerializer.Deserialize<Owner>(File.ReadAllText(path));
        var fileThumbprint = Path.GetFileNameWithoutExtension(path);
        if (owner is null || owner.Pid <= 0 || owner.Started <= 0 || owner.Started > DateTime.MaxValue.Ticks
            || owner.Thumbprint is not { Length: 40 } || !owner.Thumbprint.All(Uri.IsHexDigit)
            || !string.Equals(owner.Thumbprint, fileThumbprint, StringComparison.OrdinalIgnoreCase)
            || (owner.Sha256 is { } sha256 && (sha256.Length != 64 || !sha256.All(Uri.IsHexDigit))))
            throw new IOException("Registro de certificado temporário inválido.");
        return owner;
    }

    public static void RecoverOrphaned() => RecoverOrphaned(Folder, ProcessIdentity.IsRunning, Remove);

    internal static void RecoverOrphaned(string folder, Func<int, long, bool> isOwnerRunning, Action<string, string?> remove)
    {
        if (!Directory.Exists(folder)) return;
        var failures = new List<string>();
        // Each record is independent: one unreadable file must not block the removal of the others.
        foreach (var path in Directory.EnumerateFiles(folder, "*.json").ToArray())
        {
            try
            {
                using var lease = AcquireLock(path);
                if (!File.Exists(path)) continue;
                var owner = ReadOwner(path);
                if (isOwnerRunning(owner.Pid, owner.Started)) continue;
                remove(owner.Thumbprint, owner.Sha256);
                File.Delete(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
                or CryptographicException or System.ComponentModel.Win32Exception)
            {
                failures.Add($"{Path.GetFileName(path)}: {error.Message}");
            }
        }
        if (failures.Count > 0)
            throw new IOException("Alguns certificados temporários não puderam ser removidos:\n" + string.Join("\n", failures));
    }
}
