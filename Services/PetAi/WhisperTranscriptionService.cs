using System.Diagnostics;
using System.IO;
using Whisper.net;
using Whisper.net.Ggml;

namespace MaestriniDev.Services.PetAi;

public sealed record WhisperModelOption(
    string DisplayName,
    string FileName,
    GgmlType GgmlType,
    QuantizationType Quantization = QuantizationType.NoQuantization)
{
    public override string ToString() => DisplayName;
}

public sealed record WhisperTranscriptionReport(
    string Transcript,
    string ModelFileName,
    TimeSpan Elapsed);

/// <summary>
/// Manages GGML Whisper models and runs Portuguese speech-to-text transcription via Whisper.net.
/// </summary>
public sealed class WhisperTranscriptionService : IDisposable
{
    private const string TechnicalPtBrPrompt =
        "Transcrição em português brasileiro com termos técnicos como C#, WPF, .NET, SQL Server, Visual Studio, Ollama, Whisper e Pet.";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private WhisperFactory? _cachedFactory;
    private WhisperLocalModel? _cachedModel;
    private bool _disposed;

    public static IReadOnlyList<WhisperModelOption> SupportedModels { get; } =
    [
        new("Whisper Large V3 (Maior precisão)", "ggml-large-v3.bin", GgmlType.LargeV3),
        new("Whisper Large V3 Turbo (Rápido)", "ggml-large-v3-turbo.bin", GgmlType.LargeV3Turbo),
        new("Whisper Medium", "ggml-medium.bin", GgmlType.Medium),
        new("Whisper Small", "ggml-small.bin", GgmlType.Small),
        new("Whisper Base", "ggml-base.bin", GgmlType.Base),
        new("Whisper Tiny", "ggml-tiny.bin", GgmlType.Tiny)
    ];

    public string ModelsFolder { get; } = WhisperLocalModel.DefaultDirectory;

    public string GetModelFilePath(WhisperModelOption option) =>
        Path.Combine(ModelsFolder, option.FileName);

    public bool IsModelDownloaded(WhisperModelOption option) => WhisperLocalModel.IsAvailable(GetModelFilePath(option));

    public async Task<WhisperTranscriptionReport> TranscribeWithModelAsync(
        string wavPath,
        WhisperModelOption selectedOption,
        string? customModelFilePath = null,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(wavPath);
        ArgumentNullException.ThrowIfNull(selectedOption);

        if (!File.Exists(wavPath))
            throw new FileNotFoundException("Arquivo WAV para transcrição não encontrado.", wavPath);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var model = WhisperLocalModel.Read(string.IsNullOrWhiteSpace(customModelFilePath)
                ? GetModelFilePath(selectedOption)
                : customModelFilePath);
            var modelPath = model.FullPath;
            if (_cachedFactory is null || _cachedModel is not { } cached || !cached.IsSameFileVersion(model))
            {
                progress?.Report($"Carregando modelo {Path.GetFileName(modelPath)} na memória...");
                _cachedFactory?.Dispose();
                _cachedFactory = null;
                _cachedModel = null;

                _cachedFactory = WhisperFactory.FromPath(modelPath);
                _cachedModel = model;
            }

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report($"Transcrevendo áudio em PT-BR com {Path.GetFileName(modelPath)}...");
            var sw = Stopwatch.StartNew();

            var threads = Math.Max(1, Environment.ProcessorCount / 2);
            await using var processor = _cachedFactory.CreateBuilder()
                .WithLanguage("pt")
                .WithThreads(threads)
                .WithPrompt(TechnicalPtBrPrompt)
                .Build();

            await using var wavStream = File.OpenRead(wavPath);
            var segments = new List<string>();
            await foreach (var segment in processor.ProcessAsync(wavStream, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var text = segment.Text?.Trim();
                if (!string.IsNullOrEmpty(text))
                    segments.Add(text);
            }

            cancellationToken.ThrowIfCancellationRequested();
            sw.Stop();
            var transcript = string.Join(" ", segments);
            return new WhisperTranscriptionReport(transcript, Path.GetFileName(modelPath), sw.Elapsed);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _cachedFactory?.Dispose();
        _cachedFactory = null;
        _gate.Dispose();
    }
}

