using MaestriniDev.Services.MusicTutor;
using NAudio.Wave;

internal static class StemWaveformChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var folder = Directory.CreateTempSubdirectory("panda-stem-waveform-");
        try
        {
            var wave = Path.Combine(folder.FullName, "stereo.wav");
            using (var writer = new WaveFileWriter(wave, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
                writer.WriteSamples([0.2f, -0.7f, 0.5f, 0, 0, -0.2f, -0.8f, 0.1f, 0.7f, 0], 0, 10);

            var shape = StemWaveform.Read(wave, 2, default);
            check(shape.Duration == 5d / 48000
                && shape.Peaks.SequenceEqual([new StemWaveform.Peak(-0.7f, 0.5f), new StemWaveform.Peak(-0.8f, 0.7f)]),
                "A bounded waveform includes extrema from both channels and the final partial bucket");
            try
            {
                StemWaveform.Read(wave, 64, new CancellationToken(canceled: true));
                throw new InvalidOperationException("Expected canceled waveform generation.");
            }
            catch (OperationCanceledException)
            {
                check(true, "A canceled waveform read stops before opening the source");
            }

            using var mixer = new StemMixer([new StemMixTrack("Esquerda", wave, true), new StemMixTrack("Direita", wave, true)]);
            var history = new StemTimingHistory(mixer);
            var original = mixer.GetTiming(0);
            var first = new StemTrackTiming(1d / 48000, 3d / 48000, 5d / 48000);
            var second = new StemTrackTiming(2d / 48000, 4d / 48000, 9d / 48000);
            history.Apply(0, first);
            history.Apply(1, second);
            check(mixer.TotalFrames == 11 && history.Undo() == 1 && history.Undo() == 0
                && mixer.TotalFrames == 5 && mixer.GetTiming(0) == original && history.CanRedo,
                "Undo restores cuts and offsets across tracks and recalculates the timeline length");
            check(history.Redo() == 0 && mixer.GetTiming(0) == first && mixer.TotalFrames == 7,
                "Redo restores an applied track edit");
            history.Apply(0, first);
            check(history.CanRedo, "Reapplying the same timing keeps the redo branch");
            history.Apply(1, second with { Offset = 12d / 48000 });
            check(!history.CanRedo && mixer.TotalFrames == 14,
                "A distinct edit replaces the old redo branch");
        }
        finally { folder.Delete(recursive: true); }
    }
}
