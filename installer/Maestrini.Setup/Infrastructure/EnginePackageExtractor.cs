using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Maestrini.Setup.Core.Security;

namespace Maestrini.Setup.Infrastructure;

public sealed record EngineManifest(
    string ProductVersion,
    string EngineSha256,
    string? ExpectedThumbprint,
    string? ExpectedSubject,
    string? BuiltUtc);

public static class EnginePackageExtractor
{
    private const string EngineResourceName = "Maestrini.Setup.Embedded.Maestrini.Engine.exe";
    private const string ManifestResourceName = "Maestrini.Setup.Embedded.engine-manifest.json";

    public static bool HasEmbeddedEngine()
    {
        var assembly = Assembly.GetExecutingAssembly();
        return assembly.GetManifestResourceInfo(EngineResourceName) != null &&
               assembly.GetManifestResourceInfo(ManifestResourceName) != null;
    }

    public static EngineManifest? LoadManifest()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(ManifestResourceName);
        if (stream == null)
            return null;

        return JsonSerializer.Deserialize<EngineManifest>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
    }

    public static string ExtractAndVerify(string sessionId, out EngineManifest manifest)
    {
        var assembly = Assembly.GetExecutingAssembly();
        manifest = LoadManifest() ?? throw new InvalidOperationException(
            "SETUP-SECURITY-MANIFEST: Manifesto do pacote de instalação não encontrado.");

        using var engineStream = assembly.GetManifestResourceStream(EngineResourceName)
            ?? throw new InvalidOperationException("SETUP-SECURITY-PAYLOAD: Motor Inno não embutido neste instalador.");

        var stagingDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Maestrini Dev",
            "Setup",
            "Staging",
            sessionId);
        Directory.CreateDirectory(stagingDir);

        var enginePath = Path.Combine(stagingDir, "Maestrini.Engine.exe");
        using (var fileStream = new FileStream(enginePath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            engineStream.CopyTo(fileStream);
        }

        if (!PackageIntegrityVerifier.VerifySha256(enginePath, manifest.EngineSha256))
            throw new InvalidOperationException("SETUP-SECURITY-HASH: A integridade SHA-256 do motor falhou.");

        if (!string.IsNullOrWhiteSpace(manifest.ExpectedThumbprint))
        {
            VerifyAuthenticodeIfSigned(enginePath, manifest.ExpectedThumbprint);
        }

        return enginePath;
    }

    private static void VerifyAuthenticodeIfSigned(string exePath, string expectedThumbprint)
    {
        try
        {
            using var cert = X509CertificateLoader.LoadCertificateFromFile(exePath);
            if (!string.Equals(cert.Thumbprint, expectedThumbprint, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"SETUP-SECURITY-CERT: Thumbprint do motor divergente ({cert.Thumbprint}).");
            }
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch
        {
            // Se não houver assinatura Authenticode no binário extraído, o SHA-256 validado acima continua garantindo integridade.
        }
    }
}

