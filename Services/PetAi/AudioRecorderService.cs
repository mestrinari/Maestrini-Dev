using NAudio.Wave;

namespace MaestriniDev.Services.PetAi;

/// <summary>
/// Captures 16 kHz mono PCM audio from a selected microphone into a WAV file and emits normalized input levels.
/// </summary>
public sealed class AudioRecorderService : IDisposable
{
    private readonly object _sync = new();
    private readonly Func<int, IWaveIn> _createInput;
    private readonly TimeSpan _firstBufferTimeout;
    private readonly TimeSpan _stopConfirmationTimeout;
    private IWaveIn? _waveIn;
    private RecordingWaveFile? _recordingFile;
    private TaskCompletionSource<string>? _recordingStoppedTcs;
    private string? _currentOutputPath;
    private PcmRecordingLimit? _lengthLimit;
    private bool _receivedFirstBuffer;
    private bool _stopRequested;
    private bool _abortRequested;
    private bool _disposed;

    public bool IsRecording { get; private set; }
    public bool IsPaused { get; private set; }
    internal bool ReachedDurationLimit => _lengthLimit?.Reached == true;
    internal Task<string>? RecordingCompletion => _recordingStoppedTcs?.Task;

    public event Action<double>? AudioLevelChanged;

    public AudioRecorderService() : this(deviceIndex => new WaveInEvent { DeviceNumber = deviceIndex },
        firstBufferTimeout: TimeSpan.FromSeconds(3), stopConfirmationTimeout: TimeSpan.FromSeconds(3))
    {
    }

    internal AudioRecorderService(Func<int, IWaveIn> createInput, TimeSpan firstBufferTimeout,
        TimeSpan stopConfirmationTimeout)
    {
        _createInput = createInput;
        _firstBufferTimeout = firstBufferTimeout;
        _stopConfirmationTimeout = stopConfirmationTimeout;
    }

    public static IReadOnlyList<string> GetInputDevices()
    {
        var count = WaveInEvent.DeviceCount;
        var devices = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var caps = WaveInEvent.GetCapabilities(i);
            var name = string.IsNullOrWhiteSpace(caps.ProductName)
                ? $"Microfone {i + 1}"
                : caps.ProductName.Trim();
            devices.Add(name);
        }

