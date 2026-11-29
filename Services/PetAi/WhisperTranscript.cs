using System.IO;
using System.Text;

namespace MaestriniDev.Services.PetAi;

internal sealed class WhisperTranscript
{
    public const int MaximumBytes = 1024 * 1024;
    private readonly StringBuilder _text = new();
    private int _writtenBytes;

    public bool TryAppend(string? segment)
    {
        var text = segment.AsSpan().Trim();
        if (text.IsEmpty)
            return true;

        var separatorBytes = _writtenBytes == 0 ? 0 : 1;
        var remaining = MaximumBytes - _writtenBytes - separatorBytes;
        if (text.Length > remaining)
            return false;

        var segmentBytes = Encoding.UTF8.GetByteCount(text);
        if (segmentBytes > remaining)
            return false;

        if (separatorBytes != 0)
            _text.Append(' ');
        _text.Append(text);
        _writtenBytes += separatorBytes + segmentBytes;
        return true;
    }

    public override string ToString() => _text.ToString();

    public static InvalidDataException LimitExceeded(string engine, Exception? cause = null) =>
        new($"A transcrição do {engine} excedeu {MaximumBytes / (1024 * 1024)} MiB. Use um trecho de áudio menor.", cause);
}
