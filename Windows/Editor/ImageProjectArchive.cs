using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MaestriniDev.Services;

namespace MaestriniDev.Windows;

internal static class ImageProjectArchive
{
    public const string ManifestName = "manifest.json";
    public const int MaximumManifestBytes = 32 * 1024 * 1024;
    public const long MaximumExpandedBytes = 256L * 1024 * 1024;
    private const int MaximumEntries = 10002;
    private static readonly string LockDirectory = Path.Combine(Path.GetTempPath(), "MaestriniDev", "ImageEditor");

    public static string? GetFileRevision(string path)
    {
        try { return NoteFileStore.GetVersion(path); }
        catch (DirectoryNotFoundException) { return null; }
    }

    public static string Save(string path, string? expectedRevision, Action<Stream> write)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        if (expectedRevision is null)
            Directory.CreateDirectory(directory);
        else if (!Directory.Exists(directory))
            throw new NoteFileConflictException();

        var lockKey = OperatingSystem.IsWindows() ? fullPath.ToUpperInvariant() : fullPath;
        var lockName = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(lockKey)));
        return new NoteFileStore(LockDirectory, lockName).Save(fullPath, expectedRevision, write);
    }

    public static string AssetName(string key) => $"assets/{key}.png";

    public static Dictionary<string, ZipArchiveEntry> Index(ZipArchive archive)
    {
        if (archive.Entries.Count > MaximumEntries)
            throw new InvalidDataException("Projeto contém entradas demais.");

        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long expandedBytes = 0;
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName;
            if (name != ManifestName && !IsAssetName(name))
                throw new InvalidDataException("Projeto contém um caminho inválido.");
            if (!entries.TryAdd(name, entry))
                throw new InvalidDataException("Projeto contém entradas duplicadas.");

            if (entry.Length < 0 || entry.Length > MaximumExpandedBytes - expandedBytes)
                throw new InvalidDataException("Projeto excede o limite de 256 MiB descompactados.");
            expandedBytes += entry.Length;
            if (name == ManifestName && entry.Length > MaximumManifestBytes)
                throw new InvalidDataException("Manifesto excede o limite de 32 MiB.");
        }

        if (!entries.ContainsKey(ManifestName))
            throw new InvalidDataException("Manifesto não encontrado.");

        return entries;
    }

    private static bool IsAssetName(string name)
    {
        const string prefix = "assets/";
        const string suffix = ".png";
        if (name.Length != prefix.Length + 64 + suffix.Length ||
            !name.StartsWith(prefix, StringComparison.Ordinal) ||
            !name.EndsWith(suffix, StringComparison.Ordinal))
            return false;

        return IsAssetKey(name.AsSpan(prefix.Length, 64));
    }

    public static bool IsAssetKey(ReadOnlySpan<char> key)
    {
        if (key.Length != 64)
            return false;

        foreach (char character in key)
        {
            if (!char.IsAsciiHexDigit(character))
                return false;
        }

        return true;
    }

    public static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return ReadExactEntry(stream, checked((int)entry.Length));
    }

    internal static byte[] ReadExactEntry(Stream stream, int length)
    {
        var bytes = GC.AllocateUninitializedArray<byte>(length);
        try
        {
            stream.ReadExactly(bytes);
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException("Uma entrada do projeto está incompleta.", error);
        }

        if (stream.ReadByte() != -1)
            throw new InvalidDataException("Uma entrada do projeto excede o tamanho declarado.");

        return bytes;
    }
}
