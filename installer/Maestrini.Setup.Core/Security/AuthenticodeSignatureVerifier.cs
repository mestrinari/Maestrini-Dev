using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Maestrini.Setup.Core.Security;

internal static class AuthenticodeSignatureVerifier
{
    private const uint UntrustedRoot = 0x800B0109;
    private const uint NoSignature = 0x800B0100;
    private const string CodeSigningOid = "1.3.6.1.5.5.7.3.3";

    public static void Verify(FileStream file, string? expectedSignerSha256, bool laboratoryOffline)
    {
        if (expectedSignerSha256 is null || expectedSignerSha256.Length != 64 || !expectedSignerSha256.All(Uri.IsHexDigit))
            throw new InvalidOperationException("SETUP-SECURITY-SIGNER: A impressão SHA-256 do signatário esperado é obrigatória.");
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("A verificação Authenticode requer Windows.");

        var path = Marshal.StringToCoTaskMemUni(file.Name);
        var info = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var data = new WinTrustData
        {
            Size = (uint)Marshal.SizeOf<WinTrustData>(),
            UiChoice = 2, // WTD_UI_NONE
            RevocationChecks = laboratoryOffline ? 0u : 1u,
            UnionChoice = 1, // WTD_CHOICE_FILE
            FileInfo = info,
            StateAction = 1, // WTD_STATEACTION_VERIFY
            // WTD_DISABLE_MD2_MD4 and either cache-only/no revocation or chain revocation excluding the root.
            ProviderFlags = 0x2000 | (laboratoryOffline ? 0x1010u : 0x80u)
        };
        try
        {
            file.Position = 0;
            Marshal.StructureToPtr(new WinTrustFileInfo
            {
                Size = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                Path = path,
                Handle = file.SafeFileHandle.DangerousGetHandle()
            }, info, false);

            var result = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            if (result == NoSignature)
                throw new InvalidOperationException("SETUP-SECURITY-SIGNATURE: Assinatura Authenticode ausente.");
            if (result != 0 && !(laboratoryOffline && result == UntrustedRoot))
                throw SignatureError(result);

            using var signer = ReadVerifiedSigner(data.StateData);
            var expected = Convert.FromHexString(expectedSignerSha256);
            if (!CryptographicOperations.FixedTimeEquals(expected, signer.GetCertHash(HashAlgorithmName.SHA256)))
                throw new InvalidOperationException("SETUP-SECURITY-SIGNER: O certificado que assinou o arquivo diverge do esperado.");

            if (result == UntrustedRoot && !IsPinnedLaboratoryCertificate(signer))
                throw SignatureError(result);
        }
        finally
        {
            if (data.StateData != IntPtr.Zero)
            {
                data.StateAction = 2; // WTD_STATEACTION_CLOSE
                _ = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            }
            Marshal.FreeHGlobal(info);
            Marshal.FreeCoTaskMem(path);
            GC.KeepAlive(file);
        }
    }

    private static bool IsPinnedLaboratoryCertificate(X509Certificate2 signer)
    {
        if (!signer.SubjectName.RawData.AsSpan().SequenceEqual(signer.IssuerName.RawData) ||
            !signer.Extensions.OfType<X509EnhancedKeyUsageExtension>()
                .Any(extension => extension.EnhancedKeyUsages.Cast<Oid>().Any(oid => oid.Value == CodeSigningOid)))
            return false;

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(signer);
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(CodeSigningOid));
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(signer);
    }

    private static X509Certificate2 ReadVerifiedSigner(IntPtr state)
    {
        var provider = state == IntPtr.Zero ? IntPtr.Zero : WTHelperProvDataFromStateData(state);
        var signer = provider == IntPtr.Zero ? IntPtr.Zero : WTHelperGetProvSignerFromChain(provider, 0, false, 0);
        var certificate = signer == IntPtr.Zero ? IntPtr.Zero : WTHelperGetProvCertFromChain(signer, 0);
        var context = certificate == IntPtr.Zero ? IntPtr.Zero : Marshal.PtrToStructure<ProviderCertificate>(certificate).Context;
        if (context == IntPtr.Zero)
            throw new InvalidOperationException("SETUP-SECURITY-SIGNER: O Windows não identificou o signatário da assinatura.");

        var encoded = Marshal.PtrToStructure<CertificateContext>(context);
        var bytes = new byte[encoded.Length];
        Marshal.Copy(encoded.Bytes, bytes, 0, bytes.Length);
        return X509CertificateLoader.LoadCertificate(bytes);
    }

    private static InvalidOperationException SignatureError(uint result) =>
        new($"SETUP-SECURITY-SIGNATURE: O Windows rejeitou a assinatura Authenticode (0x{result:X8}).");

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern uint WinVerifyTrust(IntPtr window, ref Guid action, ref WinTrustData data);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr provider, uint signer,
        [MarshalAs(UnmanagedType.Bool)] bool counterSigner, uint counterSignerIndex);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, uint certificate);

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo
    {
        public uint Size;
        public IntPtr Path, Handle, KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint Size;
        public IntPtr PolicyCallbackData, SipClientData;
        public uint UiChoice, RevocationChecks, UnionChoice;
        public IntPtr FileInfo;
        public uint StateAction;
        public IntPtr StateData, UrlReference;
        public uint ProviderFlags, UiContext;
        public IntPtr SignatureSettings;
    }

    // Only the leading fields of these Windows structures are read.
    [StructLayout(LayoutKind.Sequential)]
    private struct ProviderCertificate
    {
        public uint Size;
        public IntPtr Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CertificateContext
    {
        public uint Encoding;
        public IntPtr Bytes;
        public int Length;
    }
}
