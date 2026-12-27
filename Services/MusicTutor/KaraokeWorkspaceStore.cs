using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace MaestriniDev.Services.MusicTutor;

internal sealed record KaraokeWorkspaceTab(StemMixerSession Session, KaraokeLyricsDocument? Lyrics, VocalPitchReference? Pitch,
    string Draft, MaestroSongContext? Context, MaestroSongSummary? Summary, MaestroReferenceSheet[] References,
    string? PackagePath, bool Dirty, bool KaraokeVisible, double ToleranceCents, double TimeTolerance,
    bool AllowOctave, bool FollowChords, string Strictness = "normal", string LyricsModel = "large-v3", string Language = "auto",
    bool Ctc = true, bool EditorVisible = false);
internal sealed record KaraokeWorkspaceSnapshot(int Version, int SelectedTab, KaraokeWorkspaceTab[] Tabs, string SeparationModel = "htdemucs_6s");

internal sealed class KaraokeWorkspaceStore(string directory)
{
    internal static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Panda", "Karaoke", "Workspace");
    private readonly string _directory = Path.GetFullPath(directory);
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Dictionary<string, (long Length, DateTime Modified, string Copy)> _copies = new(StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = false, AllowDuplicateProperties = false };
    private string Manifest => Path.Combine(_directory, "workspace.json");

