using System.IO;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class RhythmTextExport
{
    internal static async Task WriteAsync(string destination, string audio, string extension,
        Func<Stream, CancellationToken, Task> write, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        destination = Path.GetFullPath(destination);
        if (!string.Equals(Path.GetExtension(destination), extension, StringComparison.OrdinalIgnoreCase)
            || string.Equals(destination, Path.GetFullPath(audio),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new IOException($"Escolha um arquivo {extension} distinto do áudio original.");

        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".music-export-{Guid.NewGuid():N}.tmp");
        var ownsTemporary = false;
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous))
            {
                ownsTemporary = true;
                await write(output, token).ConfigureAwait(false);
            }

            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
            ownsTemporary = false;
        }
        finally
        {
            if (ownsTemporary) File.Delete(temporary);
        }
    }
}
