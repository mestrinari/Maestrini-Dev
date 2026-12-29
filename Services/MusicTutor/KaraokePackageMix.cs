using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MaestriniDev.Services.MusicTutor;

internal static class KaraokePackageMix
{
    internal static async Task SaveAsync(string packagePath, StemMixerSession mix)
    {
        var path = Path.GetFullPath(packagePath);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".panda-mix-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var source = File.OpenRead(path))
            await using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                await source.CopyToAsync(target);
            await Task.Run(() => UpdateSession(temporary, mix));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static void UpdateSession(string path, StemMixerSession mix)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        using var manifest = JsonDocument.Parse(Read(archive.GetEntry("karaoke.json")));
        var root = manifest.RootElement;
        if (root.GetProperty("format").GetString() != "panda-karaoke" ||
            root.GetProperty("version").GetInt32() is not (1 or 2))
            throw new InvalidDataException("Formato de pacote Panda incompatível.");
        var name = root.GetProperty("session").GetString()
            ?? throw new InvalidDataException("Sessão ausente no pacote.");
        var entry = archive.GetEntry(name);
        var session = JsonNode.Parse(Read(entry))?.AsObject()
            ?? throw new InvalidDataException("Sessão inválida no pacote.");
        if (session["tracks"] is not JsonArray tracks || tracks.Count != mix.Tracks.Length)
            throw new InvalidOperationException("As trilhas mudaram. Use Salvar alterações para gravar a sessão completa.");
        for (var i = 0; i < tracks.Count; i++)
        {
            var track = tracks[i]!.AsObject();
            var current = mix.Tracks[i];
            var id = track["trackId"]?.GetValue<string>();
            if (id is not null ? id != current.TrackId : track["name"]?.GetValue<string>() != current.Name)
                throw new InvalidOperationException("As trilhas mudaram. Use Salvar alterações para gravar a sessão completa.");
            track["enabled"] = current.Enabled;
            track["muted"] = current.Muted;
            track["solo"] = current.Solo;
            track["volumeDb"] = current.VolumeDb;
            track["pan"] = current.Pan;
        }
        session["masterDb"] = mix.MasterDb;
        entry!.Delete();
        using var output = archive.CreateEntry(name, CompressionLevel.Fastest).Open();
        JsonSerializer.Serialize(output, session);
    }

    private static string Read(ZipArchiveEntry? entry)
    {
        using var reader = new StreamReader(entry?.Open() ?? throw new InvalidDataException("Sessão ausente no pacote."));
        return reader.ReadToEnd();
    }
}
