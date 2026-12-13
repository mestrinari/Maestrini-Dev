using System.IO;
using System.Text;

namespace MaestriniDev.Services.PetAi;

internal sealed record PetSpeechIdentity(PetVoiceEngine Engine, string VoiceId, string Prompt, Guid TurnId, long Revision);

// Playback and export can read independently. The backing WAV lives until the last reader closes.
internal sealed class PetSpeechArtifact(Stream wave, PetSpeechIdentity identity) : IDisposable
{
    internal const int MaximumWaveBytes = 64 * 1024 * 1024;
    internal const int MemoryThreshold = 1024 * 1024;
    private readonly object _sync = new();
    private int _readers;
    private bool _disposed;
    internal PetSpeechIdentity Identity { get; } = identity;
    internal string Prompt => Identity.Prompt;

    internal static Stream CreateBuffer(long? expectedSize) => expectedSize is >= 0 and <= MemoryThreshold
        ? new MemoryStream((int)expectedSize.Value)
        : new FileStream(Path.Combine(Path.GetTempPath(), $"panda-speech-{Guid.NewGuid():N}.wav"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536,
            FileOptions.DeleteOnClose | FileOptions.Asynchronous);

    internal Stream OpenWave()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _readers++;
            return new Reader(this);
        }
    }

    private void ReleaseReader()
    {
        lock (_sync)
            if (--_readers == 0 && _disposed)
                wave.Dispose();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_readers == 0) wave.Dispose();
        }
    }

    private sealed class Reader(PetSpeechArtifact owner) : Stream
    {
        private bool _closed;
        public override bool CanRead => !_closed;
        public override bool CanSeek => !_closed;
        public override bool CanWrite => false;
        public override long Length => owner.GetLength();
        public override long Position { get; set; }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            var read = owner.Read(Position, buffer);
            Position += read;
            return read;
        }
        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => Position + offset,
            SeekOrigin.End => Length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing && !_closed)
            {
                _closed = true;
                owner.ReleaseReader();
            }
            base.Dispose(disposing);
        }
    }

    private long GetLength() { lock (_sync) return wave.Length; }
    private int Read(long position, Span<byte> buffer)
    {
        lock (_sync)
        {
            wave.Position = position;
            return wave.Read(buffer);
        }
    }
}

internal static class PetSpeechExport
{
    internal static Task WritePromptAsync(string destination, string prompt, CancellationToken token = default) =>
        PublishAsync(destination, (target, ct) => target.WriteAsync(Encoding.UTF8.GetBytes(prompt), ct).AsTask(), token);

    internal static Task WriteWaveAsync(string destination, Stream wave, CancellationToken token = default) =>
        PublishAsync(destination, (target, ct) => wave.CopyToAsync(target, ct), token);

    private static async Task PublishAsync(string destination, Func<Stream, CancellationToken, Task> write, CancellationToken token)
    {
        var pending = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!, $".fish-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var target = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
                await write(target, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(pending, destination, overwrite: true);
        }
        finally
        {
            try { File.Delete(pending); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
