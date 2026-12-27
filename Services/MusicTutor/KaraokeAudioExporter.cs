using System.IO;
using MaestriniDev.Services.Media;
using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor;

internal static class KaraokeAudioExporter
{
    internal static StemMixerSession SelectTracks(StemMixerSession session, IReadOnlyList<int> indices, bool applyLevels)
    {
        if (indices.Count == 0 || indices.Distinct().Count() != indices.Count || indices.Any(i => i < 0 || i >= session.Tracks.Length))
            throw new ArgumentException("Selecione ao menos uma faixa válida, sem repetições.");
        return session with
        {
            Tracks = indices.Select(i => session.Tracks[i] with
            {
                Enabled = true, Muted = false, Solo = false,
                VolumeDb = applyLevels ? session.Tracks[i].VolumeDb : 0,
                Pan = applyLevels ? session.Tracks[i].Pan : 0
            }).ToArray(),
            MasterDb = applyLevels ? session.MasterDb : 0,
            KaraokeVocalsTrack = null, Loop = null, RepeatLoop = false, LoopEndsAtMixEnd = false,
            Export = StemExportSettings.Default, Playhead = 0
        };
    }

    internal static async Task ExportAsync(StemMixerSession source, IReadOnlyList<int> indices, string destination,
        bool applyLevels, bool normalize, CancellationToken token, IProgress<int>? progress = null)
    {
        var extension = Path.GetExtension(destination).ToLowerInvariant();
        if (extension is not (".wav" or ".mp3")) throw new ArgumentException("Escolha MP3 ou WAV.");
        destination = Path.GetFullPath(destination);
        if (source.Tracks.Any(t => string.Equals(Path.GetFullPath(t.Path), destination, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("O destino não pode substituir um áudio da sessão.");
        var selected = SelectTracks(source, indices, applyLevels);
        var temporary = Path.Combine(Path.GetTempPath(), $"panda-audio-{Guid.NewGuid():N}.wav");
        try
        {
            await Task.Run(() => StemMixdown.Export(selected, extension == ".wav" ? destination : temporary, token,
                progress, extension == ".wav" ? StemMixdown.Encoding.Pcm24 : StemMixdown.Encoding.Pcm16,
                normalizeDb: normalize ? -1 : null), token).ConfigureAwait(false);
            if (extension == ".mp3")
            {
                if (OperatingSystem.IsWindows())
                {
                    try
                    {
                        await Task.Run(() => EncodeMp3(temporary, destination, token), token).ConfigureAwait(false);
                        return;
                    }
                    catch (Exception error) when (error is System.Runtime.InteropServices.COMException or InvalidOperationException)
                    {
                        // Machines without a Media Foundation MP3 encoder can use the existing FFmpeg converter.
                    }
                }
                await FfmpegMediaConverterService.ConvertAsync(new(temporary, destination, "mp3", ExtractAudioOnly: true), token).ConfigureAwait(false);
            }
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void EncodeMp3(string source, string destination, CancellationToken token)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".panda-mp3-{Guid.NewGuid():N}.mp3");
        try
        {
            NAudio.MediaFoundation.MediaFoundationApi.Startup();
            using (var reader = new WaveFileReader(source))
                MediaFoundationEncoder.EncodeToMp3(new CancellableWaveProvider(reader, token), temporary, 320000);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private sealed class CancellableWaveProvider(IWaveProvider source, CancellationToken token) : IWaveProvider
    {
        public WaveFormat WaveFormat => source.WaveFormat;
        public int Read(byte[] buffer, int offset, int count)
        {
            token.ThrowIfCancellationRequested();
            return source.Read(buffer, offset, count);
        }
    }
}
