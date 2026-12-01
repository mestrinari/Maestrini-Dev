using System.ComponentModel;
using System.Globalization;

namespace MaestriniDev.Services.MusicTutor;

internal sealed class TranscriptionNoteEdit(TranscribedNote note) : INotifyPropertyChanged
{
    private static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public string Start { get; set; } = note.StartSeconds.ToString("R", Invariant);
    public string End { get; set; } = note.EndSeconds.ToString("R", Invariant);
    private string _midi = note.Midi.ToString(Invariant);
    public string Midi
    {
        get => _midi;
        set
        {
            if (_midi == value) return;
            _midi = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Midi)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Note)));
        }
    }

    public string Note => TryMidi(Midi, out var midi) ? MidiNoteName(midi) : "—";
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Amplitude { get; set; } = note.Amplitude.ToString("R", Invariant);
    public string Velocity { get; set; } = note.Velocity?.ToString(Invariant) ?? "";

    internal static TranscriptionResult Apply(TranscriptionResult original, IEnumerable<TranscriptionNoteEdit> rows,
        double audioDuration)
    {
        var maxEnd = original.Notes.Count == 0 ? audioDuration : Math.Max(audioDuration, original.Notes.Max(note => note.EndSeconds));
        var deriveAmplitude = original.AmplitudeSource == "midi_velocity_normalized";
        var notes = rows.Select((row, index) => row.Parse(index + 1, maxEnd, deriveAmplitude)).ToArray();
        if (notes.SequenceEqual(original.Notes)) return original;

        return original with
        {
            Notes = notes.OrderBy(note => note.StartSeconds).ThenBy(note => note.Midi).ToArray(),
            TotalNotes = original.TotalNotes is null ? null : notes.Length
        };
    }

    private TranscribedNote Parse(int row, double maxEnd, bool deriveAmplitude)
    {
        if (!Number(Start, out var start) || !Number(End, out var end) || start < 0 || end <= start || end > maxEnd + 1e-6)
            throw new FormatException($"Linha {row}: use início e fim válidos dentro do áudio, com fim maior que início.");
        if (!TryMidi(Midi, out var midi))
            throw new FormatException($"Linha {row}: use um número MIDI de 0 a 127.");

        int? velocity = null;
        if (!string.IsNullOrWhiteSpace(Velocity))
        {
            if (!int.TryParse(Velocity, NumberStyles.Integer, Invariant, out var value) || value is < 0 or > 127)
                throw new FormatException($"Linha {row}: use velocidade MIDI de 0 a 127 ou deixe em branco.");
            velocity = value;
        }

        double amplitude;
        if (deriveAmplitude && velocity is int midiVelocity)
            amplitude = Math.Round(midiVelocity / 127d, 4);
        else if (!Number(Amplitude, out amplitude) || amplitude is < 0 or > 1)
            throw new FormatException($"Linha {row}: use amplitude entre 0 e 1.");

        return new(start, end, midi, MidiNoteName(midi), amplitude, velocity);
    }

    private static string MidiNoteName(int midi) => $"{NoteNames[midi % 12]}{midi / 12 - 1}";

    private static bool TryMidi(string text, out int midi) =>
        int.TryParse(text, NumberStyles.Integer, Invariant, out midi) && midi is >= 0 and <= 127;

    private static bool Number(string value, out double number) =>
        double.TryParse(value.Replace(',', '.'), NumberStyles.Float, Invariant, out number) && double.IsFinite(number);
}
