using System.IO;

namespace MaestriniDev.Services.PetAi;

internal readonly record struct WhisperLocalModel(string FullPath, long Length, DateTime LastWriteTimeUtc)
{
    public static string DefaultDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "PetAi", "Models");

    public static WhisperLocalModel Read(string path)
    {
        var file = new FileInfo(Path.GetFullPath(path));
        if (!file.Exists)
            throw new FileNotFoundException("Modelo Whisper local não encontrado. Selecione um arquivo instalado.", file.FullName);
        if (file.Length == 0)
            throw new InvalidDataException("O arquivo do modelo Whisper está vazio. Selecione outro modelo local.");

        return new WhisperLocalModel(file.FullName, file.Length, file.LastWriteTimeUtc);
    }

    public static bool IsAvailable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            _ = Read(path);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            return false;
        }
    }

    public bool IsSameFileVersion(WhisperLocalModel other) =>
        string.Equals(FullPath, other.FullPath, StringComparison.OrdinalIgnoreCase) &&
        Length == other.Length && LastWriteTimeUtc == other.LastWriteTimeUtc;
}
