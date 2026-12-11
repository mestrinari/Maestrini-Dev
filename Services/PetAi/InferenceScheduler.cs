namespace MaestriniDev.Services.PetAi;

internal sealed class InferenceRejectedException(string reason, string message) : InvalidOperationException(message)
{
    internal string Reason { get; } = reason;
}

internal sealed class InferenceScheduler(int maximumParallel, int maximumQueued, bool rejectWhenBusy,
    long minimumFreeBytes = 0, Func<long?>? availableMemory = null)
{
    private readonly SemaphoreSlim _slots = new(maximumParallel, maximumParallel);
    private int _waiting;
    private static readonly Lazy<InferenceScheduler> Configured = new(() => Read(Environment.GetEnvironmentVariable));
    internal static InferenceScheduler Shared => Configured.Value;

    internal static InferenceScheduler Read(Func<string, string?> environment)
    {
        int Number(string name, int fallback, int min, int max)
        {
            var value = environment(name);
            if (value is null)
                return fallback;
            if (int.TryParse(value, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var number) && number >= min && number <= max)
                return number;
            throw new InvalidOperationException($"{name} deve estar entre {min} e {max}.");
        }

        var reject = environment("MAESTRINI_INFERENCE_QUEUE_POLICY") switch
        {
            null or "wait" => false,
            "reject" => true,
            _ => throw new InvalidOperationException("MAESTRINI_INFERENCE_QUEUE_POLICY deve ser wait ou reject.")
        };
        return new(Number("MAESTRINI_INFERENCE_MAX_PARALLEL", 2, 1, 16),
            Number("MAESTRINI_INFERENCE_MAX_QUEUED", 16, 0, 128), reject,
            Number("MAESTRINI_INFERENCE_MIN_FREE_MIB", 0, 0, 1048576) * 1024L * 1024, InferenceRun.AvailableMemoryBytes);
    }

    internal async Task<IDisposable> AcquireAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!_slots.Wait(0))
        {
            if (rejectWhenBusy)
                throw new InferenceRejectedException("busy", "Os recursos de inferência estão ocupados. Tente novamente.");
            if (Interlocked.Increment(ref _waiting) > maximumQueued)
            {
                Interlocked.Decrement(ref _waiting);
                throw new InferenceRejectedException("queueFull", "A fila de inferência está cheia. Tente novamente.");
            }
            try { await _slots.WaitAsync(token).ConfigureAwait(false); }
            finally { Interlocked.Decrement(ref _waiting); }
        }
        try
        {
            token.ThrowIfCancellationRequested();
            if (minimumFreeBytes > 0 && availableMemory?.Invoke() is { } available && available < minimumFreeBytes)
                throw new InferenceRejectedException("lowMemory", "A memória física disponível está abaixo da reserva de inferência.");
            return new Lease(_slots);
        }
        catch
        {
            _slots.Release();
            throw;
        }
    }

    private sealed class Lease(SemaphoreSlim semaphore) : IDisposable
    {
        private SemaphoreSlim? _semaphore = semaphore;
        public void Dispose() => Interlocked.Exchange(ref _semaphore, null)?.Release();
    }
}
