using System.IO;
using NAudio.Wave;

namespace MaestriniDev.Services.PetAi;

internal sealed class RecordingWaveFile : IDisposable
{
    private readonly string _destination;
    private readonly string _temporaryPath;
    private WaveFileWriter? _writer;
    private bool _published;

    public RecordingWaveFile(string destination, WaveFormat format)
    {
        _destination = Path.GetFullPath(destination);
        var directory = Path.GetDirectoryName(_destination)!;
        Directory.CreateDirectory(directory);
        _temporaryPath = Path.Combine(directory, $".pet-{Guid.NewGuid():N}.wav.tmp");

        var stream = new FileStream(_temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            _writer = new WaveFileWriter(stream, format);
        }
        catch
        {
            try { stream.Dispose(); }
            finally { DeleteTemporaryFile(); }
            throw;
        }
    }

    public void Write(byte[] buffer, int count)
    {
        var writer = _writer ?? throw new ObjectDisposedException(nameof(RecordingWaveFile));
        writer.Write(buffer, 0, count);
    }

    public void Publish()
    {
        ObjectDisposedException.ThrowIf(_writer is null, this);
        CloseWriter();
        File.Move(_temporaryPath, _destination, overwrite: true);
        _published = true;
    }

    public void Dispose()
    {
        try { CloseWriter(); }
        finally
        {
            if (!_published)
                DeleteTemporaryFile();
        }
    }

    private void CloseWriter()
    {
        var writer = _writer;
        _writer = null;
        writer?.Dispose();
    }

    private void DeleteTemporaryFile()
    {
        try { File.Delete(_temporaryPath); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
