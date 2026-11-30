using MaestriniDev.Services.MusicTutor.Rhythm;
using NAudio.Wave;

internal static class PracticeTempoChecks
{
    internal static async Task RunAsync(string root, Action<bool, string> check, bool runFfmpeg)
    {
        var rate = PracticeTempoAudio.Rate(75);
        var originalBeats = new[] { new BeatEvent(0.75, true, null), new BeatEvent(1.5, false, 0.8) };
        var rescaled = PracticeTempoAudio.ToPreviewBeats(originalBeats, rate);
        check(rescaled.SequenceEqual([new(1, true, null), new(2, false, 0.8)])
            && originalBeats[0].Seconds == 0.75 && PracticeTempoAudio.ToPreviewSeconds(2.25, rate) == 3,
            "Practice speed scales beat and loop positions without changing the analysis");
        try
        {
            PracticeTempoAudio.Rate(49);
            throw new InvalidOperationException("Unsupported FFmpeg preview speed was accepted.");
        }
        catch (ArgumentOutOfRangeException)
        {
            check(true, "Practice tempo rejects rates outside the supported range");
        }

        const string missing = "<3>WSL ERROR: execvpe(ffmpeg) failed: No such file or directory";
        check(CanonicalAudioNormalizer.IsMissingWslFfmpeg(missing), "Missing FFmpeg inside WSL has a distinct diagnostic");
        check(!CanonicalAudioNormalizer.IsMissingWslFfmpeg("input.wav: No such file or directory"),
            "A missing input is not mistaken for a missing FFmpeg installation");

        if (!runFfmpeg) return;

        var invalid = Path.Combine(root, "invalid-audio.wav");
        const string invalidContent = "This input is not audio.";
        await File.WriteAllTextAsync(invalid, invalidContent);
        var invalidCache = Path.Combine(root, "invalid-audio-cache");
        try
        {
            await new CanonicalAudioNormalizer(new StageArtifactStore(invalidCache)).NormalizeAsync(invalid);
            throw new InvalidOperationException("FFmpeg accepted an invalid audio file.");
        }
        catch (MaestriniDev.Services.PetAi.PetProcessExitException error)
        {
            check(error.Message.Contains("Invalid data found", StringComparison.OrdinalIgnoreCase)
                && await File.ReadAllTextAsync(invalid) == invalidContent
                && !Directory.EnumerateDirectories(invalidCache).Any(),
                "FFmpeg exposes the decode error and preserves the source without publishing an artifact");
        }

        var original = Path.Combine(root, "practice-440hz.wav");
        LoudnessChecks.WriteStereoWave(original, 2, time => 0.4 * Math.Sin(time * 2 * Math.PI * 440));
        var initialBytes = File.ReadAllBytes(original);
        var store = new StageArtifactStore(Path.Combine(root, "practice-tempo-cache"));
        var service = new PracticeTempoAudio(store);
        var slow = await service.PrepareAsync(original, 75, CancellationToken.None);
        var reused = await service.PrepareAsync(original, 75, CancellationToken.None);
        var faster = await service.PrepareAsync(original, 85, CancellationToken.None);
        check(!slow.CacheHit && reused.CacheHit && slow.Path == reused.Path && slow.Sha256 == reused.Sha256
            && faster.Path != slow.Path && initialBytes.SequenceEqual(File.ReadAllBytes(original)),
            "Prepared practice audio is cached per speed and leaves the source bytes intact");

        using var wav = new WaveFileReader(slow.Path);
        check(wav.TotalTime.TotalSeconds is > 2.6 and < 2.75, "A 2-second tone lasts about 2.67 seconds at 75%");
        const double skip = 0.3;
        wav.Position = (long)(wav.WaveFormat.SampleRate * skip) * wav.WaveFormat.BlockAlign;
        var channels = wav.WaveFormat.Channels;
        var buffer = new float[wav.WaveFormat.SampleRate * channels];
        var read = wav.ToSampleProvider().Read(buffer, 0, buffer.Length);
        var positiveCrossings = 0;
        for (var i = channels; i < read; i += channels)
        {
            if (buffer[i - channels] <= 0 && buffer[i] > 0) positiveCrossings++;
        }
        var frequency = positiveCrossings / (read / (double)(channels * wav.WaveFormat.SampleRate));
        check(frequency is > 437 and < 443, "The slower FFmpeg preview preserves the 440 Hz pitch");
    }
}
