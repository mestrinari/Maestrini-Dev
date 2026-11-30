using System;
using System.Collections.Generic;

namespace MaestriniDev.Services.MusicTutor;

public sealed record RealtimePitchReading(double Hz, double Confidence, double Rms);

/// <summary>
/// Detector monofônico YIN em C# puro para afinador ao vivo de violão (&lt; 5 ms em CPU, 65–1200 Hz).
/// </summary>
public static class RealtimePitchDetector
{
    public const double MinGuitarHz = 65.0;
    public const double MaxGuitarHz = 1200.0;

    public static RealtimePitchReading? Detect(
        ReadOnlySpan<float> samples,
        int sampleRate = 44100,
        double rmsGate = 0.008,
        double yinThreshold = 0.15)
    {
        if (samples.Length < 512 || sampleRate <= 0)
            return null;

        double sumSq = 0;
        double mean = 0;
        for (var i = 0; i < samples.Length; i++)
            mean += samples[i];
        mean /= samples.Length;

        for (var i = 0; i < samples.Length; i++)
        {
            var centered = samples[i] - mean;
            sumSq += centered * centered;
        }

        var rms = Math.Sqrt(sumSq / samples.Length);
        if (rms < rmsGate || !double.IsFinite(rms))
            return null;

        var half = samples.Length / 2;
        var minLag = Math.Max(2, (int)Math.Floor(sampleRate / MaxGuitarHz));
        var maxLag = Math.Min(half - 2, (int)Math.Ceiling(sampleRate / MinGuitarHz));
        if (maxLag <= minLag + 2)
            return null;

        var cmndf = new double[maxLag + 2];
        cmndf[0] = 1.0;
        double runningSum = 0;

        for (var tau = 1; tau <= maxLag + 1; tau++)
        {
            double diffSum = 0;
            for (var j = 0; j < half; j++)
            {
                var delta = samples[j] - samples[j + tau];
                diffSum += delta * delta;
            }

            runningSum += diffSum;
            cmndf[tau] = runningSum > 0 ? diffSum * tau / runningSum : 1.0;
        }

        var bestTau = -1;
        for (var tau = minLag; tau <= maxLag; tau++)
        {
            if (cmndf[tau] < yinThreshold)
            {
                while (tau + 1 <= maxLag && cmndf[tau + 1] < cmndf[tau])
                    tau++;
                bestTau = tau;
                break;
            }
        }

        if (bestTau < 0)
        {
            var minVal = double.MaxValue;
            for (var tau = minLag; tau <= maxLag; tau++)
            {
                if (cmndf[tau] < minVal)
                {
                    minVal = cmndf[tau];
                    bestTau = tau;
                }
            }

            if (bestTau < 0 || minVal > 0.30)
                return null;
        }

        var refinedTau = ParabolicInterpolate(cmndf, bestTau);
        if (refinedTau <= 0)
            return null;

        var hz = sampleRate / refinedTau;
        if (hz < MinGuitarHz || hz > MaxGuitarHz || !double.IsFinite(hz))
            return null;

        var confidence = Math.Clamp(1.0 - cmndf[bestTau], 0.0, 1.0);
        return new RealtimePitchReading(hz, confidence, rms);
    }

    private static double ParabolicInterpolate(double[] cmndf, int tau)
    {
        if (tau <= 1 || tau + 1 >= cmndf.Length)
            return tau;

        var s0 = cmndf[tau - 1];
        var s1 = cmndf[tau];
        var s2 = cmndf[tau + 1];
        var denominator = 2.0 * (2.0 * s1 - s2 - s0);
        if (Math.Abs(denominator) < 1e-12)
            return tau;

        var shift = Math.Clamp((s2 - s0) / denominator, -0.5, 0.5);
        return tau + shift;
    }
}

/// <summary>
/// Suaviza leituras consecutivas do afinador ao vivo por mediana móvel e zera após breve silêncio.
/// </summary>
public sealed class PitchSmoother(int capacity = 4, TimeSpan? silenceTimeout = null)
{
    private readonly int _capacity = Math.Max(1, capacity);
    private readonly TimeSpan _silenceTimeout = silenceTimeout ?? TimeSpan.FromMilliseconds(350);
    private readonly List<RealtimePitchReading> _window = [];
    private DateTime _lastValidUtc = DateTime.MinValue;

    public RealtimePitchReading? Push(RealtimePitchReading? reading, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        if (reading is null)
        {
            if (_window.Count > 0 && now - _lastValidUtc > _silenceTimeout)
                _window.Clear();
            return null;
        }

        _lastValidUtc = now;
        _window.Add(reading);
        if (_window.Count > _capacity)
            _window.RemoveAt(0);

        var sortedHz = new double[_window.Count];
        double confSum = 0;
        double rmsSum = 0;
        for (var i = 0; i < _window.Count; i++)
        {
            sortedHz[i] = _window[i].Hz;
            confSum += _window[i].Confidence;
            rmsSum += _window[i].Rms;
        }
        Array.Sort(sortedHz);

        var mid = sortedHz.Length / 2;
        var medianHz = sortedHz.Length % 2 == 1
            ? sortedHz[mid]
            : (sortedHz[mid - 1] + sortedHz[mid]) * 0.5;

        return new RealtimePitchReading(medianHz, confSum / _window.Count, rmsSum / _window.Count);
    }

    public void Reset()
    {
        _window.Clear();
        _lastValidUtc = DateTime.MinValue;
    }
}

