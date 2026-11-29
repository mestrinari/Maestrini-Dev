using NAudio.Wave;

namespace MaestriniDev.Services.PetAi;

internal sealed class PcmRecordingLimit
{
    private readonly int _blockAlign;
    private long _remaining;

    public PcmRecordingLimit(WaveFormat format, TimeSpan duration)
    {
        _blockAlign = format.BlockAlign;
        var bytes = (long)(format.AverageBytesPerSecond * duration.TotalSeconds);
        _remaining = bytes - bytes % _blockAlign;
    }

    public bool Reached => _remaining == 0;

    public int Take(int bytes)
    {
        if (bytes <= 0)
            return 0;

        var available = (int)Math.Min(_remaining, bytes);
        var aligned = available - available % _blockAlign;
        _remaining -= aligned;
        return aligned;
    }
}
