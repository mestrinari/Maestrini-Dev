using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Maestrini.Setup.Core.Security;

public static class PackageIntegrityVerifier
{
    public const string ExpectedThumbprint = "FEA0BA91240C642FD1372E295B28B9D52884CED7";
    public const string ExpectedSubject = "CN=Maestrini Dev";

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
        if (string.IsNullOrWhiteSpace(expectedSha256Hex) || expectedSha256Hex.Trim().Length != 64)
            return false;

        var actual = ComputeSha256Hex(filePath);
        var actualBytes = Encoding.ASCII.GetBytes(actual.ToUpperInvariant());
        var expectedBytes = Encoding.ASCII.GetBytes(expectedSha256Hex.Trim().ToUpperInvariant());
        return CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }
}

