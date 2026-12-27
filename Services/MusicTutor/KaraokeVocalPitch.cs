using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor;

public sealed record VocalPitchPoint(
    [property: JsonPropertyName("t")] double TimeSeconds,
    [property: JsonPropertyName("hz")] double Hz,
    [property: JsonPropertyName("midi")] double Midi,
    [property: JsonPropertyName("conf")] double Confidence);

public sealed record VocalPitchReference(
    [property: JsonPropertyName("schema_version")] string SchemaVersion,
    [property: JsonPropertyName("engine")] string Engine,
    [property: JsonPropertyName("duration_seconds")] double DurationSeconds,
    [property: JsonPropertyName("step_seconds")] double StepSeconds,
    [property: JsonPropertyName("points")] IReadOnlyList<VocalPitchPoint> Points,
    [property: JsonPropertyName("manually_edited")] bool ManuallyEdited = false,
    [property: JsonPropertyName("source_sha256"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceSha256 = null);

public sealed record VocalPitchAnalysis(VocalPitchReference Reference, MusicAnalysisResult Raw, KaraokeDetectionSettings Settings);

public sealed record VocalStrictnessPreset(
    string Id,
    string DisplayName,
    double ToleranceCents,
    bool DefaultAllowOctave,
    double TimeToleranceSeconds)
{
    public static IReadOnlyList<VocalStrictnessPreset> All { get; } =
    [
        new("conservatory", "Aluno de canto (Conservatório · ±20¢)", 20.0, false, 0.10),
        new("study", "Estudo / Intermediário (±40¢)", 40.0, false, 0.15),
        new("normal", "Karaokê Normal (±65¢)", 65.0, true, 0.22),
        new("bbq", "Churrasco de FDS (±115¢)", 115.0, true, 0.30)
    ];

    public static VocalStrictnessPreset Default => All[2];
}

public enum VocalTuningStatus
{
    Instrumental,
    Silent,
    Perfect,
    InTune,
    SlightlySharp,
    SlightlyFlat,
    OffPitch
}

public sealed record VocalEvaluationResult(
    VocalTuningStatus Status,
    double? TargetHz,
    double? TargetMidi,
    double? SungHz,
    double? SungMidi,
    double? CentsError,
    double FrameScore);

public static class VocalPitchAnalyzer
{
    public const string SidecarFileName = "vocals.pitch.json";
    public const double MinVocalHz = 75.0;
    public const double MaxVocalHz = 1200.0;

    private static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false
    };

    public static string DefaultSidecarPath(string vocalsWindowsPath)
    {
        var full = Path.GetFullPath(vocalsWindowsPath);
        var directory = Path.GetDirectoryName(full)
            ?? throw new ArgumentException("Caminho inválido para o arquivo de voz.", nameof(vocalsWindowsPath));
        return Path.Combine(directory, $"{Path.GetFileName(full)}.{SidecarFileName}");
    }

    public static double HzToMidi(double hz) => 69.0 + 12.0 * Math.Log2(hz / 440.0);

    public static string MidiToNoteName(double midi)
    {
        if (!double.IsFinite(midi))
            return "—";
        var rounded = (int)Math.Round(midi, MidpointRounding.AwayFromZero);
        var index = ((rounded % 12) + 12) % 12;
        var octave = (rounded / 12) - 1;
        return $"{NoteNames[index]}{octave}";
    }

    public static VocalPitchReference BuildFromAnalysis(
        MusicAnalysisResult analysis,
        double stepSeconds = 0.04,
        double minConfidence = 0.50, double minVocalHz = MinVocalHz, double maxVocalHz = MaxVocalHz,
        string preferredEngine = "swiftf0", bool fillGaps = false, bool correctOctaves = false)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        if (stepSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(stepSeconds));

        var engines = analysis.Tuner?.Engines;
        if (engines is null || engines.Count == 0)
            throw new InvalidOperationException("A análise não retornou contorno de afinação (SwiftF0/PESTO).");

        var chosen = engines.GetValueOrDefault(preferredEngine);
        if (chosen is null || chosen.Frames.Count == 0)
            chosen = engines.Values.FirstOrDefault(e => e.Frames.Count > 0);

        if (chosen is null || chosen.Frames.Count == 0)
            return new VocalPitchReference("1.0", "none", analysis.DurationSeconds, stepSeconds, []);

        Dictionary<long, List<PitchFrame>> Collect(PitchEngineResult engine)
        {
            var result = new Dictionary<long, List<PitchFrame>>();
            foreach (var frame in engine.Frames)
            {
                if (!double.IsFinite(frame.TimeSeconds) || frame.TimeSeconds < 0 || frame.TimeSeconds > analysis.DurationSeconds ||
                    !double.IsFinite(frame.Hz) || frame.Hz < minVocalHz || frame.Hz > maxVocalHz ||
                    !double.IsFinite(frame.Confidence) || frame.Confidence < minConfidence || frame.Confidence > 1)
                    continue;
                var index = (long)Math.Floor(frame.TimeSeconds / stepSeconds);
                if (!result.TryGetValue(index, out var frames)) result[index] = frames = [];
                frames.Add(frame);
            }
            return result;
        }

        var buckets = Collect(chosen);
        var backup = fillGaps || correctOctaves
            ? engines.Values.FirstOrDefault(engine => engine.Engine != chosen.Engine) : null;
        var backupBuckets = backup is not null ? Collect(backup) : null;
        string? secondary = null;
        if (fillGaps && backup is not null && backupBuckets is not null)
            foreach (var (index, frames) in backupBuckets)
                if (buckets.TryAdd(index, frames)) secondary = backup.Engine;
        var points = new List<VocalPitchPoint>(buckets.Count);
        foreach (var (bucketIndex, list) in buckets.OrderBy(pair => pair.Key))
        {
            list.Sort((a, b) => a.Hz.CompareTo(b.Hz));
            var mid = list.Count / 2;
            var low = list[(list.Count - 1) / 2];
            var high = list[mid];
            // A median across two octave candidates would create a frequency neither engine heard.
            var medianHz = list.Count % 2 == 1
                ? high.Hz
                : high.Hz / low.Hz > Math.Sqrt(2)
                    ? (low.Confidence >= high.Confidence ? low.Hz : high.Hz)
                    : (low.Hz + high.Hz) * 0.5;
            var avgConf = list.Average(f => f.Confidence);
            var timeSeconds = Math.Round((bucketIndex + 0.5) * stepSeconds, 3);
            points.Add(new VocalPitchPoint(
                timeSeconds,
                Math.Round(medianHz, 2),
                Math.Round(HzToMidi(medianHz), 3),
                Math.Round(avgConf, 3)));
        }

        if (correctOctaves) CorrectOctaveRuns(points, stepSeconds, minVocalHz, maxVocalHz, backupBuckets);
        var engine = secondary is null ? chosen.Engine : $"{chosen.Engine} + {secondary}";
        return new VocalPitchReference("1.0", engine, analysis.DurationSeconds, stepSeconds, points);
    }

    private static void CorrectOctaveRuns(List<VocalPitchPoint> points, double step, double minHz, double maxHz,
        Dictionary<long, List<PitchFrame>>? backup)
    {
        const double tolerance = 1.25;
        const double briefSeconds = 0.12;
        const double supportedSeconds = 0.55;
        var maxGap = Math.Min(0.14, step * 2.6);
        for (var i = 1; i + 1 < points.Count; i++)
        {
            var anchor = points[i - 1];
            var jump = points[i].Midi - anchor.Midi;
            var octave = Math.CopySign(12, jump);
            if (Math.Abs(jump - octave) > tolerance || points[i].TimeSeconds - anchor.TimeSeconds > maxGap) continue;
            var end = i;
            while (end < points.Count && points[end].TimeSeconds - points[i].TimeSeconds <= supportedSeconds + 0.001 &&
                points[end].TimeSeconds - points[end - 1].TimeSeconds <= maxGap &&
                Math.Abs(points[end].Midi - anchor.Midi - octave) <= tolerance)
                end++;
            if (end == points.Count || end == i ||
                points[end].TimeSeconds - points[end - 1].TimeSeconds > maxGap || Math.Abs(points[end].Midi - anchor.Midi) > tolerance)
                continue;

            var duration = points[end - 1].TimeSeconds - points[i].TimeSeconds + step;
            if (duration > supportedSeconds + 0.001) continue;
            if (duration > briefSeconds + 0.001)
            {
                // A longer run needs evidence beyond an octave-shaped jump and return.
                var stableLeft = i >= 2 && anchor.TimeSeconds - points[i - 2].TimeSeconds <= maxGap &&
                    Math.Abs(points[i - 2].Midi - anchor.Midi) <= tolerance;
                var stableRight = end + 1 < points.Count && points[end + 1].TimeSeconds - points[end].TimeSeconds <= maxGap &&
                    Math.Abs(points[end + 1].Midi - anchor.Midi) <= tolerance;
                var anchorsConfidence = Math.Min(anchor.Confidence, points[end].Confidence);
                var confidence = 0d;
                var corroborated = 0;
                for (var k = i; k < end; k++)
                {
                    var point = points[k];
                    confidence += point.Confidence;
                    if (backup is not null && backup.TryGetValue((long)Math.Floor(point.TimeSeconds / step), out var frames) &&
                        frames.MaxBy(frame => frame.Confidence) is { } frame &&
                        Math.Abs(HzToMidi(frame.Hz) - (point.Midi - octave)) <= tolerance)
                        corroborated++;
                }
                var count = end - i;
                if (corroborated * 2 < count && (!stableLeft || !stableRight || anchorsConfidence - confidence / count < 0.12))
                    continue;
            }

            var factor = octave > 0 ? 0.5 : 2;
            var staysInRange = true;
            for (var k = i; k < end; k++)
                if (points[k].Hz * factor < minHz || points[k].Hz * factor > maxHz) staysInRange = false;
            if (!staysInRange) continue;
            for (; i < end; i++)
            {
                var point = points[i];
                var hz = point.Hz * factor;
                points[i] = point with { Hz = Math.Round(hz, 2), Midi = Math.Round(HzToMidi(hz), 3) };
            }
        }
    }

    public static VocalPitchPoint? FindTargetAt(
        VocalPitchReference? reference,
        double sourceSeconds,
        double maxGapSeconds = 0.12)
    {
        if (reference is null || reference.Points.Count == 0 || !double.IsFinite(sourceSeconds))
            return null;

        var points = reference.Points;
        var lo = 0;
        var hi = points.Count - 1;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            var t = points[mid].TimeSeconds;
            if (t < sourceSeconds)
                lo = mid + 1;
            else if (t > sourceSeconds)
                hi = mid - 1;
            else
                return points[mid];
        }

        VocalPitchPoint? best = null;
        var bestDist = double.MaxValue;
        if (hi >= 0)
        {
            var d = Math.Abs(sourceSeconds - points[hi].TimeSeconds);
            if (d < bestDist)
            {
                bestDist = d;
                best = points[hi];
            }
        }
        if (lo < points.Count)
        {
            var d = Math.Abs(points[lo].TimeSeconds - sourceSeconds);
            if (d < bestDist)
            {
                bestDist = d;
                best = points[lo];
            }
        }

        return bestDist <= maxGapSeconds ? best : null;
    }

    public static VocalPitchPoint? FindBestTargetInWindow(
        VocalPitchReference? reference,
        double centerSourceSeconds,
        double windowSeconds,
        double? sungHz,
        bool allowOctaveEquivalence)
    {
        if (reference is null || reference.Points.Count == 0 || !double.IsFinite(centerSourceSeconds))
            return null;

        var points = reference.Points;
        var minT = centerSourceSeconds - Math.Max(0.0, windowSeconds);
        var maxT = centerSourceSeconds + Math.Max(0.0, windowSeconds);

        var lo = 0;
        var hi = points.Count - 1;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            if (points[mid].TimeSeconds < minT)
                lo = mid + 1;
            else
                hi = mid - 1;
        }

        if (lo >= points.Count || points[lo].TimeSeconds > maxT)
            return null;

        var hasSung = sungHz is double hz && double.IsFinite(hz) && hz > 0;
        VocalPitchPoint? best = null;
        var bestCents = double.MaxValue;
        var bestTimeDist = double.MaxValue;

        for (var i = lo; i < points.Count && points[i].TimeSeconds <= maxT; i++)
        {
            var pt = points[i];
            var timeDist = Math.Abs(pt.TimeSeconds - centerSourceSeconds);
            if (!hasSung)
            {
                if (timeDist < bestTimeDist)
                {
                    bestTimeDist = timeDist;
                    best = pt;
                }
                continue;
            }

            var cents = 1200.0 * Math.Log2(sungHz!.Value / pt.Hz);
            if (allowOctaveEquivalence)
                cents -= 1200.0 * Math.Round(cents / 1200.0);
            var absCents = Math.Abs(cents);

            if (absCents + 1e-6 < bestCents || (Math.Abs(absCents - bestCents) <= 1e-6 && timeDist < bestTimeDist))
            {
                bestCents = absCents;
                bestTimeDist = timeDist;
                best = pt;
            }
        }

        return best;
    }

    public static async Task<VocalPitchReference> LearnFromVocalsAsync(
        string vocalsWindowsPath,
        CancellationToken cancellationToken = default, KaraokeDetectionSettings? settings = null)
        => (await LearnDetailedAsync(vocalsWindowsPath, cancellationToken, settings).ConfigureAwait(false)).Reference;

    public static async Task<VocalPitchAnalysis> LearnDetailedAsync(string vocalsWindowsPath,
        CancellationToken cancellationToken = default, KaraokeDetectionSettings? settings = null)
    {
        var fullVocals = Path.GetFullPath(vocalsWindowsPath);
        if (!File.Exists(fullVocals))
            throw new FileNotFoundException("Arquivo de voz (vocals) não encontrado.", fullVocals);

        settings = (settings ?? new()).Validate();
        var options = settings.VocalOptions;
        var hashBefore = await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(fullVocals, cancellationToken).ConfigureAwait(false);

        var analysis = await WslMusicAnalysisService.AnalyzeWavAsync(fullVocals, options, cancellationToken)
            .ConfigureAwait(false);

        var hashAfter = await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(fullVocals, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(hashBefore, hashAfter, StringComparison.Ordinal))
            throw new IOException("O áudio de voz foi alterado durante a análise de afinação. Execute novamente.");

        var reference = BuildFromAnalysis(analysis, settings.VocalStepSeconds, settings.VocalConfidence, settings.VocalMinHz, settings.VocalMaxHz,
            settings.VocalEngine, settings.UseSecondaryVocalEngine, settings.CorrectVocalOctaveJumps)
            with { SourceSha256 = hashBefore };
        var sidecar = DefaultSidecarPath(fullVocals);
        await SaveAsync(sidecar, reference, cancellationToken).ConfigureAwait(false);
        return new(reference, analysis, settings);
    }

    internal const int MaximumPoints = 500_000;

    internal static void Validate(VocalPitchReference reference)
    {
        if (reference.SchemaVersion != "1.0" || string.IsNullOrWhiteSpace(reference.Engine) ||
            !double.IsFinite(reference.DurationSeconds) || reference.DurationSeconds < 0 ||
            !double.IsFinite(reference.StepSeconds) || reference.StepSeconds <= 0 || reference.Points is null)
            throw new InvalidDataException("Referência de afinação inválida.");
        if (reference.Points.Count > MaximumPoints)
            throw new InvalidDataException("Referência de afinação excede o limite de pontos.");
        if (reference.SourceSha256 is not null && (reference.SourceSha256.Length != 64 || !reference.SourceSha256.All(Uri.IsHexDigit)))
            throw new InvalidDataException("Hash de origem inválido na referência de afinação.");
        var previousTime = -1d;
        foreach (var point in reference.Points)
        {
            if (point is null || !double.IsFinite(point.TimeSeconds) || point.TimeSeconds < 0 ||
                point.TimeSeconds <= previousTime || point.TimeSeconds > reference.DurationSeconds + reference.StepSeconds ||
                !double.IsFinite(point.Hz) || point.Hz <= 0 || !double.IsFinite(point.Midi) ||
                Math.Abs(HzToMidi(point.Hz) - point.Midi) > 0.05 ||
                !double.IsFinite(point.Confidence) || point.Confidence is < 0 or > 1)
                throw new InvalidDataException("Ponto inválido na referência de afinação.");
            previousTime = point.TimeSeconds;
        }
    }

    public static async Task SaveAsync(string path, VocalPitchReference reference, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        Validate(reference);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $".panda-pitch-{Guid.NewGuid():N}.tmp");
        try
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(reference, JsonOptions);
            await File.WriteAllBytesAsync(temp, json, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, fullPath, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static async Task<VocalPitchReference?> TryLoadAsync(string path, CancellationToken cancellationToken = default, string? expectedAudioPath = null)
    {
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
            return null;

        try
        {
            if (new FileInfo(fullPath).Length > KaraokeSynchronizer.MaximumDocumentBytes) return null;
            var bytes = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
            var reference = JsonSerializer.Deserialize<VocalPitchReference>(bytes, JsonOptions);
            if (reference is not null) Validate(reference);
            if (reference is not null && expectedAudioPath is not null && reference.SourceSha256 is not null)
            {
                if (!File.Exists(expectedAudioPath)) return null;
                var actualHash = await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(expectedAudioPath, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(reference.SourceSha256, actualHash, StringComparison.OrdinalIgnoreCase))
                    return null;
            }
            return reference;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static async Task<VocalPitchReference?> TryLoadForSourceAsync(string vocalsWindowsPath, bool packaged, CancellationToken cancellationToken = default)
    {
        var preferred = DefaultSidecarPath(vocalsWindowsPath);
        var resolved = KaraokeSynchronizer.ResolveSidecar(vocalsWindowsPath, preferred, SidecarFileName, packaged);
        if (!File.Exists(resolved)) return null;
        var reference = await TryLoadAsync(resolved, cancellationToken, expectedAudioPath: vocalsWindowsPath).ConfigureAwait(false);
        if (reference is not null && !packaged && !string.Equals(resolved, preferred, StringComparison.OrdinalIgnoreCase) && !File.Exists(preferred))
        {
            try
            {
                if (File.Exists(vocalsWindowsPath))
                {
                    var hash = reference.SourceSha256 ?? await MaestriniDev.Services.MusicTutor.Rhythm.StageArtifactStore.HashFileAsync(vocalsWindowsPath, cancellationToken).ConfigureAwait(false);
                    var migrated = reference with { SourceSha256 = hash };
                    await SaveAsync(preferred, migrated, cancellationToken).ConfigureAwait(false);
                    reference = migrated;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return reference;
    }
}

public static class VocalPitchEvaluator
{
    public static VocalEvaluationResult Evaluate(
        VocalPitchPoint? target,
        double? sungHz,
        double toleranceCents,
        bool allowOctaveEquivalence)
    {
        if (target is null)
            return new VocalEvaluationResult(VocalTuningStatus.Instrumental, null, null, sungHz,
                sungHz is > 0 ? VocalPitchAnalyzer.HzToMidi(sungHz.Value) : null, null, 0.0);

        if (sungHz is not double hz || !double.IsFinite(hz) || hz <= 0)
            return new VocalEvaluationResult(VocalTuningStatus.Silent, target.Hz, target.Midi, null, null, null, 0.0);

        var sungMidi = VocalPitchAnalyzer.HzToMidi(hz);
        var cents = 1200.0 * Math.Log2(hz / target.Hz);
        if (allowOctaveEquivalence)
            cents -= 1200.0 * Math.Round(cents / 1200.0);

        var abs = Math.Abs(cents);
        var halfTol = toleranceCents * 0.5;
        VocalTuningStatus status;
        double score;

        if (abs <= halfTol)
        {
            status = VocalTuningStatus.Perfect;
            score = 1.0;
        }
        else if (abs <= toleranceCents)
        {
            status = VocalTuningStatus.InTune;
            score = 0.75 + 0.25 * (1.0 - (abs - halfTol) / Math.Max(1.0, halfTol));
        }
        else if (abs <= toleranceCents * 1.8)
        {
            status = cents > 0 ? VocalTuningStatus.SlightlySharp : VocalTuningStatus.SlightlyFlat;
            score = 0.25 + 0.35 * (1.0 - (abs - toleranceCents) / Math.Max(1.0, toleranceCents * 0.8));
        }
        else
        {
            status = VocalTuningStatus.OffPitch;
            score = 0.0;
        }

        return new VocalEvaluationResult(status, target.Hz, target.Midi, hz, sungMidi, cents, Math.Clamp(score, 0.0, 1.0));
    }
}

public sealed class VocalScoringSession
{
    private long _lastSampleSequence;
    public int ScoredFrames { get; private set; }
    public int InTuneFrames { get; private set; }
    public double ScoreSum { get; private set; }
    public int CurrentStreak { get; private set; }
    public int BestStreak { get; private set; }

    public double ScorePercent => ScoredFrames == 0 ? 0.0 : 100.0 * ScoreSum / ScoredFrames;

    public bool RecordSample(VocalEvaluationResult result, long sampleSequence)
    {
        if (sampleSequence <= 0 || sampleSequence == _lastSampleSequence)
            return false;
        _lastSampleSequence = sampleSequence;
        Record(result);
        return true;
    }

    public void Record(VocalEvaluationResult result)
    {
        if (result.Status == VocalTuningStatus.Instrumental)
            return;

        ScoredFrames++;
        ScoreSum += result.FrameScore;

        if (result.Status is VocalTuningStatus.Perfect or VocalTuningStatus.InTune)
        {
            InTuneFrames++;
            CurrentStreak++;
            if (CurrentStreak > BestStreak)
                BestStreak = CurrentStreak;
        }
        else
        {
            CurrentStreak = 0;
        }
    }

    public void Reset()
    {
        _lastSampleSequence = 0;
        ScoredFrames = 0;
        InTuneFrames = 0;
        ScoreSum = 0.0;
        CurrentStreak = 0;
        BestStreak = 0;
    }
}

/// <summary>
/// Monitor de microfone em tempo real para validação vocal no Karaokê.
/// </summary>
public sealed class LiveVocalMonitor : IDisposable
{
    public const int SampleRate = 44100;
    public const int WindowSamples = 4096;
    public const double EstimatedInputLatencySeconds = 0.14;
    private const double MinDetectorConfidence = 0.78;

    private readonly object _sync = new();
    private readonly float[] _ringBuffer = new float[WindowSamples];
    private readonly float[] _analysisWindow = new float[WindowSamples];
    private readonly float[] _filteredWindow = new float[WindowSamples];
    private readonly PitchSmoother _smoother = new(capacity: 2);
    private IWaveIn? _waveIn;
    private int _ringWritePos;
    private int _filledSamples;
    private double _rmsGate = 0.010;
    private bool _disposed;

    private RealtimePitchReading? _latestReading;
    private long _latestTimestampTicks;
    private long _latestAnalysisTicks;
    private long _sampleSequence;
    private double _latestLevel;

    public bool IsRunning { get; private set; }
    public double LatestLevel => Volatile.Read(ref _latestLevel);

    public (RealtimePitchReading? Reading, long SampleSequence) GetFreshSample(TimeSpan? maxAge = null)
    {
        var seq = Volatile.Read(ref _sampleSequence);
        if (seq <= 0)
            return (null, 0);
        var limit = (maxAge ?? TimeSpan.FromMilliseconds(260)).Ticks;
        var nowTicks = DateTime.UtcNow.Ticks;
        if (nowTicks - Volatile.Read(ref _latestAnalysisTicks) > limit)
            return (null, 0);
        var reading = Volatile.Read(ref _latestReading);
        if (reading is not null && nowTicks - Volatile.Read(ref _latestTimestampTicks) > limit)
            reading = null;
        return (reading, seq);
    }

    public RealtimePitchReading? GetFreshReading(TimeSpan? maxAge = null) => GetFreshSample(maxAge).Reading;

    internal void StartForTesting(double rmsGate = 0.010)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _rmsGate = Math.Clamp(rmsGate, 0.002, 0.1);
            _ringWritePos = 0;
            _filledSamples = 0;
            _smoother.Reset();
            Volatile.Write(ref _latestReading, null);
            Volatile.Write(ref _latestTimestampTicks, 0);
            Volatile.Write(ref _latestAnalysisTicks, 0);
            Volatile.Write(ref _sampleSequence, 0);
            Volatile.Write(ref _latestLevel, 0.0);
            IsRunning = true;
        }
    }

    internal void FeedPcm16(byte[] buffer, int bytesRecorded) =>
        ProcessPcm16Buffer(buffer, bytesRecorded, sender: null, checkWaveIn: false);

    public void Start(int deviceIndex = 0, double rmsGate = 0.010)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (IsRunning)
                return;

            _rmsGate = Math.Clamp(rmsGate, 0.002, 0.1);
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
            Volatile.Write(ref _latestReading, null);
            Volatile.Write(ref _latestTimestampTicks, 0);
            Volatile.Write(ref _latestAnalysisTicks, 0);
            Volatile.Write(ref _sampleSequence, 0);
            Volatile.Write(ref _latestLevel, 0.0);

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
                DisposeWaveIn(waveIn);
                _waveIn = null;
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
        catch { }
        finally
        {
            DisposeWaveIn(waveIn);
            Volatile.Write(ref _latestReading, null);
            Volatile.Write(ref _latestTimestampTicks, 0);
            Volatile.Write(ref _latestAnalysisTicks, 0);
            Volatile.Write(ref _sampleSequence, 0);
            Volatile.Write(ref _latestLevel, 0.0);
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e) =>
        ProcessPcm16Buffer(e.Buffer, e.BytesRecorded, sender, checkWaveIn: true);

    private void ProcessPcm16Buffer(byte[] buffer, int bytesRecorded, object? sender, bool checkWaveIn)
    {
        if (bytesRecorded < 2)
            return;

        RealtimePitchReading? smoothed = null;
        var windowAnalyzed = false;
        double peak = 0.0;

        lock (_sync)
        {
            if (!IsRunning || (checkWaveIn && !ReferenceEquals(sender, _waveIn)))
                return;

            var sampleCount = bytesRecorded / 2;
            for (var i = 0; i < sampleCount; i++)
            {
                var raw = BitConverter.ToInt16(buffer, i * 2) / 32768f;
                var abs = Math.Abs(raw);
                if (abs > peak)
                    peak = abs;

                _ringBuffer[_ringWritePos] = raw;
                _ringWritePos = (_ringWritePos + 1) % WindowSamples;
                if (_filledSamples < WindowSamples)
                    _filledSamples++;
            }

            if (_filledSamples >= WindowSamples)
            {
                windowAnalyzed = true;
                var tail = WindowSamples - _ringWritePos;
                Array.Copy(_ringBuffer, _ringWritePos, _analysisWindow, 0, tail);
                if (_ringWritePos > 0)
                    Array.Copy(_ringBuffer, 0, _analysisWindow, tail, _ringWritePos);

                ApplyHighpass85Hz(_analysisWindow, _filteredWindow);
                var detected = RealtimePitchDetector.Detect(_filteredWindow, SampleRate, _rmsGate, yinThreshold: 0.16);
                if (detected is { Hz: >= VocalPitchAnalyzer.MinVocalHz and <= VocalPitchAnalyzer.MaxVocalHz, Confidence: >= MinDetectorConfidence })
                    smoothed = _smoother.Push(detected);
                else
                    smoothed = _smoother.Push(null);
            }
        }

        Volatile.Write(ref _latestLevel, Math.Clamp(peak, 0.0, 1.0));
        if (windowAnalyzed)
        {
            var nowTicks = DateTime.UtcNow.Ticks;
            Volatile.Write(ref _latestReading, smoothed);
            Volatile.Write(ref _latestAnalysisTicks, nowTicks);
            if (smoothed is not null)
                Volatile.Write(ref _latestTimestampTicks, nowTicks);
            Interlocked.Increment(ref _sampleSequence);
        }
    }

    private static void ApplyHighpass85Hz(float[] input, float[] output)
    {
        // Filtro passa-altas de 1ª ordem (~85 Hz em 44.1 kHz) para atenuar rumble de sala/caixa de som
        const float rc = 1f / (2f * MathF.PI * 85f);
        const float dt = 1f / SampleRate;
        const float alpha = rc / (rc + dt);

        output[0] = input[0];
        for (var i = 1; i < input.Length; i++)
            output[i] = alpha * (output[i - 1] + input[i] - input[i - 1]);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        lock (_sync)
        {
            IsRunning = false;
            _waveIn = null;
        }
        Volatile.Write(ref _latestReading, null);
        Volatile.Write(ref _latestLevel, 0.0);
    }

    private void DisposeWaveIn(IWaveIn waveIn)
    {
        waveIn.DataAvailable -= OnDataAvailable;
        waveIn.RecordingStopped -= OnRecordingStopped;
        waveIn.Dispose();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
        }
        Stop();
    }
}

