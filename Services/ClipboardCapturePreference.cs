using System;
using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services;

internal sealed class ClipboardCapturePreference
{
    private const long MaximumFileBytes = 4096;
    private volatile string? _warning;

    public string Path { get; }
    public bool IsPaused { get; private set; }
    public bool PausePending { get; private set; }
    public string? Warning => _warning;

    public ClipboardCapturePreference(string path)
    {
        Path = System.IO.Path.GetFullPath(path);

        try
        {
            IsPaused = ClipboardJsonStorage.Read<bool?>(Path, MaximumFileBytes)
                ?? throw new InvalidDataException("Preferência de captura ausente no arquivo.");
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            // Sem preferência anterior, conserva o padrão de captura ativa.
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            IsPaused = true;
            _warning = "A preferência de captura está ilegível. A captura fica pausada até você retomá-la.";
        }
    }

    public void SetPaused(bool paused)
    {
        if (paused)
            IsPaused = true;

        try
        {
            ClipboardJsonStorage.Write(Path, paused, maximumBytes: MaximumFileBytes);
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
