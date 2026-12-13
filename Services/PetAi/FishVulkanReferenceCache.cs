using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MaestriniDev.Services.PetAi;

internal sealed class FishVulkanReferenceCache(string root)
{
    internal static string Key(byte[] audio, string transcript, FileInfo model)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(audio);
        hash.AppendData(Encoding.UTF8.GetBytes(transcript));
        hash.AppendData(Encoding.UTF8.GetBytes($"{model.Length}:{model.LastWriteTimeUtc.Ticks}"));
        return "panda_" + Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    internal async Task<PreparedReference> PrepareAsync(string profile, CancellationToken token)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, profile + ".s2voice");
        FileStream? lease = await AcquireAsync(path + ".lock", token).ConfigureAwait(false);
        PreparedReference? result = null;
        try
        {
            var staging = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName;
            result = new PreparedReference(staging, path, lease);
            lease = null;
            result.CopyVerifiedProfile();
            return result;
        }
        catch { result?.Dispose(); throw; }
        finally { lease?.Dispose(); }
    }

    private static async Task<FileStream> AcquireAsync(string path, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33 or 11)
            {
                await Task.Delay(75, token).ConfigureAwait(false);
            }
        }
    }

    internal sealed class PreparedReference(string staging, string path, FileStream lease) : IDisposable
    {
        private FileStream? _lease = lease;
        internal string DirectoryPath => staging;
        internal bool Cached { get; private set; }
        private string StagedPath => Path.Combine(staging, Path.GetFileName(path));
        private string ChecksumPath => path + ".sha256";

        internal void CopyVerifiedProfile()
        {
            if (!File.Exists(path) || new FileInfo(ChecksumPath) is not { Exists: true, Length: 64 }) return;
            using var input = File.OpenRead(path);
            var digest = Digest(input);
            if (digest is null || File.ReadAllText(ChecksumPath) != digest) return;

            input.Position = 0;
            using (var output = File.Create(StagedPath))
                input.CopyTo(output);
            Cached = true;
            Release();
        }

        internal void Publish()
        {
            if (Cached) return;
            if (!File.Exists(StagedPath)) throw new InvalidDataException("O Fish S2 não gerou o perfil de referência.");
            string digest;
            using (var stream = File.OpenRead(StagedPath))
                digest = Digest(stream) ?? throw new InvalidDataException("O Fish S2 não gerou um perfil de voz válido.");
            File.WriteAllText(StagedPath + ".sha256", digest);
            File.Move(StagedPath, path, overwrite: true);
            File.Move(StagedPath + ".sha256", ChecksumPath, overwrite: true);
            Release();
        }

        private static string? Digest(FileStream stream)
        {
            if (stream.Length is < 44 or > 4 * 1024 * 1024) return null;
            Span<byte> magic = stackalloc byte[8];
            stream.ReadExactly(magic);
            if (!magic.SequenceEqual("S2VOICE\0"u8)) return null;
            stream.Position = 0;
            return Convert.ToHexString(SHA256.HashData(stream));
        }

        private void Release()
        {
            _lease?.Dispose();
            _lease = null;
        }

        public void Dispose()
        {
            Release();
            try { Directory.Delete(staging, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
