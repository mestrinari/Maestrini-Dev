using System.IO;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class BeatCheckpointSettings(string root)
{
    internal const string EnvironmentVariable = "MAESTRINI_BEAT_THIS_CHECKPOINT";
    private readonly string _savedPath = Path.Combine(root, "beat-this-checkpoint.txt");
    internal string DefaultPath { get; } = Path.Combine(root, "Models", "BeatThis", "final0.ckpt");

    internal string? Resolve(string? environmentValue)
    {
        if (!string.IsNullOrWhiteSpace(environmentValue))
            return environmentValue.Trim();

        try
        {
            if (File.Exists(_savedPath) && new FileInfo(_savedPath).Length <= 8192)
            {
                var saved = File.ReadAllText(_savedPath).Trim();
                if (IsAvailable(saved)) return saved;
                if (saved.Length > 0 && !IsAvailable(DefaultPath)) return saved;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An inaccessible preference should not prevent the window from opening.
        }

        return IsAvailable(DefaultPath) ? DefaultPath : null;
    }

    internal static bool IsAvailable(string? path) => !string.IsNullOrWhiteSpace(path)
        && Path.IsPathFullyQualified(path)
        && (!OperatingSystem.IsWindows() || path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':')
        && string.Equals(Path.GetExtension(path), ".ckpt", StringComparison.OrdinalIgnoreCase)
        && File.Exists(path);

    internal void Save(string path)
    {
        if (!IsAvailable(path))
            throw new FileNotFoundException("O checkpoint local .ckpt não foi encontrado.", path);

        Directory.CreateDirectory(Path.GetDirectoryName(_savedPath)!);
        var temporary = _savedPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, path);
            File.Move(temporary, _savedPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
