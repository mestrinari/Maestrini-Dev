namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class BeatClickSounds(int sampleRate)
{
    private readonly short[] _regular = Synthesize(sampleRate, 1050, 0.4);
    private readonly short[] _downbeat = Synthesize(sampleRate, 1600, 0.8);

    internal short[] Get(bool isDownbeat) => isDownbeat ? _downbeat : _regular;

    private static short[] Synthesize(int sampleRate, double frequency, double gain)
    {
        var click = new short[Math.Max(1, sampleRate / 20)];
        for (var i = 0; i < click.Length; i++)
        {
            var time = i / (double)sampleRate;
            var envelope = Math.Exp(-time / 0.012) * (1 - i / (double)click.Length);
            click[i] = (short)Math.Round(short.MaxValue * gain * envelope * Math.Sin(2 * Math.PI * frequency * time));
        }
        return click;
    }
}
