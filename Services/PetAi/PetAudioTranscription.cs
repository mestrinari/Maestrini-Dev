using System.IO;
using Whisper.net.Ggml;

namespace MaestriniDev.Services.PetAi;

internal sealed class PetAudioTranscription : IDisposable
{
    private readonly WhisperTranscriptionService _windows = new();

    internal Task<string> WindowsAsync(string path, string modelPath, WhisperModelOption? option,
        IProgress<string>? progress, CancellationToken token) => Task.Run(async () =>
    {
        option ??= new WhisperModelOption(Path.GetFileName(modelPath), Path.GetFileName(modelPath), GgmlType.Base);
        var result = await _windows.TranscribeWavAsync(path, option, modelPath, progress, token).ConfigureAwait(false);
        return result.Transcript;
    }, token);

    internal Task<string> WslAsync(string path, string model, CancellationToken token) =>
        Task.Run(() => WslWhisperService.TranscribeAsync(path, model, token), token);

    public void Dispose() => _windows.Dispose();
}
