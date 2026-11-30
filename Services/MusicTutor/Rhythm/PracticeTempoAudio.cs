using System.Globalization;
using System.IO;
using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class PracticeTempoAudio(StageArtifactStore store)
{
    internal static double Rate(int percent)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(percent, 50);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percent, 100);
        return percent / 100d;
    }

    internal static double ToPreviewSeconds(double originalSeconds, double rate) => originalSeconds / rate;

    internal static BeatEvent[] ToPreviewBeats(BeatEvent[] beats, double rate) =>
        beats.Select(beat => beat with { Seconds = ToPreviewSeconds(beat.Seconds, rate) }).ToArray();

    internal async Task<StageArtifact> PrepareAsync(string path, int percent, CancellationToken token)
    {
        var rate = Rate(percent);
        var audio = await new CanonicalAudioNormalizer(store).NormalizeAsync(path, token).ConfigureAwait(false);
        if (percent == 100) return audio;

        var ffmpeg = await CanonicalAudioNormalizer.GetFfmpegIdentityAsync(token).ConfigureAwait(false);
        var rateText = rate.ToString("0.00", CultureInfo.InvariantCulture);
        var key = StageArtifactStore.StageKey(audio.Sha256, "practice-tempo", "1", ffmpeg,
            new Dictionary<string, string> { ["atempo"] = rateText });
        return await store.GetOrCreateAsync(key, async (output, cancellation) =>
        {
            await CanonicalAudioNormalizer.RunAsync([
                "-nostdin", "-v", "error", "-n", "-protocol_whitelist", "file",
                "-i", CanonicalAudioNormalizer.WorkerPath(audio.Path), "-map", "0:a:0",
                "-af", $"atempo={rateText}", "-c:a", "pcm_s16le", "-fflags", "+bitexact",
                "-map_metadata", "-1", "-f", "wav", CanonicalAudioNormalizer.WorkerPath(output)
            ], Stream.Null, 64 * 1024, cancellation).ConfigureAwait(false);

            using var wav = new WaveFileReader(output);
            if (wav.Length == 0 || wav.WaveFormat is not { SampleRate: 44100, Channels: 2, BitsPerSample: 16 })
                throw new InvalidDataException("O FFmpeg não gerou áudio de estudo no formato esperado.");
        }, token).ConfigureAwait(false);
    }
}
