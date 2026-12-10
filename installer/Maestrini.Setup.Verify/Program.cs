using Maestrini.Setup.Core.Security;

if (args is not [var path, var hash, var signer, "release" or "laboratory"])
{
    Console.Error.WriteLine("Uso: Maestrini.Setup.Verify <arquivo> <SHA-256 do arquivo> <SHA-256 do certificado> <release|laboratory>");
    return 2;
}

try
{
    using var file = File.OpenRead(path);
    PackageIntegrityVerifier.VerifySignedPackage(file, hash, signer, laboratoryOffline: args[3] == "laboratory");
    Console.WriteLine($"SHA-256, Authenticode e signatário verificados em {Path.GetFileName(path)}.");
    return 0;
}
catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException or PlatformNotSupportedException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
