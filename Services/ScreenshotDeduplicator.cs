using System;
using System.Security.Cryptography;

namespace MaestriniDev.Services;

public sealed class ScreenshotDeduplicator
{
    private readonly TimeSpan _window;
    private readonly object _sync = new();
    private string? _lastProcessedHash;
    private DateTime _lastProcessedUtc;
    private string? _internalHash;
    private DateTime _internalUtc;

    public ScreenshotDeduplicator(TimeSpan? window = null)
    {
        _window = window ?? TimeSpan.FromSeconds(4);
    }

    public static string ComputeHash(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes));

    public void MarkInternalHash(string hash, DateTime? utcNow = null)
    {
        if (string.IsNullOrWhiteSpace(hash))
            return;

        var now = utcNow ?? DateTime.UtcNow;
        lock (_sync)
        {
            _internalHash = hash;
            _internalUtc = now;
        }
    }

    public bool ShouldProcess(string hash, DateTime? utcNow = null)
    {
        if (string.IsNullOrWhiteSpace(hash))
            return false;

        var now = utcNow ?? DateTime.UtcNow;
        lock (_sync)
        {
            if (string.Equals(_internalHash, hash, StringComparison.Ordinal) &&
                now - _internalUtc <= _window)
            {
                return false;
            }

            if (string.Equals(_lastProcessedHash, hash, StringComparison.Ordinal) &&
                now - _lastProcessedUtc <= _window)
            {
                return false;
            }

            _lastProcessedHash = hash;
            _lastProcessedUtc = now;
            return true;
        }
    }
}

