using MaestriniDev.Services.MusicTutor;
using NAudio.Wave;

internal static class KaraokeAudioExportChecks
{
    internal static async Task RunAsync(Action<bool, string> assert)
    {
        var folder = Path.Combine(Path.GetTempPath(), "panda-audio-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var paths = new[] { Path.Combine(folder, "one.wav"), Path.Combine(folder, "two.wav") };
            for (var i = 0; i < paths.Length; i++)
            {
                using var writer = new WaveFileWriter(paths[i], WaveFormat.CreateIeeeFloatWaveFormat(44100, 1));
                writer.WriteSamples(Enumerable.Repeat(0.1f * (i + 1), 44100).ToArray(), 0, 44100);
            }
            var session = new StemMixerSession(1,
                paths.Select((path, i) => new StemTrackState("Track " + i, path, false, true, true, -6, 0, 0, 1, 0.1)).ToArray(),
                -6, 0, false, 200, "default");
            var selected = KaraokeAudioExporter.SelectTracks(session, [1], false);
            assert(selected.Tracks.Length == 1 && selected.Tracks[0].Path == paths[1] && selected.Tracks[0].Enabled
                && !selected.Tracks[0].Muted && !selected.Tracks[0].Solo && selected.MasterDb == 0,
                "Explicit selection exports muted tracks without mutating the mixer");
            assert(selected.Tracks[0].Offset == 0.1 && session.Tracks[1].Muted,
                "Selection preserves timing and original state");
            var wav = Path.Combine(folder, "combined.wav");
            await KaraokeAudioExporter.ExportAsync(session, [0, 1], wav, false, false, CancellationToken.None);
            using (var reader = new AudioFileReader(wav))
            {
                assert(Math.Abs(reader.TotalTime.TotalSeconds - 1.1) < 0.001, "Combined WAV preserves track offset");
                reader.Position = reader.WaveFormat.AverageBytesPerSecond / 2;
                var samples = new float[100]; reader.Read(samples, 0, samples.Length);
                assert(samples.Max() > 0.2f, "Combined WAV includes both selected tracks");
            }
            var mp3 = Path.Combine(folder, "combined.mp3");
            await KaraokeAudioExporter.ExportAsync(session, [0, 1], mp3, false, true, CancellationToken.None);
            using (var reader = new Mp3FileReader(mp3))
                assert(reader.TotalTime.TotalSeconds > 1, "MP3 export produces decodable audio");
            using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            var before = File.ReadAllBytes(wav);
            try { await KaraokeAudioExporter.ExportAsync(session, [0], wav, false, false, cancellation.Token); }
            catch (OperationCanceledException) { }
            assert(before.SequenceEqual(File.ReadAllBytes(wav)), "Canceled export preserves existing destination");
        }
        finally { Directory.Delete(folder, true); }
    }
}
