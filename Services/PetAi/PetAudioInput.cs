using System.IO;

namespace MaestriniDev.Services.PetAi;

internal sealed class PetAudioInput : IDisposable
{
    private readonly AudioRecorderService _capture;
    private readonly string _recordings;
    internal PetAudioInput(AudioRecorderService? capture = null, string? recordings = null)
    {
        _capture = capture ?? new AudioRecorderService();
        _recordings = recordings ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaestriniDev", "PetAi", "Recordings");
    }

    internal string? SelectedPath { get; private set; }
    internal long Revision { get; private set; }
    internal Task<string>? RecordingCompletion => _capture.RecordingCompletion;
    internal bool ReachedDurationLimit => _capture.ReachedDurationLimit;
    internal bool IsPaused => _capture.IsPaused;

    internal void StartRecording(int device, string? slot = null)
    {
        var prefix = slot is null ? "pet" : "slot-" + slot;
        if (prefix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Identificador de gravação inválido.");
        var path = Path.Combine(_recordings, $"{prefix}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.wav");
        _capture.StartRecording(path, device);
    }

    internal bool PauseRecording() => _capture.PauseRecording();
    internal bool ResumeRecording() => _capture.ResumeRecording();
    internal Task AbortRecordingAsync() => _capture.AbortRecordingAsync();
    internal Task<string> StopRecordingAsync() => _capture.StopRecordingAsync();

    internal void Import(string path)
    {
        using var validated = PreparedWaveInput.OpenForTranscription(path, CancellationToken.None);
        SelectedPath = validated.Name;
        Revision++;
    }

    public void Dispose() => _capture.Dispose();
}
