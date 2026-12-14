using System;
using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor;

/// <summary>
/// Sessão de monitoramento ao vivo sem gravação em disco, alimentando o afinador visual em &lt; 50 ms.
/// </summary>
public sealed class LiveGuitarTunerSession : IDisposable
{
    public const int SampleRate = 44100;
    public const int WindowSamples = 4096;

    private readonly object _sync = new();
    private readonly float[] _ringBuffer = new float[WindowSamples];
    private readonly float[] _analysisWindow = new float[WindowSamples];
    private readonly PitchSmoother _smoother = new(capacity: 4);
    private IWaveIn? _waveIn;
    private int _ringWritePos;
    private int _filledSamples;
    private bool _disposed;
    private double _rmsGate = 0.008;

    public bool IsRunning { get; private set; }
    private volatile string? _expectedString;
    public string? ExpectedString
    {
        get => _expectedString;
        set => _expectedString = value;
    }

    public event Action<double>? LevelChanged;
    public event Action<TuningDeviationResult?>? ReadingUpdated;

    public void Start(int deviceIndex = 0, double rmsGate = 0.008)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (IsRunning)
                return;

            if (!double.IsFinite(rmsGate) || rmsGate is < 0.001 or > 0.1)
                throw new ArgumentOutOfRangeException(nameof(rmsGate));
            _rmsGate = rmsGate;

            var waveIn = new WaveInEvent
            {
                DeviceNumber = deviceIndex,
                WaveFormat = new WaveFormat(SampleRate, 16, 1),
                BufferMilliseconds = 45
            };
            _waveIn = waveIn;
            _ringWritePos = 0;
            _filledSamples = 0;
            _smoother.Reset();

            waveIn.DataAvailable += OnDataAvailable;
            waveIn.RecordingStopped += OnRecordingStopped;

            try
            {
                IsRunning = true;
                waveIn.StartRecording();
            }
            catch
            {
                IsRunning = false;
                Cleanup();
                throw;
            }
        }
    }

    public void Stop()
    {
        IWaveIn? waveIn;
        lock (_sync)
        {
            if (!IsRunning || _waveIn is null)
                return;
            waveIn = _waveIn;
            _waveIn = null;
            IsRunning = false;
        }

        try { waveIn.StopRecording(); }
        catch { /* Melhor esforço ao interromper captura ao vivo. */ }
        finally
        {
            DisposeWaveIn(waveIn);
            LevelChanged?.Invoke(0);
            ReadingUpdated?.Invoke(null);
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        RealtimePitchReading? smoothed;
        double peakLevel;
        string? expected;

        lock (_sync)
        {
            if (!IsRunning || !ReferenceEquals(sender, _waveIn) || e.BytesRecorded < 2)
                return;

            double maxSample = 0;
            for (var i = 0; i + 1 < e.BytesRecorded; i += 2)
            {
                var sampleInt = (short)(e.Buffer[i] | (e.Buffer[i + 1] << 8));
                var sample = sampleInt / 32768f;
                var abs = Math.Abs(sample);
                if (abs > maxSample)
                    maxSample = abs;

                _ringBuffer[_ringWritePos] = sample;
                _ringWritePos = (_ringWritePos + 1) % WindowSamples;
                if (_filledSamples < WindowSamples)
                    _filledSamples++;
            }

            peakLevel = Math.Min(1.0, maxSample);
            if (_filledSamples < WindowSamples)
            {
                smoothed = null;
            }
            else
            {
                var firstLen = WindowSamples - _ringWritePos;
                Array.Copy(_ringBuffer, _ringWritePos, _analysisWindow, 0, firstLen);
                if (_ringWritePos > 0)
                    Array.Copy(_ringBuffer, 0, _analysisWindow, firstLen, _ringWritePos);

                var detected = RealtimePitchDetector.Detect(_analysisWindow, SampleRate, rmsGate: _rmsGate);
                smoothed = _smoother.Push(detected);
            }

            expected = ExpectedString;
        }

        LevelChanged?.Invoke(peakLevel);
        if (smoothed is not null)
            ReadingUpdated?.Invoke(GuitarTuningCalculator.Evaluate(smoothed.Hz, smoothed.Confidence, expected));
        else
            ReadingUpdated?.Invoke(null);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        IWaveIn? waveIn;
        lock (_sync)
        {
            if (!ReferenceEquals(sender, _waveIn))
                return;
            IsRunning = false;
            waveIn = _waveIn;
            _waveIn = null;
        }
        DisposeWaveIn(waveIn);
        LevelChanged?.Invoke(0);
        ReadingUpdated?.Invoke(null);
    }

    private void Cleanup()
    {
        var waveIn = _waveIn;
        _waveIn = null;
        DisposeWaveIn(waveIn);
    }

    private void DisposeWaveIn(IWaveIn? waveIn)
    {
        if (waveIn is null)
            return;

        waveIn.DataAvailable -= OnDataAvailable;
        waveIn.RecordingStopped -= OnRecordingStopped;
        waveIn.Dispose();
    }

    public void Dispose()
    {
        IWaveIn? waveIn;
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
            IsRunning = false;
            waveIn = _waveIn;
            _waveIn = null;
        }

        if (waveIn is not null)
        {
            try { waveIn.StopRecording(); }
            catch { /* Ignora erro durante dispose. */ }
            DisposeWaveIn(waveIn);
        }
    }
}

