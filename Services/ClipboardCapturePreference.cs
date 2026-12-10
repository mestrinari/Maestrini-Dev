using System;
using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services;

internal sealed class ClipboardCapturePreference
{
    private const long MaximumFileBytes = 4096;
    private readonly CapturePauseMarker _pauseMarker;
    private volatile string? _warning;
    private bool _requiresResume;

    public string Path { get; }
    public bool IsPaused { get; private set; }
    public bool PausePending { get; private set; }
    public string? Warning => _warning;

    public ClipboardCapturePreference(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        _pauseMarker = new CapturePauseMarker(Path);
        Reload();
    }

    public void Reload()
    {
        if (PausePending) return;
        if (_requiresResume || _pauseMarker.Exists())
        {
            PauseUntilResumed();
            return;
        }

        try
        {
            IsPaused = ClipboardJsonStorage.Read<bool?>(Path, MaximumFileBytes)
                ?? throw new InvalidDataException("Preferência de captura ausente no arquivo.");
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            IsPaused = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            PauseUntilResumed();
            _pauseMarker.Record();
        }
    }

    private void PauseUntilResumed()
    {
        _requiresResume = true;
        IsPaused = true;
        _warning = "A preferência de captura está ilegível. A captura fica pausada até você retomá-la.";
    }

    public void SetPaused(bool paused)
    {
        if (paused)
            IsPaused = true;

        try
        {
            ClipboardJsonStorage.Write(Path, paused, maximumBytes: MaximumFileBytes);
            _pauseMarker.Clear();
            _requiresResume = false;
            IsPaused = paused;
            PausePending = false;
            _warning = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            IsPaused = true;
            PausePending |= paused;
            _warning = PausePending
                ? "A pausa vale nesta sessão. Salve-a novamente para que continue valendo ao reiniciar."
                : "Não foi possível salvar a retomada. A captura continua pausada.";
        }
    }
}
