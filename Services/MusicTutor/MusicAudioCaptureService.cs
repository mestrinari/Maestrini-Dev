using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using MaestriniDev.Services.PetAi;
using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor;

/// <summary>
/// Captura áudio musical em 44.1 kHz, 16-bit mono PCM via NAudio sem alterar o gravador 16 kHz do Whisper.
/// </summary>
public sealed class MusicAudioCaptureService : IDisposable
{
    public const int SampleRate = 44100;
    public static readonly TimeSpan MaximumDuration = TimeSpan.FromMinutes(5);

    private readonly object _sync = new();
    private readonly Func<int, IWaveIn> _createInput;
    private readonly TimeSpan _firstBufferTimeout;
    private IWaveIn? _waveIn;
    private RecordingWaveFile? _recordingFile;
    private TaskCompletionSource<string>? _recordingStoppedTcs;
    private string? _currentOutputPath;
    private PcmRecordingLimit? _lengthLimit;
    private bool _receivedFirstBuffer;
    private bool _stopRequested;
    private bool _disposed;

    public bool IsRecording { get; private set; }
    internal bool ReachedDurationLimit => _lengthLimit?.Reached == true;
    internal Task<string>? RecordingCompletion => _recordingStoppedTcs?.Task;

    public event Action<double>? AudioLevelChanged;
    public event Action<ReadOnlyMemory<short>>? PcmFrameCaptured;

    public MusicAudioCaptureService()
        : this(deviceIndex => new WaveInEvent { DeviceNumber = deviceIndex, BufferMilliseconds = 50 }, TimeSpan.FromSeconds(3))
    {
    }

    internal MusicAudioCaptureService(Func<int, IWaveIn> createInput, TimeSpan firstBufferTimeout)
    {
        _createInput = createInput;
        _firstBufferTimeout = firstBufferTimeout;
    }

    public static IReadOnlyList<string> GetInputDevices() => AudioRecorderService.GetInputDevices();

    public void StartRecording(string outputPath, int deviceIndex = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (IsRecording)
                throw new InvalidOperationException("Já existe uma captura musical em andamento.");

            var waveIn = _createInput(deviceIndex);
            _waveIn = waveIn;
            try
            {
                waveIn.WaveFormat = new WaveFormat(SampleRate, 16, 1);
                _recordingFile = new RecordingWaveFile(outputPath, waveIn.WaveFormat);
                var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

                _currentOutputPath = outputPath;
                _recordingStoppedTcs = tcs;
                _lengthLimit = new PcmRecordingLimit(waveIn.WaveFormat, MaximumDuration);
                _receivedFirstBuffer = false;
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
                _currentOutputPath = null;
                _lengthLimit = null;
                try { CleanupRecorderHandles(); }
                catch { /* Preserva o erro original que impediu iniciar a captura. */ }
                throw;
            }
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
            if (!_receivedFirstBuffer)
            {
                _ = WatchFirstBufferAsync(waveIn, completion);
                return completion;
            }
        }

        IssueStop(waveIn);
        return completion;
    }

    private void IssueStop(IWaveIn waveIn)
    {
        try { waveIn.StopRecording(); }
        catch (Exception error) { CompleteRecording(waveIn, error); }
    }

    private async Task WatchFirstBufferAsync(IWaveIn waveIn, Task<string> completion)
    {
        try { await completion.WaitAsync(_firstBufferTimeout).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            CompleteRecording(
                waveIn,
                new TimeoutException("A interface de áudio não enviou sinal a tempo. Verifique o dispositivo e tente novamente."),
                onlyBeforeFirstBuffer: true);
        }
        catch { /* A task de conclusão já propaga o erro de parada. */ }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        double level;
        bool limitReached;
        bool deferredStop;
        short[]? pcmCopy = null;

        lock (_sync)
        {
            if (!ReferenceEquals(sender, _waveIn) || _recordingFile is null || _lengthLimit is null || e.BytesRecorded <= 0)
                return;

            var bytes = _lengthLimit.Take(e.BytesRecorded);
            if (bytes == 0)
                return;

            _recordingFile.Write(e.Buffer, bytes);
            level = ComputePeakLevel(e.Buffer, bytes);

            if (PcmFrameCaptured is not null && bytes >= 2)
            {
                var sampleCount = bytes / 2;
                pcmCopy = new short[sampleCount];
                MemoryMarshal.Cast<byte, short>(e.Buffer.AsSpan(0, sampleCount * 2)).CopyTo(pcmCopy);
            }

            limitReached = _lengthLimit.Reached;
            deferredStop = !_receivedFirstBuffer && _stopRequested;
            _receivedFirstBuffer = true;
        }

        if (pcmCopy is not null)
            PcmFrameCaptured?.Invoke(pcmCopy);

        if (deferredStop && sender is IWaveIn input)
            IssueStop(input);
        else if (limitReached && sender is IWaveIn recorder)
            _ = StopRecordingAsync(recorder);

        AudioLevelChanged?.Invoke(level);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e) => CompleteRecording(sender, e.Exception);

    private void CompleteRecording(object? sender, Exception? error, bool onlyBeforeFirstBuffer = false)
    {
        TaskCompletionSource<string>? tcs;
        string outputPath;
        lock (_sync)
        {
            if (_waveIn is null || !ReferenceEquals(sender, _waveIn) || (onlyBeforeFirstBuffer && _receivedFirstBuffer))
                return;

            try { CleanupRecorderHandles(publishRecording: error is null); }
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
            var sample = (short)(buffer[i] | (buffer[i + 1] << 8));
            var magnitude = sample == short.MinValue ? 32768 : Math.Abs(sample);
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
                try { _waveIn.StopRecording(); }
                catch { /* Melhor esforço ao descartar. */ }
            }

            var tcs = _recordingStoppedTcs;
            _recordingStoppedTcs = null;
            try { CleanupRecorderHandles(); }
            finally
            {
                IsRecording = false;
                tcs?.TrySetCanceled();
            }
        }
    }
}

