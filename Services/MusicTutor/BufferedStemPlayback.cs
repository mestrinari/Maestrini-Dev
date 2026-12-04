using System.Diagnostics;
using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor;

// One producer and one device reader. The device callback only copies ready samples.
internal sealed class BufferedStemPlayback : ISampleProvider, IAsyncDisposable
{
    private readonly ISampleProvider _source;
    private readonly float[] _ring;
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _producer;
    private long _read;
    private long _written;
    private long _missing;
    private long _underruns;
    private long _maxCallback;
    private long _maxFill;
    private volatile bool _finished;
    private Exception? _error;

    internal BufferedStemPlayback(ISampleProvider source, int bufferMilliseconds = 200)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bufferMilliseconds);
        _source = source;
        _ring = new float[Math.Max(1, source.WaveFormat.SampleRate * bufferMilliseconds / 1000)
            * source.WaveFormat.Channels];
        _producer = Task.Run(FillAsync);
    }

    public WaveFormat WaveFormat => _source.WaveFormat;
    internal Task Ready => _ready.Task;
    internal long PlayedFrames => Volatile.Read(ref _read) / WaveFormat.Channels;
    internal int BufferedFrames => (int)Math.Max(0, Volatile.Read(ref _written) - Volatile.Read(ref _read))
        / WaveFormat.Channels;
    internal Exception? Error => Volatile.Read(ref _error);
    internal (long Count, double MissingMs, double PeakCallbackMs, double PeakFillMs) Diagnostics =>
        (Interlocked.Read(ref _underruns),
            Interlocked.Read(ref _missing) * 1000d / WaveFormat.SampleRate / WaveFormat.Channels,
            Stopwatch.GetElapsedTime(0, Interlocked.Read(ref _maxCallback)).TotalMilliseconds,
            Stopwatch.GetElapsedTime(0, Interlocked.Read(ref _maxFill)).TotalMilliseconds);

    public int Read(float[] buffer, int offset, int count)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            var read = _read;
            var finished = _finished;
            var available = (int)Math.Min(count, Volatile.Read(ref _written) - read);
            if (available < count && !finished && _finished)
            {
                finished = true;
                available = (int)Math.Min(count, Volatile.Read(ref _written) - read);
            }
            var from = (int)(read % _ring.Length);
            var first = Math.Min(available, _ring.Length - from);
            // NAudio's adapter can expose a byte array through its float[] view.
            Buffer.BlockCopy(_ring, from * sizeof(float), buffer, offset * sizeof(float), first * sizeof(float));
            Buffer.BlockCopy(_ring, 0, buffer, (offset + first) * sizeof(float), (available - first) * sizeof(float));
            Volatile.Write(ref _read, read + available);
            if (available == count || finished) return available;

            for (var i = offset + available; i < offset + count; i++)
                buffer[i] = 0;
            Interlocked.Increment(ref _underruns);
            Interlocked.Add(ref _missing, count - available);
            return count;
        }
        finally { RecordMaximum(ref _maxCallback, Stopwatch.GetTimestamp() - start); }
    }

    private async Task FillAsync()
    {
        var token = _stop.Token;
        var channels = WaveFormat.Channels;
        var blockSize = Math.Max(1, WaveFormat.SampleRate / 100) * channels;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var written = _written;
                var free = _ring.Length - (written - Volatile.Read(ref _read));
                if (free < Math.Min(blockSize, _ring.Length))
                {
                    _ready.TrySetResult();
                    await Task.Delay(3, token).ConfigureAwait(false);
                    continue;
                }

                var to = (int)(written % _ring.Length);
                var count = (int)Math.Min(Math.Min(blockSize, free), _ring.Length - to);
                var started = Stopwatch.GetTimestamp();
                var filled = _source.Read(_ring, to, count);
                RecordMaximum(ref _maxFill, Stopwatch.GetTimestamp() - started);
                if (filled == 0) break;
                Volatile.Write(ref _written, written + filled);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            Volatile.Write(ref _error, error);
            _ready.TrySetException(error);
        }
        finally
        {
            _finished = true;
            _ready.TrySetResult();
        }
    }

    internal static void RecordMaximum(ref long target, long value)
    {
        var old = Interlocked.Read(ref target);
        while (value > old)
        {
            var seen = Interlocked.CompareExchange(ref target, value, old);
            if (seen == old) break;
            old = seen;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _producer.ConfigureAwait(false);
        _stop.Dispose();
    }
}
