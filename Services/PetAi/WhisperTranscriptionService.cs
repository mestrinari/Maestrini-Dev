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
    private string? _cachedModelPath;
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

    public string ModelsFolder { get; }

    public WhisperTranscriptionService()
    {
        ModelsFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaestriniDev",
            "PetAi",
            "Models");
        Directory.CreateDirectory(ModelsFolder);
    }

    public string GetModelFilePath(WhisperModelOption option) =>
        Path.Combine(ModelsFolder, option.FileName);

    public bool IsModelDownloaded(WhisperModelOption option)
    {
        var path = GetModelFilePath(option);
        return File.Exists(path) && new FileInfo(path).Length > 0;
    }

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

        var modelPath = await ResolveModelPathAsync(selectedOption, customModelFilePath, progress, cancellationToken);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_cachedFactory is null || !string.Equals(_cachedModelPath, modelPath, StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report($"Carregando modelo {Path.GetFileName(modelPath)} na memória...");
                _cachedFactory?.Dispose();
                _cachedFactory = null;
                _cachedModelPath = null;

                _cachedFactory = WhisperFactory.FromPath(modelPath);
                _cachedModelPath = modelPath;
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

    private async Task<string> ResolveModelPathAsync(
        WhisperModelOption selectedOption,
        string? customModelFilePath,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(customModelFilePath))
        {
            if (!File.Exists(customModelFilePath))
                throw new FileNotFoundException("Modelo GGML local selecionado não encontrado.", customModelFilePath);

            return customModelFilePath;
        }

        var modelPath = GetModelFilePath(selectedOption);
        if (IsModelDownloaded(selectedOption))
            return modelPath;

        Directory.CreateDirectory(ModelsFolder);
        var tempPath = modelPath + ".downloading";
        try
        {
            progress?.Report($"Baixando modelo {selectedOption.FileName} (1ª execução)...");
            await using var downloadStream = await WhisperGgmlDownloader.GetGgmlModelAsync(
                selectedOption.GgmlType,
                selectedOption.Quantization,
                cancellationToken);
            await using (var fileStream = File.Create(tempPath))
            {
                await downloadStream.CopyToAsync(fileStream, cancellationToken);
            }

            File.Move(tempPath, modelPath, overwrite: true);
            return modelPath;
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Ignore cleanup errors.
                }
            }

            throw;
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

