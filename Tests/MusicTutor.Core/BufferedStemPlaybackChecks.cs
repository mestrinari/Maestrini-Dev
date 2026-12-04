using MaestriniDev.Services.MusicTutor;
using NAudio.Wave;

internal static class BufferedStemPlaybackChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        await using (var source = new BufferedStemPlayback(new TestSamples([1, 2, 3, 4])))
        {
            await source.Ready.WaitAsync(TimeSpan.FromSeconds(5));
            var samples = new float[6];
            check(source.Read(samples, 1, 5) == 4 && samples.SequenceEqual([0, 1, 2, 3, 4, 0])
                && source.PlayedFrames == 2 && source.Diagnostics.Count == 0 && source.Read(samples, 0, 6) == 0,
                "Buffered playback drains a short source in order and ends without reporting an underrun");
        }

        using (var allowRead = new ManualResetEventSlim())
        {
            var samples = new float[8];
            await using var source = new BufferedStemPlayback(new TestSamples([1, 2, 3, 4], allowRead));
            try
            {
                Array.Fill(samples, 9);
                check(source.Read(samples, 2, 4) == 4 && samples.SequenceEqual([9, 9, 0, 0, 0, 0, 9, 9])
                    && source.Diagnostics.Count == 1 && source.Diagnostics.MissingMs > 0 && source.PlayedFrames == 0,
                    "A stalled producer fills the device request with silence without moving the media position");
            }
            finally { allowRead.Set(); }

            await source.Ready.WaitAsync(TimeSpan.FromSeconds(5));
            check(source.Read(samples, 0, 4) == 4 && samples.Take(4).SequenceEqual([1, 2, 3, 4]),
                "Buffered playback resumes from the same audio frame after a stall");
        }

        using (var allowRead = new ManualResetEventSlim())
        {
            await using var source = new BufferedStemPlayback(new TestSamples([0.25f, -0.5f], allowRead));
            var device = source.ToWaveProvider();
            var bytes = Enumerable.Repeat((byte)0xA5, 16).ToArray();
            try
            {
                check(device.Read(bytes, 4, 8) == 8
                    && bytes.Take(4).All(value => value == 0xA5)
                    && bytes.Skip(4).Take(8).All(value => value == 0)
                    && bytes.Skip(12).All(value => value == 0xA5),
                    "The NAudio device adapter inserts silence at the requested byte offset during an underrun");
            }
            finally { allowRead.Set(); }

            await source.Ready.WaitAsync(TimeSpan.FromSeconds(5));
            check(device.Read(bytes, 4, 8) == 8 && BitConverter.ToSingle(bytes, 4) == 0.25f
                && BitConverter.ToSingle(bytes, 8) == -0.5f
                && bytes.Take(4).All(value => value == 0xA5) && bytes.Skip(12).All(value => value == 0xA5),
                "The NAudio device adapter receives intact float samples through its byte-backed buffer");
        }

        var large = Enumerable.Range(1, 1600).Select(i => (float)i).ToArray();
        await using var wrapped = new BufferedStemPlayback(new TestSamples(large), bufferMilliseconds: 100);
        await wrapped.Ready.WaitAsync(TimeSpan.FromSeconds(5));
        var first = new float[800];
        check(wrapped.Read(first, 0, first.Length) == 800 && first.SequenceEqual(large.Take(800)),
            "A filled buffer returns the first half of a longer source in order");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (wrapped.BufferedFrames < 400)
            await Task.Delay(5, timeout.Token);
        check(wrapped.Read(first, 0, first.Length) == 800 && first.SequenceEqual(large.Skip(800)),
            "The producer wraps around the fixed buffer without overwriting unread audio");

        await using var broken = new BufferedStemPlayback(new FailingSource());
        try
        {
            await broken.Ready.WaitAsync(TimeSpan.FromSeconds(5));
            throw new InvalidOperationException("Expected the producer to report its error.");
        }
        catch (IOException error)
        {
            check(ReferenceEquals(error, broken.Error), "A source failure during priming is reported to the transport");
        }

        var eofUnderruns = 0L;
        for (var cycle = 0; cycle < 15; cycle++)
        {
            await using var cycleSource = new BufferedStemPlayback(new TestSamples(Enumerable.Repeat(0.1f, 80).ToArray()), bufferMilliseconds: 40);
            await cycleSource.Ready.WaitAsync(TimeSpan.FromSeconds(5));
            var drain = new float[64];
            while (cycleSource.Read(drain, 0, drain.Length) > 0) { }
            eofUnderruns += cycleSource.Diagnostics.Count;
        }
        check(eofUnderruns == 0, "Short playback cycles reaching EOF report zero false underruns");
    }

    private sealed class FailingSource : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(4000, 2);
        public int Read(float[] buffer, int offset, int count) => throw new IOException("Read failed.");
    }

    private sealed class TestSamples(float[] samples, ManualResetEventSlim? gate = null) : ISampleProvider
    {
        private int _position;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(4000, 2);

        public int Read(float[] buffer, int offset, int count)
        {
            gate?.Wait(TimeSpan.FromSeconds(5));
            var read = Math.Min(count, samples.Length - _position);
            Array.Copy(samples, _position, buffer, offset, read);
            _position += read;
            return read;
        }
    }
}
