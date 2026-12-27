using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace MaestriniDev.Services.MusicTutor;

internal static class KaraokePackageExporter
{
    internal static async Task ExportAsync(string destination, StemMixerSession session,
        KaraokeLyricsDocument? lyrics, int vocalsIndex, VocalPitchReference? pitch, double offsetMs,
        MaestroSongSummary? maestroSummary = null, MaestroSongContext? songContext = null,
        MaestroReferenceSheet[]? references = null, string? lyricsDraft = null)
    {
        destination = Path.GetFullPath(destination);
        if (lyrics is { Lines.Count: 0 }) lyrics = null;
        maestroSummary ??= session.MaestroSummary;
        lyricsDraft ??= session.LyricsDraft;
        if (lyrics is null && string.IsNullOrEmpty(lyricsDraft)) lyricsDraft = null;
        if (lyricsDraft is not null && Encoding.UTF8.GetByteCount(lyricsDraft) > 256 * 1024)
            throw new InvalidDataException("Rascunho de letra excede 256 KiB.");
        if (lyrics is not null && lyricsDraft == KaraokeSynchronizer.BuildEditableText(lyrics)) lyricsDraft = null;
        songContext ??= session.MaestroContext ?? maestroSummary?.KnownSong;
        references ??= session.MaestroReferences.Length > 0 ? session.MaestroReferences : maestroSummary?.References ?? [];
        var staging = Path.Combine(Path.GetTempPath(), "panda-karaoke-" + Guid.NewGuid().ToString("N"));
        var temporaryZip = Path.Combine(Path.GetDirectoryName(destination)!, ".panda-karaoke-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            Directory.CreateDirectory(Path.Combine(staging, "audio"));
            var tracks = new StemTrackState[session.Tracks.Length];
            for (var i = 0; i < tracks.Length; i++)
            {
                var track = session.Tracks[i];
                var target = Path.Combine(staging, "audio", $"{i + 1:D3}{Path.GetExtension(track.Path)}");
                await using (var source = File.OpenRead(track.Path))
                await using (var output = File.Create(target))
                    await source.CopyToAsync(output).ConfigureAwait(false);
                tracks[i] = track with { Path = target };
            }

            var playbackLyrics = session.PlaybackLyrics;
            if (playbackLyrics is not null)
            {
                KaraokeSyllableAlignment.ValidateForPlayback(playbackLyrics);
                if (vocalsIndex >= 0 && vocalsIndex < tracks.Length && playbackLyrics.SourceSha256 is { } expected)
                {
                    var actual = await Rhythm.StageArtifactStore.HashFileAsync(tracks[vocalsIndex].Path, CancellationToken.None).ConfigureAwait(false);
                    if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("A letra do player pertence a outro áudio. Sincronize novamente antes de salvar.");
                }
                var playbackFile = Path.Combine(staging, KaraokeSyllableAlignment.PlaybackFileName);
                await KaraokeSynchronizer.SaveAsync(playbackFile, playbackLyrics).ConfigureAwait(false);
                if (new FileInfo(playbackFile).Length > KaraokeSynchronizer.MaximumDocumentBytes)
                    throw new InvalidDataException("A letra silábica do player excede o tamanho aceito na importação.");
            }
            await (session with { Tracks = tracks, PlaybackLyrics = null, KaraokeOffsetMs = offsetMs, KaraokeVocalsTrack = vocalsIndex >= 0 ? vocalsIndex : null })
                .SaveAsync(Path.Combine(staging, "karaoke.pandamix")).ConfigureAwait(false);
            if (lyrics is not null && vocalsIndex >= 0)
            await KaraokeSynchronizer.SaveAsync(KaraokeSynchronizer.DefaultSidecarPath(tracks[vocalsIndex].Path), lyrics).ConfigureAwait(false);
            if (lyrics is not null)
            await File.WriteAllTextAsync(Path.Combine(staging, "letra.lrc"),
                KaraokeSynchronizer.ExportEnhancedLrc(lyrics), new UTF8Encoding(false)).ConfigureAwait(false);
            if (pitch is not null && vocalsIndex >= 0)
                await VocalPitchAnalyzer.SaveAsync(VocalPitchAnalyzer.DefaultSidecarPath(tracks[vocalsIndex].Path), pitch).ConfigureAwait(false);
            if (maestroSummary is not null)
                await PergunteAoMaestroIa.SaveSummaryAsync(Path.Combine(staging, "maestro.summary.json"), maestroSummary).ConfigureAwait(false);
            if (songContext is not null)
                await MaestroReferenceStore.SavePackageAsync(Path.Combine(staging, "maestro.context.json"), new(songContext, references)).ConfigureAwait(false);
            if (lyricsDraft is not null)
                await File.WriteAllTextAsync(Path.Combine(staging, "lyrics.draft.txt"), lyricsDraft).ConfigureAwait(false);
            var manifest = new
            {
                format = "panda-karaoke", version = lyrics is null || vocalsIndex < 0 ? 2 : 1, session = "karaoke.pandamix", lyrics = lyrics is null ? null : "letra.lrc",
                playbackLyrics = playbackLyrics is null ? null : KaraokeSyllableAlignment.PlaybackFileName,
                vocalsTrack = vocalsIndex, synchronizationOffsetMs = offsetMs,
                maestroSummary = maestroSummary is null ? null : "maestro.summary.json",
                maestroContext = songContext is null ? null : "maestro.context.json",
                lyricsDraft = lyricsDraft is null ? null : "lyrics.draft.txt"
            };
            await File.WriteAllTextAsync(Path.Combine(staging, "karaoke.json"),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true })).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(staging, "LEIA-ME.txt"),
                "Pacote de karaokê Panda\n\nAbra o arquivo .panda com duplo clique ou use Importar pacote Panda no painel de karaokê (.panda ou .zip).\nOu extraia o pacote e abra karaoke.pandamix no Panda.\n" +
                "A pasta audio contém as faixas originais, a letra sincronizada e as notas da voz quando disponíveis.\n" +
                "letra.lrc usa os tempos do áudio original da voz. Cortes e deslocamentos estão na sessão.\n" +
                FormattableString.Invariant($"Ajuste de sincronia: {offsetMs} ms (carregado automaticamente pelo Panda).\n") +
                "Mantenha os arquivos juntos para preservar as referências relativas.\n").ConfigureAwait(false);
            await Task.Run(() => ZipFile.CreateFromDirectory(staging, temporaryZip, CompressionLevel.Fastest, false)).ConfigureAwait(false);
            File.Move(temporaryZip, destination, overwrite: true);
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            try { if (File.Exists(temporaryZip)) File.Delete(temporaryZip); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
