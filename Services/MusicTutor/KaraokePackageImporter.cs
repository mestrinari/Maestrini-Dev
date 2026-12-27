using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace MaestriniDev.Services.MusicTutor;

internal static class KaraokePackageImporter
{
    // Keep sources so saved sessions continue working after the window closes.
    internal static async Task<StemMixerSession> ImportAsync(string zipPath, string libraryFolder, CancellationToken token = default)
    {
        var folder = Path.Combine(Path.GetFullPath(libraryFolder), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            await Task.Run(async () =>
            {
                using var zip = ZipFile.OpenRead(zipPath);
                if (zip.Entries.Count > 2048) throw new InvalidDataException("O pacote contém arquivos demais.");
                long total = 0;
                var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in zip.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    var target = Resolve(folder, entry.FullName);
                    if (!paths.Add(target)) throw new InvalidDataException("O pacote contém caminhos duplicados.");
                    total = checked(total + entry.Length);
                    if (total > 20L * 1024 * 1024 * 1024)
                        throw new InvalidDataException("O pacote excede o limite de 20 GiB.");
                }
                EnsureDiskSpaceAvailable(folder, total);
                foreach (var entry in zip.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    var target = Resolve(folder, entry.FullName);
                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                        Directory.CreateDirectory(target);
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        await using var source = entry.Open();
                        await using var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                        await source.CopyToAsync(destination, token).ConfigureAwait(false);
                    }
                }
            }, token).ConfigureAwait(false);
            var manifestPath = Path.Combine(folder, "karaoke.json");
            if (new FileInfo(manifestPath).Length > 1024 * 1024)
                throw new InvalidDataException("Manifesto do pacote muito grande.");
            using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(manifestPath).ConfigureAwait(false));
            var root = manifest.RootElement;
            if (root.GetProperty("format").GetString() != "panda-karaoke" || root.GetProperty("version").GetInt32() is not (1 or 2))
                throw new InvalidDataException("Formato de pacote Panda incompatível.");
            var sessionPath = Resolve(folder, root.GetProperty("session").GetString()!);
            var vocals = root.GetProperty("vocalsTrack").GetInt32();
            var offset = root.GetProperty("synchronizationOffsetMs").GetDouble();
            var session = await StemMixerSession.LoadAsync(sessionPath, token, allowMissing: true).ConfigureAwait(false);
            if (vocals < -1 || vocals >= session.Tracks.Length) throw new InvalidDataException("Índice de voz inválido no pacote.");
            session = session with { KaraokeOffsetMs = offset, KaraokeVocalsTrack = vocals >= 0 ? vocals : null };
            session.Validate();
            foreach (var track in session.Tracks)
            {
                Resolve(folder, Path.GetRelativePath(folder, track.Path));
                if (!File.Exists(track.Path)) throw new InvalidDataException($"Áudio ausente no pacote: {track.Name}.");
            }
            var lyrics = vocals < 0 ? null : await KaraokeSynchronizer.TryLoadAsync(
                KaraokeSynchronizer.ResolveSidecar(session.Tracks[vocals].Path,
                    KaraokeSynchronizer.DefaultSidecarPath(session.Tracks[vocals].Path), KaraokeSynchronizer.SidecarFileName, packaged: true),
                token, session.Tracks[vocals].Path).ConfigureAwait(false);
            if (root.GetProperty("version").GetInt32() == 1 && (lyrics is null || lyrics.Lines.Count == 0))
                throw new InvalidDataException("O pacote não contém uma letra sincronizada válida.");
            if (root.TryGetProperty("playbackLyrics", out var playbackPath) && playbackPath.ValueKind != JsonValueKind.Null)
            {
                var playback = await KaraokeSyllableAlignment.LoadForPlaybackAsync(Resolve(folder, playbackPath.GetString()!),
                    vocals < 0 ? null : session.Tracks[vocals].Path, token).ConfigureAwait(false);
                session = session with { PlaybackLyrics = playback };
            }
            if (vocals >= 0)
            {
                var pitchSidecar = KaraokeSynchronizer.ResolveSidecar(session.Tracks[vocals].Path,
                    VocalPitchAnalyzer.DefaultSidecarPath(session.Tracks[vocals].Path), VocalPitchAnalyzer.SidecarFileName, packaged: true);
                if (File.Exists(pitchSidecar) && await VocalPitchAnalyzer.TryLoadAsync(pitchSidecar, token, session.Tracks[vocals].Path).ConfigureAwait(false) is null)
                    throw new InvalidDataException("O pacote contém uma referência de afinação vocal inválida ou incompatível com o áudio.");
            }
            if (root.TryGetProperty("maestroSummary", out var summaryPath) && summaryPath.ValueKind != JsonValueKind.Null)
            {
                var summary = await PergunteAoMaestroIa.LoadSummaryAsync(Resolve(folder, summaryPath.GetString()!)).ConfigureAwait(false);
                session = session with { MaestroSummary = summary };
            }
            if (root.TryGetProperty("maestroContext", out var contextPath) && contextPath.ValueKind != JsonValueKind.Null)
            {
                var context = await MaestroReferenceStore.LoadPackageAsync(Resolve(folder, contextPath.GetString()!)).ConfigureAwait(false);
                session = session with { MaestroContext = context.Song, MaestroReferences = context.References };
            }
            else if (session.MaestroSummary is { } saved)
                session = session with { MaestroContext = saved.KnownSong, MaestroReferences = saved.References ?? [] };
            if (session.MaestroContext is null)
                session = session with { MaestroContext = new(session.MaestroSummary?.Title ?? Path.GetFileNameWithoutExtension(zipPath),
                    session.MaestroSummary?.Artist ?? "") };
            if (root.TryGetProperty("lyricsDraft", out var draftPath) && draftPath.ValueKind != JsonValueKind.Null)
            {
                var path = Resolve(folder, draftPath.GetString()!);
                if (new FileInfo(path).Length > 256 * 1024) throw new InvalidDataException("Rascunho de letra excessivo.");
                session = session with { LyricsDraft = await File.ReadAllTextAsync(path).ConfigureAwait(false) };
            }
            session = session with { PackagePath = Path.GetFullPath(zipPath) };
            await session.SaveAsync(sessionPath, token).ConfigureAwait(false);
            return session;
        }
        catch
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    internal static void EnsureDiskSpaceAvailable(string targetDirectory, long requiredBytes, long? simulatedAvailableBytes = null)
    {
        var requiredWithMargin = checked(Math.Max(0L, requiredBytes) + 64L * 1024 * 1024);
        if (simulatedAvailableBytes is long sim)
        {
            if (sim < requiredWithMargin)
                throw new IOException("Espaço em disco insuficiente para extrair o pacote Panda.");
            return;
        }
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(targetDirectory));
            if (string.IsNullOrWhiteSpace(root)) return;
            var drive = new DriveInfo(root);
            if (drive.IsReady && drive.AvailableFreeSpace < requiredWithMargin)
                throw new IOException("Espaço em disco insuficiente para extrair o pacote Panda.");
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
        }
    }

    private static string Resolve(string folder, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':'))
            throw new InvalidDataException("Caminho inválido no pacote.");
        var path = Path.GetFullPath(Path.Combine(folder, relative));
        if (!path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("O pacote contém um caminho fora da sua pasta.");
        return path;
    }
}
