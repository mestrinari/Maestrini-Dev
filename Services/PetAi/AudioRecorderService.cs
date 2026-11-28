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
    private bool _disposed;

    public bool IsRecording { get; private set; }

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
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        lock (_sync)
        {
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

    public Task<string> StopRecordingAsync()
    {
        TaskCompletionSource<string>? tcs;
        WaveInEvent? waveIn;
        string fallbackPath;

        lock (_sync)
        {
            if (!IsRecording || _waveIn is null)
                return _recordingStoppedTcs?.Task ?? Task.FromResult(_currentOutputPath ?? string.Empty);

            waveIn = _waveIn;
            tcs = _recordingStoppedTcs;
            fallbackPath = _currentOutputPath ?? string.Empty;
        }

        waveIn.StopRecording();
        return tcs?.Task ?? Task.FromResult(fallbackPath);
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        double level;
        lock (_sync)
        {
            if (_writer is null || e.BytesRecorded <= 0)
                return;

            _writer.Write(e.Buffer, 0, e.BytesRecorded);
            level = ComputePeakLevel(e.Buffer, e.BytesRecorded);
        }

        AudioLevelChanged?.Invoke(level);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        TaskCompletionSource<string>? tcs;
        string outputPath;

        lock (_sync)
        {
            CleanupRecorderHandles();
            IsRecording = false;
            tcs = _recordingStoppedTcs;
            outputPath = _currentOutputPath ?? string.Empty;
        }

        AudioLevelChanged?.Invoke(0);

        if (tcs is null)
            return;

        if (e.Exception is not null)
            tcs.TrySetException(e.Exception);
        else
            tcs.TrySetResult(outputPath);
    }

    private void CleanupRecorderHandles()
    {
        if (_waveIn is not null)
        {
            _waveIn.DataAvailable -= OnDataAvailable;
            _waveIn.RecordingStopped -= OnRecordingStopped;
            _waveIn.Dispose();
            _waveIn = null;
        }

        if (_writer is not null)
        {
            _writer.Dispose();
            _writer = null;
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

