using System.IO;
using MaestriniDev.Services.MusicTutor.Knowledge;

namespace MaestriniDev.Services.MusicTutor.Coordination;

/// <summary>
/// Mantém cache em memória do estado do catálogo RAG e da pasta de stems para evitar I/O síncrono em UpdateButtons().
/// </summary>
internal sealed class MusicCatalogStatusCache
{
    public bool HasCatalogSongs { get; private set; }
    public bool HasStemsOutputDir { get; private set; }
    private string? _lastStemsOutputDir;

    public void RefreshCatalog(MusicKnowledgeStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        HasCatalogSongs = store.LoadCatalog().Count > 0;
    }

    public void MarkCatalogHasSongs(bool hasSongs) => HasCatalogSongs = hasSongs;

    public void UpdateStemsOutputDir(string? path)
    {
        if (string.Equals(_lastStemsOutputDir, path, StringComparison.Ordinal))
            return;
        _lastStemsOutputDir = path;
        HasStemsOutputDir = !string.IsNullOrWhiteSpace(path) && Directory.Exists(path);
    }

    public void RefreshStemsOutputDir(string? path)
    {
        _lastStemsOutputDir = path;
        HasStemsOutputDir = !string.IsNullOrWhiteSpace(path) && Directory.Exists(path);
    }
}

