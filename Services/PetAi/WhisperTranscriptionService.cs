using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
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
    private readonly WhisperFactoryCache<WhisperFactory> _models = new();
    // Accessed only inside WhisperFactoryCache's gate, alongside the loaded factory.
    private string? _modelSha256;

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

    public Task<WhisperTranscriptionReport> TranscribeWithModelAsync(
        string wavPath,
        WhisperModelOption selectedOption,
        string? customModelFilePath = null,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default) =>
        TranscribeAsync(wavPath, selectedOption, customModelFilePath, progress, prepare: false, cancellationToken);

    internal Task<WhisperTranscriptionReport> TranscribeWavAsync(
        string wavPath, WhisperModelOption selectedOption, string modelPath, IProgress<string>? progress,
        CancellationToken cancellationToken) =>
        TranscribeAsync(wavPath, selectedOption, modelPath, progress, prepare: true, cancellationToken);

    private Task<WhisperTranscriptionReport> TranscribeAsync(
        string wavPath, WhisperModelOption selectedOption, string? customModelFilePath,
        IProgress<string>? progress, bool prepare, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wavPath);
        ArgumentNullException.ThrowIfNull(selectedOption);

        var selectedPath = string.IsNullOrWhiteSpace(customModelFilePath)
            ? GetModelFilePath(selectedOption)
            : customModelFilePath;

        return new AsrRun("whisper.net", Path.GetFileName(selectedPath)).ExecuteAsync(run =>
            PetOperationDeadline.RunAsync(async token =>
            {
                var profile = run.ResolveProfile();
                if (!File.Exists(wavPath))
                    throw new FileNotFoundException("Arquivo WAV para transcrição não encontrado.", wavPath);
                if (prepare)
                    _ = WhisperLocalModel.Read(selectedPath);
                using var prepared = prepare ? PreparedWaveInput.PrepareForWhisper(wavPath, token) : null;
                return await ExecuteAsync(prepared?.Path ?? wavPath, selectedPath, profile, run, progress, token)
                    .ConfigureAwait(false);
            }, TimeSpan.FromMinutes(10), "A transcrição com o Whisper no Windows excedeu 10 minutos.", cancellationToken));
    }

    private async Task<WhisperTranscriptionReport> ExecuteAsync(string wavPath, string selectedPath,
        AsrProfile profile, AsrRun run, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        await using var wavStream = File.OpenRead(wavPath);
        run.AudioSha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(wavStream, cancellationToken).ConfigureAwait(false));
        wavStream.Position = 0;

        return await _models.UseAsync(selectedPath, modelPath =>
        {
            progress?.Report($"Carregando modelo {Path.GetFileName(modelPath)} na memória...");
            cancellationToken.ThrowIfCancellationRequested();
            using var weights = File.OpenRead(modelPath);
            _modelSha256 = Convert.ToHexStringLower(SHA256.HashData(weights));
            cancellationToken.ThrowIfCancellationRequested();
            return WhisperFactory.FromPath(modelPath);
        }, async (factory, modelPath, token) =>
        {
            progress?.Report($"Transcrevendo áudio com {Path.GetFileName(modelPath)}...");
            var sw = Stopwatch.StartNew();

            var threads = profile.WhisperNet.CpuThreads ?? Math.Max(1, Environment.ProcessorCount / 2);
            using var inferenceCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            var builder = factory.CreateBuilder().WithLanguage(profile.Language).WithThreads(threads);
            if (profile.WhisperNet.InitialPrompt is { } prompt)
                builder.WithPrompt(prompt);
            await using var processor = builder.Build();
            run.Observation = new(null, JsonSerializer.SerializeToElement(new
            {
                language = profile.Language, configuredCpuThreads = threads,
                initialPrompt = profile.WhisperNet.InitialPrompt, device = (string?)null, computeType = (string?)null
            }), JsonSerializer.SerializeToElement(new
            {
                whisperNet = typeof(WhisperFactory).Assembly.GetName().Version?.ToString()
            }), run.AudioSha256, _modelSha256, null, null);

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

