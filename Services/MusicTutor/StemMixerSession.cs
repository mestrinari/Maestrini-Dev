using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services.MusicTutor;

internal sealed record StemTrackState(string Name, string Path, bool Enabled, bool Muted, bool Solo,
    float VolumeDb, float Pan, double TrimStart, double TrimEnd, double Offset, double FadeIn = 0, double FadeOut = 0)
{
    internal StemMixTrack CreateTrack() => new(Name, Path, Enabled)
    {
        Muted = Muted,
        Solo = Solo,
        VolumeDb = VolumeDb,
        Pan = Pan
    };
}

internal sealed record StemMixerSession(int Version, StemTrackState[] Tracks, float MasterDb, double Playhead,
    bool Wasapi, int BufferMs, string DriverLatency, StemLoopRegion? Loop = null)
{
    internal const string Extension = ".pandamix";
    private const int MaximumBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false
    };

    internal void Validate()
    {
        if (Version != 1 || Tracks is null || Tracks.Length is < 1 or > 256
            || !float.IsFinite(MasterDb) || MasterDb is < -60 or > 6
            || !double.IsFinite(Playhead) || Playhead < 0
            || BufferMs is not (120 or 200 or 400) || DriverLatency is not ("low" or "default" or "stable"))
            throw new InvalidDataException("A sessão da mesa está inválida ou usa uma versão incompatível.");
        if (Loop is { } loop && (!double.IsFinite(loop.Start) || !double.IsFinite(loop.End) || loop.Start < 0
            || loop.End <= loop.Start))
            throw new InvalidDataException("A sessão contém um intervalo de loop inválido.");

        foreach (var track in Tracks)
        {
            if (track is null || string.IsNullOrWhiteSpace(track.Name) || string.IsNullOrWhiteSpace(track.Path)
                || !float.IsFinite(track.VolumeDb) || track.VolumeDb is < -60 or > 6
                || !float.IsFinite(track.Pan) || track.Pan is < -1 or > 1
                || !double.IsFinite(track.TrimStart) || !double.IsFinite(track.TrimEnd) || track.TrimStart < 0
                || track.TrimEnd < track.TrimStart || !double.IsFinite(track.FadeIn) || !double.IsFinite(track.FadeOut)
                || track.FadeIn < 0 || track.FadeOut < 0 || !double.IsFinite(track.Offset) || track.Offset is < 0 or > 86400)
                throw new InvalidDataException("A sessão contém uma faixa com ajustes inválidos.");
        }
    }

    internal async Task SaveAsync(string path, CancellationToken token = default)
    {
        Validate();
        path = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Salve a sessão com a extensão .pandamix.");
        var folder = Path.GetDirectoryName(path)!;
        var relative = this with
        {
            Tracks = Tracks.Select(track => track with { Path = Path.GetRelativePath(folder, track.Path) }).ToArray()
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(relative, JsonOptions);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("A sessão excede o limite de 1 MiB.");
        var temporary = Path.Combine(folder, $".panda-mesa-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    internal static async Task<StemMixerSession> LoadAsync(string path, CancellationToken token = default)
    {
        path = Path.GetFullPath(path);
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        if (input.Length > MaximumBytes)
            throw new InvalidDataException("A sessão excede o limite de 1 MiB.");
        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        if (input.ReadByte() != -1)
            throw new InvalidDataException("O arquivo mudou durante a leitura.");
        var session = JsonSerializer.Deserialize<StemMixerSession>(bytes, JsonOptions)
            ?? throw new InvalidDataException("O arquivo de sessão está vazio.");
        session.Validate();
        var folder = Path.GetDirectoryName(path)!;
        var tracks = session.Tracks.Select(track => track with { Path = Path.GetFullPath(track.Path, folder) }).ToArray();
        var missing = tracks.FirstOrDefault(track => !File.Exists(track.Path));
        if (missing is not null)
            throw new FileNotFoundException($"WAV ausente na sessão: {missing.Name}. Caminho esperado: {missing.Path}", missing.Path);
        return session with { Tracks = tracks };
    }
}
