using MaestriniDev.Services.MusicTutor;
using NAudio.Wave;

internal static class StemMixerChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var folder = Directory.CreateTempSubdirectory("panda-stem-mixer-");
        try
        {
            var guitar = Track("guitar", 1, 48000, [0.2f, 0.4f, 0.6f], pan: -1);
            var bass = Track("bass", 2, 48000, [0.2f, 0.3f, 0.4f, 0.5f], pan: 1);
            using var mixer = new StemMixer([guitar, bass]) { MasterDb = 0 };
            var buffer = new float[8];
            check(mixer.Read(buffer, 2, 6) == 6
                && buffer.SequenceEqual([0, 0, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0]),
                "The mixer aligns stems, supports mono pan and stereo balance, and pads the shorter track");
            check(mixer.Read(buffer, 0, buffer.Length) == 0 && mixer.TakePeak() == 0.6f && mixer.TakePeak() == 0,
                "The mixer ends at the longest stem and reports a consumable peak");

            mixer.Seek(1d / mixer.WaveFormat.SampleRate);
            guitar.VolumeDb = -6;
            bass.Solo = true;
            check(mixer.Read(buffer, 0, 2) == 2 && buffer[0] == 0 && buffer[1] == 0.5f,
                "Seeking moves all readers to the same frame and solo gates other tracks");

            bass.Muted = true;
            check(mixer.Read(buffer, 0, 2) == 2 && Near(buffer[0], 0.6f * MathF.Pow(10, -6f / 20)) && buffer[1] == 0,
                "Muting a solo track lets other tracks return at the current frame with their live gain");

            bass.Muted = false;
            bass.Solo = false;
            guitar.Enabled = false;
            mixer.MasterDb = -6;
            mixer.Seek(0);
            check(mixer.Read(buffer, 0, 2) == 2 && buffer[0] == 0 && Near(buffer[1], 0.3f * MathF.Pow(10, -6f / 20)),
                "Track inclusion and master gain take effect on the mix");

            var loud = Track("loud", 1, 48000, [0.8f], pan: -1);
            using var loudMix = new StemMixer([loud]) { MasterDb = 6 };
            check(loudMix.Read(buffer, 0, 2) == 2 && buffer[0] == 1 && loudMix.TakePeak() > 1,
                "Playback is bounded while the master meter reports overload");

            var resampled = Track("resampled", 1, 24000, Enumerable.Repeat(0.4f, 4800).ToArray(), pan: 0);
            var native = Track("native", 1, 48000, [0], pan: 0);
            native.Enabled = false;
            using var resampledMix = new StemMixer([native, resampled]) { MasterDb = 0 };
            var longerBuffer = new float[12000];
            check(resampledMix.TotalFrames == 9600 && resampledMix.Read(longerBuffer, 0, longerBuffer.Length) == 12000
                && Near(longerBuffer[9000], 0.4f / MathF.Sqrt(2)) && longerBuffer[9000] == longerBuffer[9001],
                "The mixer resamples to a shared rate and fills large device buffers without dropping time");
            resampledMix.Seek(0.1);
            check(resampledMix.Read(longerBuffer, 0, longerBuffer.Length) == 9600,
                "Seeking a resampled stem preserves the remaining timeline duration");

            var demucs = Track("demucs", 2, 44100, [0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f], pan: 0);
            var alternate = Track("alternate", 1, 44100, [0.01f, 0.02f, 0.03f], pan: -1);
            alternate.Enabled = false;
            using var nativeMix = new StemMixer([demucs, alternate]) { MasterDb = 0 };
            check(nativeMix.WaveFormat.SampleRate == 44100 && nativeMix.TotalFrames == 3
                && nativeMix.Read(buffer, 0, 2) == 2 && buffer[0] == 0.1f && buffer[1] == 0.2f,
                "Same-rate Demucs stems are mixed at their native sample rate with one output frame per input frame");

            alternate.Enabled = true;
            check(nativeMix.Read(buffer, 0, 2) == 2 && Near(buffer[0], 0.32f) && buffer[1] == 0.4f,
                "An excluded stem re-enters on the current playhead when enabled");

            alternate.Muted = true;
            demucs.Muted = true;
            check(nativeMix.Read(buffer, 0, 2) == 2 && buffer[0] == 0 && buffer[1] == 0,
                "Muted stems leave silence while the shared timeline advances to the end");

            demucs.Muted = false;
            nativeMix.Seek(0);
            check(nativeMix.Read(buffer, 0, 2) == 2 && buffer[0] == 0.1f && buffer[1] == 0.2f,
                "Seeking backwards repositions the reused sample reader");
            var edited = Track("edited", 1, 48000, [0.2f, 0.4f, 0.6f], pan: -1);
            using var editedMix = new StemMixer([edited]) { MasterDb = 0 };
            editedMix.SetTiming(0, 1d / 48000, 2d / 48000, 2d / 48000);
            check(editedMix.TotalFrames == 3 && editedMix.Read(buffer, 0, 6) == 6
                && buffer.Take(6).SequenceEqual([0, 0, 0, 0, 0.4f, 0]),
                "Track cuts and placement play only the selected sample at the assigned timeline position");
            editedMix.Seek(2d / 48000);
            check(editedMix.Read(buffer, 0, 6) == 2 && buffer[0] == 0.4f,
                "Seeking into a shifted track maps the playhead to the trimmed source position");
            try
            {
                editedMix.SetTiming(0, 0, 1, 0);
                throw new InvalidOperationException("Expected a cut beyond the WAV to be rejected.");
            }
            catch (ArgumentOutOfRangeException)
            {
                check(editedMix.TotalFrames == 3, "An out-of-range trim leaves the prior track timing intact");
            }

            var nonFinite = Track("nonfinite", 1, 48000, [0.25f, float.NaN, float.PositiveInfinity, -0.5f], pan: 0);
            using var nonFiniteMix = new StemMixer([nonFinite]) { MasterDb = 0 };
            var safeBuffer = new float[8];
            check(nonFiniteMix.Read(safeBuffer, 0, safeBuffer.Length) == 8
                && safeBuffer.All(s => float.IsFinite(s) && s >= -1f && s <= 1f)
                && float.IsFinite(nonFiniteMix.TakePeak()),
                "Non-finite stem samples are sanitized without corrupting mixer output or peak metering");
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        StemMixTrack Track(string name, int channels, int rate, float[] samples, float pan)
        {
            var path = Path.Combine(folder.FullName, name + ".wav");
            using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(rate, channels));
            writer.WriteSamples(samples, 0, samples.Length);
            return new StemMixTrack(name, path, enabled: true) { Pan = pan };
        }
    }

    private static bool Near(float actual, float expected) => Math.Abs(actual - expected) < 0.001f;
}
