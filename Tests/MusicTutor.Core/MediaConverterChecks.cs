using System.IO;
using MaestriniDev.Services.Media;
using NAudio.Wave;

internal static class MediaConverterChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        // 1. Validar os 5 comandos exatos solicitados + vídeo
        var wavToMp3 = FfmpegMediaConverterService.BuildArguments(new(
            "entrada.wav", "saida.mp3", "mp3", ExtractAudioOnly: true, Quality: MediaQualityPreset.Max));
        check(wavToMp3.Contains("-i") && wavToMp3.Contains("-q:a") && wavToMp3.Contains("0") && wavToMp3.Contains("-vn"),
            "FFmpeg BuildArguments builds WAV -> MP3 (-q:a 0)");

        var mp3ToWav = FfmpegMediaConverterService.BuildArguments(new(
            "entrada.mp3", "saida.wav", "wav", ExtractAudioOnly: true));
        check(mp3ToWav.Contains("-i") && !mp3ToWav.Contains("-ar") && !mp3ToWav.Contains("-ac"),
            "FFmpeg BuildArguments builds MP3/M4A -> WAV preserving original rate/channels");

        var mp4ToMp3 = FfmpegMediaConverterService.BuildArguments(new(
            "video.mp4", "audio.mp3", "mp3", ExtractAudioOnly: true, Quality: MediaQualityPreset.Max));
        check(mp4ToMp3.Contains("-vn") && mp4ToMp3.Contains("-q:a") && mp4ToMp3.Contains("0"),
            "FFmpeg BuildArguments builds MP4 -> MP3 (-vn -q:a 0)");

        var mp4ToWavMono = FfmpegMediaConverterService.BuildArguments(new(
            "video.mp4", "audio.wav", "wav", ExtractAudioOnly: true, SampleRateHz: 44100, Channels: 1));
        check(mp4ToWavMono.Contains("-vn")
            && mp4ToWavMono.SkipWhile(a => a != "-ar").Skip(1).FirstOrDefault() == "44100"
            && mp4ToWavMono.SkipWhile(a => a != "-ac").Skip(1).FirstOrDefault() == "1",
            "FFmpeg BuildArguments builds MP4 -> WAV (-vn -ar 44100 -ac 1)");

        var mkvArgs = FfmpegMediaConverterService.BuildArguments(new(
            "video.mp4", "video.mkv", "mkv", ExtractAudioOnly: false, Quality: MediaQualityPreset.High));
        check(mkvArgs.Contains("libx264") && !mkvArgs.Contains("-vn"),
            "FFmpeg BuildArguments builds video -> MKV conversion without -vn");

        var blockedOverwrite = false;
        try
        {
            FfmpegMediaConverterService.BuildArguments(new("mesmo.wav", "mesmo.wav", "wav"));
        }
        catch (InvalidOperationException)
        {
            blockedOverwrite = true;
        }
        check(blockedOverwrite, "FFmpeg BuildArguments refuses overwriting input file");

        // 2. Conversão real usando Tools\FFmpeg\ffmpeg.exe (se presente no workspace)
        var ffmpeg = FfmpegMediaConverterService.ResolveFfmpegPath();
        check(ffmpeg is not null && File.Exists(ffmpeg), "Local FFmpeg binary is installed in Tools\\FFmpeg\\ffmpeg.exe");
        var verifiedReal = await FfmpegMediaConverterService.VerifyExecutableAsync(ffmpeg);
        check(verifiedReal.Ok && verifiedReal.Detail.Contains("ffmpeg", StringComparison.OrdinalIgnoreCase),
            "VerifyExecutableAsync confirms real FFmpeg execution (-version)");
        var lfsPointer = Path.Combine(Path.GetTempPath(), $"panda-lfs-ffmpeg-{Guid.NewGuid():N}.exe");
        try
        {
            await File.WriteAllTextAsync(lfsPointer, "version https://git-lfs.github.com/spec/v1\noid sha256:0000\nsize 123\n");
            var verifiedLfs = await FfmpegMediaConverterService.VerifyExecutableAsync(lfsPointer);
            check(!verifiedLfs.Ok, "VerifyExecutableAsync rejects Git LFS pointer files");
        }
        finally
        {
            if (File.Exists(lfsPointer)) File.Delete(lfsPointer);
        }
        if (ffmpeg is null)
            return;

        var tempDir = Directory.CreateTempSubdirectory("panda-ffmpeg-");
        try
        {
            var inputWav = Path.Combine(tempDir.FullName, "tone.wav");
            var mp3Out = Path.Combine(tempDir.FullName, "tone.mp3");
            var wavBack = Path.Combine(tempDir.FullName, "tone-44k-mono.wav");

            using (var writer = new WaveFileWriter(inputWav, new WaveFormat(44100, 16, 2)))
            {
                var buffer = new float[44100]; // 0.5 s stereo
                for (var i = 0; i < buffer.Length; i += 2)
                {
                    var sample = (float)(0.25 * Math.Sin(2 * Math.PI * 440.0 * (i / 2) / 44100.0));
                    buffer[i] = sample;
                    buffer[i + 1] = sample;
                }
                writer.WriteSamples(buffer, 0, buffer.Length);
            }

            await FfmpegMediaConverterService.ConvertAsync(new(
                inputWav, mp3Out, "mp3", ExtractAudioOnly: true, Quality: MediaQualityPreset.Max));
            check(File.Exists(mp3Out) && new FileInfo(mp3Out).Length > 1000,
                "Real FFmpeg converts WAV -> MP3 (-q:a 0)");

            await FfmpegMediaConverterService.ConvertAsync(new(
                mp3Out, wavBack, "wav", ExtractAudioOnly: true, SampleRateHz: 44100, Channels: 1));
            using var reader = new WaveFileReader(wavBack);
            check(reader.WaveFormat.SampleRate == 44100 && reader.WaveFormat.Channels == 1 && reader.Length > 0,
                "Real FFmpeg converts MP3 -> WAV 44.1 kHz Mono");
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}

