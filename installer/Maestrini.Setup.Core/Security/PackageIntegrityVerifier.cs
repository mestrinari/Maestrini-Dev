using System;
using System.IO;
using System.Security.Cryptography;

namespace Maestrini.Setup.Core.Security;

public static class PackageIntegrityVerifier
{
    public static string ComputeSha256Hex(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            throw new FileNotFoundException("Arquivo não encontrado para verificação de integridade.", filePath);

        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash);
    }

    public static bool VerifySha256(string filePath, string expectedSha256Hex)
    {
        using var file = File.OpenRead(filePath);
        return VerifySha256(file, expectedSha256Hex);
    }

    public static void VerifySignedPackage(FileStream file, string expectedSha256Hex, string? expectedSignerSha256,
        bool laboratoryOffline)
    {
        if (!VerifySha256(file, expectedSha256Hex))
            throw new InvalidOperationException("SETUP-SECURITY-HASH: A integridade SHA-256 do pacote falhou.");
        AuthenticodeSignatureVerifier.Verify(file, expectedSignerSha256, laboratoryOffline);
    }

    private static bool VerifySha256(FileStream file, string expectedSha256Hex)
    {
        var expected = expectedSha256Hex?.Trim();
        if (expected is not { Length: 64 } || !expected.All(Uri.IsHexDigit)) return false;
        file.Position = 0;
        return CryptographicOperations.FixedTimeEquals(SHA256.HashData(file), Convert.FromHexString(expected));
    }
}