    internal async Task SaveAsync(KaraokeWorkspaceSnapshot snapshot, CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (snapshot.Version != 1 || snapshot.Tabs.Length > 64) throw new InvalidDataException("A recuperação suporta até 64 abas.");
            Directory.CreateDirectory(Path.Combine(_directory, "audio"));
            var tabs = new List<KaraokeWorkspaceTab>();
            foreach (var tab in snapshot.Tabs)
            {
                var tracks = new List<StemTrackState>();
                foreach (var track in tab.Session.Tracks)
                    tracks.Add(track with { Path = await PreserveAudioAsync(track.Path, token).ConfigureAwait(false) });
                tabs.Add(tab with { Session = tab.Session with { Tracks = tracks.ToArray() } });
            }
            var temporary = Manifest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
                {
                    await JsonSerializer.SerializeAsync(stream, snapshot with { Tabs = tabs.ToArray() }, Options, token).ConfigureAwait(false);
                    await stream.FlushAsync(token).ConfigureAwait(false);
                    stream.Flush(flushToDisk: true);
                }
                token.ThrowIfCancellationRequested();
                if (new FileInfo(temporary).Length > 128L * 1024 * 1024)
                {
                    var compactedTabs = tabs.Select(t => t with { Session = t.Session.CompactHistoryForLimit(32 * 1024 * 1024) }).ToArray();
                    File.Delete(temporary);
                    await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
                    {
                        await JsonSerializer.SerializeAsync(stream, snapshot with { Tabs = compactedTabs }, Options, token).ConfigureAwait(false);
                        await stream.FlushAsync(token).ConfigureAwait(false);
                        stream.Flush(flushToDisk: true);
                    }
                    token.ThrowIfCancellationRequested();
                }
                if (new FileInfo(temporary).Length > 128L * 1024 * 1024)
                    throw new InvalidDataException("A recuperação excede 128 MiB. Salve os pacotes e feche algumas abas para reduzir o tamanho.");
                if (File.Exists(Manifest))
                {
                    bool valid;
                    try { await ReadSnapshotAsync(Manifest, token).ConfigureAwait(false); valid = true; }
                    catch (Exception error) when (IsReadFailure(error)) { valid = false; }
                    if (valid) File.Replace(temporary, Manifest, Manifest + ".previous");
                    else File.Move(temporary, Manifest, overwrite: true);
                }
                else File.Move(temporary, Manifest);
                try { PruneUnreferencedAudio(TimeSpan.FromMinutes(15)); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        finally { _gate.Release(); }
    }

    internal int PruneUnreferencedAudio(TimeSpan? minimumAge = null)
    {
        var audioRoot = Path.Combine(_directory, "audio");
        if (!Directory.Exists(audioRoot)) return 0;

        var manifests = new[] { Manifest, Manifest + ".previous" }.Where(File.Exists).ToArray();
        if (manifests.Length == 0) return 0;

        var referencedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var manifestPath in manifests)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
                if (!doc.RootElement.TryGetProperty("tabs", out var tabsEl) || tabsEl.ValueKind != JsonValueKind.Array)
                    return 0;
                foreach (var tabEl in tabsEl.EnumerateArray())
                {
                    if (!tabEl.TryGetProperty("session", out var sessEl) || !sessEl.TryGetProperty("tracks", out var tracksEl) || tracksEl.ValueKind != JsonValueKind.Array)
                        continue;
                    foreach (var trackEl in tracksEl.EnumerateArray())
                    {
                        if (trackEl.TryGetProperty("path", out var pathEl) && pathEl.GetString() is { Length: > 0 } trackPath)
                        {
                            var dir = Path.GetDirectoryName(Path.GetFullPath(trackPath));
                            if (!string.IsNullOrEmpty(dir)) referencedFolders.Add(dir);
                        }
                    }
                }
            }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return 0;
            }
        }

        var age = minimumAge ?? TimeSpan.FromMinutes(10);
        var cutoff = DateTime.UtcNow - age;
        var pruned = 0;
        foreach (var dir in Directory.EnumerateDirectories(audioRoot))
        {
            var name = Path.GetFileName(dir);
            if (name.Length != 64 || !name.All(Uri.IsHexDigit)) continue;
            var fullFolder = Path.GetFullPath(dir);
            if (referencedFolders.Contains(fullFolder)) continue;

            if (age > TimeSpan.Zero)
            {
                var dirTime = Directory.GetLastWriteTimeUtc(fullFolder);
                var wavPath = Path.Combine(fullFolder, "source.wav");
                var wavTime = File.Exists(wavPath) ? File.GetLastWriteTimeUtc(wavPath) : dirTime;
                if (dirTime > cutoff || wavTime > cutoff) continue;
            }

            Directory.Delete(fullFolder, recursive: true);
            foreach (var key in _copies.Where(kv => string.Equals(Path.GetDirectoryName(kv.Value.Copy), fullFolder, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToArray())
                _copies.Remove(key);
            pruned++;
        }
        return pruned;
    }

    private async Task<string> PreserveAudioAsync(string source, CancellationToken token)
    {
        var info = new FileInfo(source);
        var ownedAudio = Path.Combine(_directory, "audio");
        if (string.Equals(info.Directory?.Parent?.FullName, ownedAudio, StringComparison.OrdinalIgnoreCase)
            && info.Directory?.Name.Length == 64 && info.Name == "source.wav") return info.FullName;
        if (!info.Exists) throw new FileNotFoundException("Áudio ausente ao salvar as abas.", source);
        if (_copies.TryGetValue(info.FullName, out var known) && known.Length == info.Length && known.Modified == info.LastWriteTimeUtc && File.Exists(known.Copy)) return known.Copy;
        var length = info.Length; var modified = info.LastWriteTimeUtc;
        var temporary = Path.Combine(_directory, "audio", Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            // Copy and hash together so the snapshot names precisely the bytes preserved on disk.
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, FileOptions.Asynchronous))
            {
                var buffer = new byte[131072]; int read;
                while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                { hash.AppendData(buffer, 0, read); await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false); }
            }
            var folder = Path.Combine(_directory, "audio", Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant());
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, "source.wav");
            if (!File.Exists(target)) File.Move(temporary, target);
            _copies[info.FullName] = (length, modified, target);
            return target;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal async Task<KaraokeWorkspaceSnapshot?> LoadAsync(CancellationToken token = default)
    {
        Exception? failure = null;
        foreach (var path in new[] { Manifest, Manifest + ".previous" })
        {
            if (!File.Exists(path)) continue;
            try
            {
                return await ReadSnapshotAsync(path, token).ConfigureAwait(false);
            }
            catch (Exception error) when (IsReadFailure(error)) { failure = error; }
        }
        if (failure is not null) throw new InvalidDataException("Não foi possível ler a recuperação das abas. Os arquivos anteriores foram preservados.", failure);
        return null;
    }
    private static bool IsReadFailure(Exception error) =>
        error is JsonException or IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or FormatException;

    private static async Task<KaraokeWorkspaceSnapshot> ReadSnapshotAsync(string path, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        if (stream.Length > 128L * 1024 * 1024) throw new InvalidDataException("Recuperação de abas excede 128 MiB.");
        var snapshot = await JsonSerializer.DeserializeAsync<KaraokeWorkspaceSnapshot>(stream, Options, token).ConfigureAwait(false);
        if (snapshot is null || snapshot.Version != 1 || snapshot.Tabs is null || snapshot.Tabs.Length > 64 ||
            snapshot.Tabs.Any(tab => tab?.Session is null))
            throw new InvalidDataException("Arquivo de recuperação de abas inválido.");
        foreach (var tab in snapshot.Tabs)
        {
            tab.Session.Validate();
            if (tab.Lyrics is { } lyrics) KaraokeSynchronizer.Validate(lyrics);
            if (tab.Pitch is { } pitch) VocalPitchAnalyzer.Validate(pitch);
        }
        return snapshot;
    }
}
