using System.IO;
using NAudio.Wave;

namespace MaestriniDev.Services.PetAi;

/// <summary>
/// Captures 16 kHz mono PCM audio from a selected microphone into a WAV file and emits normalized input levels.
/// </summary>
public sealed class AudioRecorderService : IDisposable
{
    private readonly object _sync = new();
    private WaveInEvent? _waveIn;
    private WaveFileWriter? _writer;
    private TaskCompletionSource<string>? _recordingStoppedTcs;
    private string? _currentOutputPath;
    private PcmRecordingLimit? _lengthLimit;
    private bool _stopRequested;
    private bool _disposed;

    public bool IsRecording { get; private set; }
    internal bool ReachedDurationLimit => _lengthLimit?.Reached == true;
    internal Task<string>? RecordingCompletion => _recordingStoppedTcs?.Task;

    public event Action<double>? AudioLevelChanged;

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

            var directory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var waveIn = new WaveInEvent
            {
                DeviceNumber = deviceIndex,
                WaveFormat = new WaveFormat(16000, 16, 1)
            };

            WaveFileWriter? writer = null;
            try
            {
                writer = new WaveFileWriter(outputPath, waveIn.WaveFormat);
                var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

                _waveIn = waveIn;
                _writer = writer;
                _currentOutputPath = outputPath;
                _recordingStoppedTcs = tcs;
                _lengthLimit = new PcmRecordingLimit(waveIn.WaveFormat, PreparedWaveInput.MaximumDuration);
                _stopRequested = false;

                waveIn.DataAvailable += OnDataAvailable;
                waveIn.RecordingStopped += OnRecordingStopped;

                IsRecording = true;
                waveIn.StartRecording();
            }
            catch
            {
                IsRecording = false;
                _recordingStoppedTcs = null;
                _writer = null;
                _waveIn = null;
                writer?.Dispose();
                waveIn.Dispose();
                throw;
            }
        }
    }

    public Task<string> StopRecordingAsync() => StopRecordingAsync(expected: null);

    private Task<string> StopRecordingAsync(WaveInEvent? expected)
    {
        TaskCompletionSource<string>? tcs;
        WaveInEvent? waveIn;
        string fallbackPath;

        lock (_sync)
        {
            if (!IsRecording || _waveIn is null || _stopRequested ||
                (expected is not null && !ReferenceEquals(expected, _waveIn)))
                return _recordingStoppedTcs?.Task ?? Task.FromResult(_currentOutputPath ?? string.Empty);

            _stopRequested = true;
            waveIn = _waveIn;
            tcs = _recordingStoppedTcs;
            fallbackPath = _currentOutputPath ?? string.Empty;
        }

        try { waveIn.StopRecording(); }
        catch (Exception error) { OnRecordingStopped(waveIn, new StoppedEventArgs(error)); }
        return tcs?.Task ?? Task.FromResult(fallbackPath);
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        double level;
        bool limitReached;
        lock (_sync)
        {
            if (!ReferenceEquals(sender, _waveIn) || _writer is null || _lengthLimit is null || e.BytesRecorded <= 0)
                return;

            int bytes = _lengthLimit.Take(e.BytesRecorded);
            if (bytes == 0)
                return;

            _writer.Write(e.Buffer, 0, bytes);
            level = ComputePeakLevel(e.Buffer, bytes);
            limitReached = _lengthLimit.Reached;
        }

        if (limitReached && sender is WaveInEvent recorder)
            _ = StopRecordingAsync(recorder);
        AudioLevelChanged?.Invoke(level);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        TaskCompletionSource<string>? tcs;
        string outputPath;
        var error = e.Exception;

        lock (_sync)
        {
            if (!ReferenceEquals(sender, _waveIn))
                return;

            try { CleanupRecorderHandles(); }
            catch (Exception cleanupError) { error ??= cleanupError; }
            IsRecording = false;
            tcs = _recordingStoppedTcs;
            outputPath = _currentOutputPath ?? string.Empty;
        }

        if (error is not null)
            tcs?.TrySetException(error);
        else
            tcs?.TrySetResult(outputPath);

        AudioLevelChanged?.Invoke(0);
    }

    private void CleanupRecorderHandles()
    {
        var waveIn = _waveIn;
        var writer = _writer;
        _waveIn = null;
        _writer = null;
        try
        {
            if (waveIn is not null)
            {
                waveIn.DataAvailable -= OnDataAvailable;
                waveIn.RecordingStopped -= OnRecordingStopped;
                waveIn.Dispose();
            }
        }
        finally
        {
            writer?.Dispose();
        }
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
        TaskCompletionSource<string>? tcs;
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

            CleanupRecorderHandles();
            IsRecording = false;
            tcs = _recordingStoppedTcs;
            _recordingStoppedTcs = null;
        }

        tcs?.TrySetCanceled();
    }
}

