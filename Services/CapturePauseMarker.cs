using System.IO;

namespace MaestriniDev.Services;

internal sealed class CapturePauseMarker(string preferencePath)
{
    private readonly string _path = preferencePath + ".capture-paused";

    public bool Exists()
    {
        try
        {
            _ = File.GetAttributes(_path);
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return true; }
    }

    public void Record()
    {
        try
        {
            using var marker = File.Open(_path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
            marker.Flush(flushToDisk: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The caller keeps the capture paused even when the marker cannot be written.
        }
    }

    public void Clear() => File.Delete(_path);
}
