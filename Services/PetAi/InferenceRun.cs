using System.Diagnostics;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MaestriniDev.Services.PetAi;

internal enum InferenceEventCategory { All, Voice, LlmAsr }

internal sealed class InferenceMetrics
{
    public double? QueueMs { get; set; }
    public double? RuntimeStartupMs { get; set; }
    public double? ModelLoadMs { get; set; }
    public double? InferenceMs { get; set; }
    public double? ProviderTotalMs { get; set; }
    public double? PromptEvaluationMs { get; set; }
    public double? ValidationMs { get; set; }
    public long? InputTokens { get; set; }
    public long? OutputTokens { get; set; }
    public double? WorkerCpuMs { get; set; }
    public long? WorkerPeakRssBytes { get; set; }
    public long? WorkerAvailableMemoryBytes { get; set; }
    public int? Segments { get; set; }
    public double? AudioSeconds { get; set; }
    public double? RealTimeFactor => AudioSeconds > 0 && InferenceMs is { } ms ? ms / (AudioSeconds.Value * 1000) : null;
    public double? OutputTokensPerSecond => InferenceMs > 0 && OutputTokens is { } tokens ? tokens * 1000d / InferenceMs.Value : null;
}

internal sealed class InferenceRun(string engine, string operation, string? model, string? directory = null)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private static readonly AsyncLocal<InferenceRun?> Active = new();
    private static readonly AsyncLocal<Guid?> Pipeline = new();
    private static readonly ConcurrentDictionary<Guid, (string Name, InferenceRun Run)> Running = new();
    private static readonly Queue<(InferenceEventCategory Category, string Line)> Events = new();
    private volatile bool _isLocal;
    internal static bool HasActiveLocalInference => Running.Values.Any(item => item.Run._isLocal);
    internal static string[] RunningOperations() => Running.Values
        .Select(item => $"{item.Name} · {item.Run.Stage} · {item.Run.Elapsed.Elapsed.TotalSeconds:F1} s{item.Run.ProgressText}").ToArray();
    internal static string RecentEvents() => RecentEvents(InferenceEventCategory.All);
    internal static string RecentEvents(InferenceEventCategory category)
    {
        lock (Events)
        {
            if (category == InferenceEventCategory.All)
                return string.Join(Environment.NewLine, Events.Select(e => e.Line));
            return string.Join(Environment.NewLine, Events.Where(e => e.Category == category).Select(e => e.Line));
        }
    }
    internal static void ClearEvents() { lock (Events) Events.Clear(); }
    internal static void Event(string message)
    {
        var category = ClassifyEvent(message);
        var line = $"{DateTime.Now:HH:mm:ss.fff} · {message}";
        lock (Events)
        {
            Events.Enqueue((category, line));
            while (Events.Count > 500) Events.Dequeue();
        }
    }

    private static InferenceEventCategory ClassifyEvent(string message)
    {
        if (message.Contains("Fish", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Piper", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Vulkan", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("speechSynthesis", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Síntese", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Reprodução", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("leitura", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("voz", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("áudio", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("[Codec]", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("[Metrics]", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("[Generate]", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("[Model]", StringComparison.OrdinalIgnoreCase))
            return InferenceEventCategory.Voice;

        if (message.Contains("ollama", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("whisper", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("ASR", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("transcription", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("proofreading", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("liveDraft", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("emotionDirection", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("chat", StringComparison.OrdinalIgnoreCase))
            return InferenceEventCategory.LlmAsr;

        return InferenceEventCategory.All;
    }
    private static string DefaultDirectory => Environment.GetEnvironmentVariable("MAESTRINI_INFERENCE_LOG_DIR") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev", "PetAi", "InferenceRuns");

    internal static InferenceRun? Current => Active.Value;
    internal InferenceMetrics Metrics { get; } = new();
    private volatile string _stage = "queued";
    private volatile string _progressText = "";
    private long _streamTokens;
    private long _streamFragments;
    private long _firstTokenTimestamp;
    private int _tokenStreamIncomplete;
    private volatile string _lastStreamToken = "";
    private Stopwatch Elapsed { get; } = Stopwatch.StartNew();
    private string ProgressText
    {
        get
        {
            var tokens = Interlocked.Read(ref _streamTokens);
            var fragments = Interlocked.Read(ref _streamFragments);
            var first = Interlocked.Read(ref _firstTokenTimestamp);
            if (first == 0) return _progressText;
            var seconds = Stopwatch.GetElapsedTime(first).TotalSeconds;
            if (tokens > 0 && seconds > 0 && Volatile.Read(ref _tokenStreamIncomplete) == 0)
                return $" · {tokens} tokens recebidos · {tokens / seconds:F2} tokens/s · {seconds * 1000 / tokens:F1} ms/token (observado)" +
                       (string.IsNullOrEmpty(_lastStreamToken) ? "" : $" · último token: {_lastStreamToken}");
            return $" · {fragments} fragmentos recebidos · contagem de tokens indisponível";
        }
    }

    internal void ObserveOllamaChunk(int tokens, bool hasContent, bool tokenDataAvailable, string? lastToken)
    {
        if (!hasContent && tokens == 0) return;
        Interlocked.CompareExchange(ref _firstTokenTimestamp, Stopwatch.GetTimestamp(), 0);
        if (hasContent) Interlocked.Increment(ref _streamFragments);
        if (tokens > 0) Interlocked.Add(ref _streamTokens, tokens);
        if (lastToken is not null)
        {
            var display = lastToken.Replace("\r", "\\r").Replace("\n", "\\n");
            _lastStreamToken = display.Length > 80 ? display[..80] + "…" : display;
        }
        if (!tokenDataAvailable) Interlocked.Exchange(ref _tokenStreamIncomplete, 1);
    }
    internal string Stage
    {
        get => _stage;
        set
        {
            if (_stage == value) return;
            _stage = value;
            Event($"{engine} · {operation} · {model ?? "padrão"} · etapa {value}");
        }
    }

    internal void ObserveAudioDownload(long bytes)
    {
        _progressText = $" · áudio recebido {bytes / 1024.0:F1} KiB";
    }

    internal void ObserveProgress(string message)
    {
        var progress = Regex.Match(message, @"(?<frames>\d+)/(?<limit>\d+)\s+\[[^\]]*?,\s*(?<rate>[\d.]+)(?<unit>s/it|it/s)\]");
        if (!progress.Success || !double.TryParse(progress.Groups["rate"].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var rate) || rate <= 0)
            return;
        var secondsPerFrame = progress.Groups["unit"].Value == "s/it" ? rate : 1 / rate;
        _progressText = $" · quadros {progress.Groups["frames"].Value}/{progress.Groups["limit"].Value}" +
                        $" · {secondsPerFrame:F2} s/quadro · {1 / secondsPerFrame:F2} quadros/s";
    }
    internal string? ErrorCode { get; set; }
    internal bool PartialResult { get; set; }
    internal Dictionary<string, object?> Details { get; } = new();
    internal int? HttpStatus { get; set; }
    internal int? ExitCode { get; set; }
    internal static IDisposable BeginPipeline(Guid? id = null) => new PipelineScope(id);

    internal async Task<T> ExecuteAsync<T>(Func<InferenceRun, Task<T>> execute, CancellationToken token,
        InferenceScheduler? scheduler = null, bool local = true)
    {
        var id = Guid.NewGuid();
        var startedAtUtc = DateTimeOffset.UtcNow;
        var watch = Stopwatch.StartNew();
        var parent = Active.Value;
        var status = "Completed";
        var pipelineId = Pipeline.Value;
        var availableBefore = AvailableMemoryBytes();
        _isLocal = local;
        Running[id] = ($"{engine} · {operation} · {model ?? "padrão"}", this);
        Event($"{engine} · {operation} · {model ?? "padrão"} · iniciada");
        try
        {
            token.ThrowIfCancellationRequested();
            using var lease = local ? await (scheduler ?? InferenceScheduler.Shared).AcquireAsync(token).ConfigureAwait(false) : null;
            if (local) Metrics.QueueMs = watch.Elapsed.TotalMilliseconds;
            Active.Value = this;
            Stage = "preparation";
            var result = await execute(this).ConfigureAwait(false);
            if (PartialResult) status = "PartialSuccess";
            Stage = "completed";
            return result;
        }
        catch (OperationCanceledException error)
        {
            status = !token.IsCancellationRequested && error.InnerException is TimeoutException ? "TimedOut" : "Cancelled";
            ErrorCode ??= error.GetType().Name;
            throw;
        }
        catch (TimeoutException)
        {
            status = "TimedOut";
            ErrorCode ??= "TimeoutException";
            throw;
        }
        catch (InferenceRejectedException error)
        {
            status = "Rejected";
            ErrorCode ??= error.Reason;
            throw;
        }
        catch (Exception error)
        {
            status = "Failed";
            ErrorCode ??= error.GetType().Name;
            throw;
        }
        finally
        {
            Running.TryRemove(id, out _);
            var summaryInfo = FormatCompletionMetrics();
            Event($"{engine} · {operation} · {model ?? "padrão"} · {status} · {watch.Elapsed.TotalSeconds:F1} s{summaryInfo}" +
                  (ErrorCode is null ? "" : $" · {ErrorCode}"));
            Active.Value = parent;
            if (local) Metrics.QueueMs ??= watch.Elapsed.TotalMilliseconds;
            var record = new Record(id, pipelineId, engine, operation, model, startedAtUtc, watch.Elapsed.TotalMilliseconds,
                status, Stage, ErrorCode, HttpStatus, ExitCode, Metrics, availableBefore, AvailableMemoryBytes(),
                Environment.WorkingSet) { Details = Details };
            await WriteAsync(directory ?? DefaultDirectory, record).ConfigureAwait(false);
        }
    }

    private string FormatCompletionMetrics()
    {
        if (Metrics.OutputTokens is > 0 && Metrics.InferenceMs is > 0)
        {
            return $" · entrada {Metrics.InputTokens?.ToString() ?? "indisponível"} tokens · saída {Metrics.OutputTokens} tokens" +
                   $" · {Metrics.InferenceMs.Value / Metrics.OutputTokens.Value:F1} ms/token" +
                   $" · {Metrics.OutputTokensPerSecond:F2} tokens/s";
        }

        if (Metrics.Segments is > 0)
        {
            var audioPart = Metrics.AudioSeconds is > 0 ? $" · áudio {Metrics.AudioSeconds.Value:F1} s" : "";
            return $" · {Metrics.Segments} segmentos{audioPart}";
        }

        if (Details.TryGetValue("frames", out var frames) && frames is int frameCount && frameCount > 0)
        {
            var audioPart = Metrics.AudioSeconds is > 0 ? $" · áudio {Metrics.AudioSeconds.Value:F2} s" : "";
            var decodePart = Details.TryGetValue("decodeMs", out var dec) && dec is double decodeMs
                ? $" · decode {decodeMs / 1000.0:F2} s"
                : "";
            return $" · {frameCount} quadros{audioPart}{decodePart}";
        }

        if (Metrics.AudioSeconds is > 0)
            return $" · áudio {Metrics.AudioSeconds.Value:F2} s";

        return engine == "ollama" ? " · tokens indisponíveis" : string.Empty;
    }

    private static async Task WriteAsync(string directory, Record record)
    {
        var temporary = Path.Combine(directory, $".{record.ExecutionId:N}.tmp");
        try
        {
            Directory.CreateDirectory(directory);
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await JsonSerializer.SerializeAsync(output, record, Options).ConfigureAwait(false);
            File.Move(temporary, Path.Combine(directory, $"{record.ExecutionId:N}.json"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Panda inferência: falha ao gravar execução {0} ({1}).", record.ExecutionId, error.GetType().Name);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private sealed record Record(Guid ExecutionId, Guid? PipelineId, string Engine, string Operation, string? Model,
        DateTimeOffset StartedAtUtc, double ElapsedMs, string Status, string Stage, string? ErrorCode,
        int? HttpStatus, int? ExitCode, InferenceMetrics Metrics, long? HostAvailableBeforeBytes,
        long? HostAvailableAfterBytes, long AppWorkingSetBytes)
    {
        [JsonExtensionData] public Dictionary<string, object?> Details { get; init; } = new();
        public int SchemaVersion => 1;
        public string Source => "application";
    }

    private sealed class PipelineScope : IDisposable
    {
        private readonly Guid? _previous = Pipeline.Value;
        public PipelineScope(Guid? id) => Pipeline.Value = id ?? _previous ?? Guid.NewGuid();
        public void Dispose() => Pipeline.Value = _previous;
    }

    internal static long? AvailableMemoryBytes()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? (long)status.AvailablePhysical : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, ExtendedVirtual;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
