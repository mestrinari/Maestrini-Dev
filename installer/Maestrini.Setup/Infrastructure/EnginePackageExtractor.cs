using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Maestrini.Setup.Core.Security;

namespace Maestrini.Setup.Infrastructure;

public sealed record EngineManifest(
    string ProductVersion,
    string EngineSha256,
    string? ExpectedSignerSha256,
    bool LaboratoryOffline,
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

    public static FileStream ExtractAndVerify(string sessionId, out EngineManifest manifest)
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
        return StageVerifiedEngine(engineStream, manifest, enginePath);
    }

    internal static FileStream StageVerifiedEngine(Stream payload, EngineManifest manifest, string enginePath)
    {
        var created = false;
        FileStream? engine = null;
        try
        {
            using (var destination = new FileStream(enginePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                payload.CopyTo(destination);
            }

            engine = File.OpenRead(enginePath);
            PackageIntegrityVerifier.VerifySignedPackage(engine, manifest.EngineSha256,
                manifest.ExpectedSignerSha256, manifest.LaboratoryOffline);
            return engine; // Keep the verified file open without write/delete sharing until launch.
        }
        catch
        {
            engine?.Dispose();
            if (created)
            {
                try { File.Delete(enginePath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            throw;
        }
    }
}

