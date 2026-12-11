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

    private readonly WhisperFactoryCache<WhisperFactory> _models = new();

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
        ArgumentException.ThrowIfNullOrWhiteSpace(wavPath);
        ArgumentNullException.ThrowIfNull(selectedOption);

        if (!File.Exists(wavPath))
            throw new FileNotFoundException("Arquivo WAV para transcrição não encontrado.", wavPath);

        var selectedPath = string.IsNullOrWhiteSpace(customModelFilePath)
            ? GetModelFilePath(selectedOption)
            : customModelFilePath;

        return await _models.UseAsync(selectedPath, modelPath =>
        {
            progress?.Report($"Carregando modelo {Path.GetFileName(modelPath)} na memória...");
            cancellationToken.ThrowIfCancellationRequested();
            return WhisperFactory.FromPath(modelPath);
        }, async (factory, modelPath, token) =>
        {
            progress?.Report($"Transcrevendo áudio em PT-BR com {Path.GetFileName(modelPath)}...");
            var sw = Stopwatch.StartNew();

            var threads = Math.Max(1, Environment.ProcessorCount / 2);
            using var inferenceCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            await using var processor = factory.CreateBuilder()
                .WithLanguage("pt")
                .WithThreads(threads)
                .WithPrompt(TechnicalPtBrPrompt)
                .Build();

            await using var wavStream = File.OpenRead(wavPath);
            var transcript = new WhisperTranscript();
            await foreach (var segment in processor.ProcessAsync(wavStream, inferenceCancellation.Token))
            {
                token.ThrowIfCancellationRequested();
                if (!transcript.TryAppend(segment.Text))
                {
                    inferenceCancellation.Cancel();
                    token.ThrowIfCancellationRequested();
                    throw WhisperTranscript.LimitExceeded("Whisper no Windows");
                }
            }

            token.ThrowIfCancellationRequested();
            sw.Stop();
            return new WhisperTranscriptionReport(transcript.ToString(), Path.GetFileName(modelPath), sw.Elapsed);
        }, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose() => _models.Dispose();
}