        return devices;
    }

    public void StartRecording(string outputPath, int deviceIndex = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (IsRecording)
                throw new InvalidOperationException("Já existe uma gravação em andamento.");

            var waveIn = _createInput(deviceIndex);
            _waveIn = waveIn;
            try
            {
                waveIn.WaveFormat = new WaveFormat(16000, 16, 1);
                _recordingFile = new RecordingWaveFile(outputPath, waveIn.WaveFormat);
                var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

                _currentOutputPath = outputPath;
                _recordingStoppedTcs = tcs;
                _lengthLimit = new PcmRecordingLimit(waveIn.WaveFormat, PreparedWaveInput.MaximumDuration);
                _receivedFirstBuffer = false;
                _stopRequested = false;
                _abortRequested = false;
                IsPaused = false;

                waveIn.DataAvailable += OnDataAvailable;
                waveIn.RecordingStopped += OnRecordingStopped;

                IsRecording = true;
                waveIn.StartRecording();
            }
            catch
            {
                IsRecording = false;
                IsPaused = false;
                _abortRequested = false;
                _recordingStoppedTcs = null;
                _currentOutputPath = null;
                _lengthLimit = null;
                try { CleanupRecorderHandles(); }
                catch (Exception) { /* Preserve the error that prevented the recording from starting. */ }
                throw;
            }
        }
    }

    public bool PauseRecording()
    {
        lock (_sync)
        {
            if (!IsRecording || _stopRequested || IsPaused)
                return false;

            IsPaused = true;
        }

        AudioLevelChanged?.Invoke(0);
        return true;
    }

    public bool ResumeRecording()
    {
        lock (_sync)
        {
            if (!IsRecording || _stopRequested || !IsPaused)
                return false;

            IsPaused = false;
            return true;
        }
    }

    public async Task AbortRecordingAsync()
    {
        Task<string>? completion;
        IWaveIn? waveIn = null;

        lock (_sync)
        {
            if (!IsRecording || _waveIn is null)
                return;

            completion = _recordingStoppedTcs?.Task;
            if (!_stopRequested)
            {
                _stopRequested = true;
                _abortRequested = true;
                IsPaused = false;
                if (!_receivedFirstBuffer)
                {
                    if (completion is not null)
                        _ = WatchStopAsync(_waveIn, completion, waitingForFirstBuffer: true);
                }
                else
                {
                    waveIn = _waveIn;
                }
            }
        }

        if (waveIn is not null && completion is not null)
            IssueStop(waveIn, completion);

        if (completion is not null)
        {
            try { await completion.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
    }

    public Task<string> StopRecordingAsync() => StopRecordingAsync(expected: null);

    private Task<string> StopRecordingAsync(IWaveIn? expected)
    {
        Task<string> completion;
        IWaveIn waveIn;

        lock (_sync)
        {
            completion = _recordingStoppedTcs?.Task ?? Task.FromResult(_currentOutputPath ?? string.Empty);
            if (!IsRecording || _waveIn is null || _stopRequested ||
                (expected is not null && !ReferenceEquals(expected, _waveIn)))
                return completion;

            _stopRequested = true;
            waveIn = _waveIn;
            // WaveInEvent 2.2.1 can overwrite an early stop when its worker enters Capturing.
            if (!_receivedFirstBuffer)
            {
                _ = WatchStopAsync(waveIn, completion, waitingForFirstBuffer: true);
                return completion;
            }
        }

        IssueStop(waveIn, completion);
        return completion;
    }

    private void IssueStop(IWaveIn waveIn, Task<string> completion)
    {
        try
        {
            waveIn.StopRecording();
            _ = WatchStopAsync(waveIn, completion, waitingForFirstBuffer: false);
        }
        catch (Exception error) { CompleteRecording(waveIn, error); }
    }

    private async Task WatchStopAsync(IWaveIn waveIn, Task<string> completion, bool waitingForFirstBuffer)
    {
        var timeout = waitingForFirstBuffer ? _firstBufferTimeout : _stopConfirmationTimeout;
        try { await completion.WaitAsync(timeout).ConfigureAwait(false); }
        catch (TimeoutException) when (!completion.IsCompleted)
        {
            var message = waitingForFirstBuffer
                ? "O microfone não enviou áudio a tempo. Tente gravar novamente."
                : "O microfone não confirmou a parada a tempo. Tente gravar novamente.";
            CompleteRecording(waveIn, new TimeoutException(message), onlyBeforeFirstBuffer: waitingForFirstBuffer);
        }
        catch (Exception) { /* The completion task already carries the result of stopping. */ }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        double level = 0;
        var emitLevel = false;
        var limitReached = false;
        Task<string>? deferredStop;
        lock (_sync)
        {
            if (!ReferenceEquals(sender, _waveIn) || _recordingFile is null || _lengthLimit is null || e.BytesRecorded <= 0)
                return;

            deferredStop = !_receivedFirstBuffer && _stopRequested ? _recordingStoppedTcs?.Task : null;
            _receivedFirstBuffer = true;

            if (!IsPaused && !_abortRequested)
            {
                int bytes = _lengthLimit.Take(e.BytesRecorded);
                if (bytes > 0)
                {
                    _recordingFile.Write(e.Buffer, bytes);
                    level = ComputePeakLevel(e.Buffer, bytes);
                    emitLevel = true;
                }
                limitReached = _lengthLimit.Reached;
            }
        }

        if (deferredStop is not null && sender is IWaveIn input)
            IssueStop(input, deferredStop);
        else if (limitReached && sender is IWaveIn recorder)
            _ = StopRecordingAsync(recorder);
        if (emitLevel)
            AudioLevelChanged?.Invoke(level);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e) => CompleteRecording(sender, e.Exception);

    private void CompleteRecording(object? sender, Exception? error, bool onlyBeforeFirstBuffer = false)
    {
        TaskCompletionSource<string>? tcs;
        string outputPath;
        bool aborted;
        lock (_sync)
        {
            if (_waveIn is null || !ReferenceEquals(sender, _waveIn) || (onlyBeforeFirstBuffer && _receivedFirstBuffer))
                return;

            aborted = _abortRequested;
            try { CleanupRecorderHandles(publishRecording: !aborted && error is null); }
            catch (Exception cleanupError) { error ??= cleanupError; }
            IsRecording = false;
            IsPaused = false;
            _abortRequested = false;
            tcs = _recordingStoppedTcs;
            outputPath = _currentOutputPath ?? string.Empty;
        }

        if (aborted)
            tcs?.TrySetCanceled();
        else if (error is not null)
            tcs?.TrySetException(error);
        else
            tcs?.TrySetResult(outputPath);

        AudioLevelChanged?.Invoke(0);
    }

    private void CleanupRecorderHandles(bool publishRecording = false)
    {
        var waveIn = _waveIn;
        using var recording = _recordingFile;
        _waveIn = null;
        _recordingFile = null;
        if (waveIn is not null)
        {
            waveIn.DataAvailable -= OnDataAvailable;
            waveIn.RecordingStopped -= OnRecordingStopped;
            waveIn.Dispose();
        }

        if (publishRecording)
            recording?.Publish();
    }

    private static double ComputePeakLevel(byte[] buffer, int bytesRecorded)
    {
        var maxSample = 0;
        for (var i = 0; i + 1 < bytesRecorded; i += 2)
        {
            short sample = (short)(buffer[i] | (buffer[i + 1] << 8));
            int magnitude = sample == short.MinValue ? 32768 : Math.Abs(sample);
            if (magnitude > maxSample)
                maxSample = magnitude;
        }

        return Math.Min(1.0, maxSample / 32768.0);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
            if (IsRecording && _waveIn is not null)
            {
                try
                {
                    _waveIn.StopRecording();
                }
                catch
                {
                    // Best-effort stop during disposal.
                }
            }

            var tcs = _recordingStoppedTcs;
            _recordingStoppedTcs = null;
            try { CleanupRecorderHandles(); }
            finally
            {
                IsRecording = false;
                IsPaused = false;
                _abortRequested = false;
                tcs?.TrySetCanceled();
            }
        }
    }
}

