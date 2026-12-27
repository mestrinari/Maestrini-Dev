using System.IO;

namespace MaestriniDev.Services.MusicTutor;

internal sealed record PandaLibraryItem(string Path, string Name);

internal static class PandaPackageLibrary
{
    internal static PandaLibraryItem[] List(string folder, CancellationToken token = default) =>
        Directory.EnumerateFiles(System.IO.Path.GetFullPath(folder), "*", SearchOption.TopDirectoryOnly)
            .Where(path => System.IO.Path.GetExtension(path).Equals(".panda", StringComparison.OrdinalIgnoreCase))
            .Select(path =>
            {
                token.ThrowIfCancellationRequested();
                return new PandaLibraryItem(path, System.IO.Path.GetFileName(path));
            }).OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
}
