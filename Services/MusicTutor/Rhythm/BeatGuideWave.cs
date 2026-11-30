using System.IO;
using NAudio.Wave;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class BeatGuideWave
{
    internal const int SampleRate = 44100;
    private const int ClickFrames = SampleRate / 20;
    private const int MaximumDurationSeconds = 15 * 60;

    internal static void Export(string destination, string sourceAudio, RhythmAnalysis analysis, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var output = Path.GetFullPath(destination);
        var source = Path.GetFullPath(sourceAudio);
        if (string.Equals(output, source, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new IOException("Escolha um destino diferente do áudio original.");

        analysis.Validate();
        if (analysis.Beats.Length == 0)
            throw new InvalidDataException("A análise não contém batidas para exportar.");
        if (analysis.DurationSeconds > MaximumDurationSeconds)
            throw new InvalidDataException("O guia de cliques aceita até 15 minutos de áudio.");

        var frameCount = (int)Math.Ceiling(analysis.DurationSeconds * SampleRate);
        var temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            WriteWave(temporary, analysis.Beats, frameCount, token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, output, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void WriteWave(string path, BeatEvent[] beats, int frameCount, CancellationToken token)
    {
        using var writer = new WaveFileWriter(path, new WaveFormat(SampleRate, 16, 1));
        var silence = new short[8192];
        var regularClick = SynthesizeClick(1050, 0.4);
        var downbeatClick = SynthesizeClick(1600, 0.8);
        var position = 0;
        for (var i = 0; i < beats.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var start = FrameAt(beats[i].Seconds);
            var next = i + 1 < beats.Length ? FrameAt(beats[i + 1].Seconds) : frameCount;
            if (next <= start) continue;
            WriteSilenceTo(start);
            var click = beats[i].IsDownbeat ? downbeatClick : regularClick;
            var length = Math.Min(ClickFrames, next - start);
            writer.WriteSamples(click, 0, length);
            position += length;
        }

        WriteSilenceTo(frameCount);

        int FrameAt(double seconds) => Math.Min(frameCount, (int)Math.Round(seconds * SampleRate));

        void WriteSilenceTo(int end)
        {
            while (position < end)
            {
                token.ThrowIfCancellationRequested();
                var count = Math.Min(silence.Length, end - position);
                writer.WriteSamples(silence, 0, count);
                position += count;
            }
        }
    }

    private static short[] SynthesizeClick(double frequency, double gain)
    {
        var click = new short[ClickFrames];
        for (var i = 0; i < click.Length; i++)
        {
            var time = i / (double)SampleRate;
            var envelope = Math.Exp(-time / 0.012) * (1 - i / (double)ClickFrames);
            click[i] = (short)Math.Round(short.MaxValue * gain * envelope * Math.Sin(2 * Math.PI * frequency * time));
        }
        return click;
    }
}
