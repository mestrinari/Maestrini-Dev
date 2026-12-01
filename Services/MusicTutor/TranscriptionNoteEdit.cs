using System.ComponentModel;
using System.Globalization;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Services.MusicTutor;

internal sealed class TranscriptionNoteEdit(TranscribedNote note) : INotifyPropertyChanged
{
    private static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public string Start { get; set; } = note.StartSeconds.ToString("R", Invariant);
    private string _end = note.EndSeconds.ToString("R", Invariant);
    public string End
    {
        get => _end;
        set
        {
            if (_end == value) return;
            _end = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(End)));
        }
    }
    private string _midi = note.IsRest ? "" : note.Midi.ToString(Invariant);
    private bool _isRest = note.IsRest;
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

    public bool IsRest
    {
        get => _isRest;
        set
        {
            if (value == _isRest) return;
            _isRest = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRest)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Note)));
        }
    }

    public string Note => IsRest ? "Pausa" : TryMidi(Midi, out var midi) ? MidiNoteName(midi) : "—";
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Amplitude { get; set; } = note.Amplitude.ToString("R", Invariant);
    public string Velocity { get; set; } = note.Velocity?.ToString(Invariant) ?? "";

    public string Voice { get; set; } = note.Notation?.Voice.ToString(Invariant) ?? "";
    public string Staff { get; set; } = note.Notation?.Staff.ToString(Invariant) ?? "";
    private string _figure = note.Notation?.Type ?? "";
    public string Figure
    {
        get => _figure;
        set
        {
            if (_figure == value) return;
            _figure = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Figure)));
        }
    }
    public string Stem { get; set; } = note.Notation?.Stem ?? "";
    public string SystemNumber { get; set; } = note.Notation?.System?.ToString(Invariant) ?? "";

    internal sealed record FigureOption(string Code, string Label, double Quarters);

    internal static IReadOnlyList<FigureOption> FigureOptions { get; } =
    [
        new("", "Automática", 0),
        new("whole", "Semibreve", 4),
        new("half", "Mínima", 2),
        new("quarter", "Semínima", 1),
        new("eighth", "Colcheia", 0.5),
        new("16th", "Semicolcheia", 0.25),
        new("32nd", "Fusa", 0.125),
        new("64th", "Semifusa", 0.0625)
    ];

    public System.Collections.IEnumerable FigureChoices => FigureOptions;

    internal void SelectFigure(string code, Func<ScoreTimeline> timeline, double maxEnd)
    {
        var option = FigureOptions.FirstOrDefault(figure => figure.Code == code)
            ?? throw new FormatException("Escolha uma figura musical da lista.");
        if (option.Quarters != 0)
        {
            if (!Number(Start, out var start) || start < 0 || start >= maxEnd)
                throw new FormatException("Informe um início válido para definir a duração pela figura.");
            var end = timeline().EndAfterQuarterNotes(start, option.Quarters);
            if (end > maxEnd + 1e-6)
                throw new FormatException("A figura ultrapassa o fim do áudio. Antecipe o início ou escolha uma figura menor.");
            End = Math.Min(end, maxEnd).ToString("R", Invariant);
        }
        Figure = option.Code;
    }

    internal TranscriptionNoteEdit Copy() => new(note)
    {
        Start = Start, End = End, Midi = Midi, Amplitude = Amplitude, Velocity = Velocity,
        Voice = Voice, Staff = Staff, Figure = Figure, Stem = Stem, SystemNumber = SystemNumber, IsRest = IsRest
    };

    internal static TranscriptionResult Apply(TranscriptionResult original, IEnumerable<TranscriptionNoteEdit> rows,
        double audioDuration, int? voiceCount = null)
    {
        var maxVoices = voiceCount ?? original.VoiceCount ?? 16;
        if (maxVoices is < 1 or > 16) throw new FormatException("Informe a quantidade de vozes entre 1 e 16.");
        var maxEnd = original.Notes.Count == 0 ? audioDuration : Math.Max(audioDuration, original.Notes.Max(note => note.EndSeconds));
        var deriveAmplitude = original.AmplitudeSource == "midi_velocity_normalized";
        var notes = rows.Select((row, index) => row.Parse(index + 1, maxEnd, deriveAmplitude, maxVoices)).ToArray();
        ValidateRests(notes);
        var declaredVoices = voiceCount ?? original.VoiceCount;
        if (notes.SequenceEqual(original.Notes) && declaredVoices == original.VoiceCount) return original;

        return original with
        {
            Notes = notes.OrderBy(note => note.StartSeconds).ThenBy(note => note.Midi).ToArray(),
            TotalNotes = original.TotalNotes is null ? null : notes.Count(note => !note.IsRest),
            VoiceCount = declaredVoices
        };
    }

    internal int? AvailableRestVoice(IEnumerable<TranscriptionNoteEdit> rows, int maxVoices)
    {
        if (!Number(Start, out var start) || !Number(End, out var end)) return null;
        var staff = NumberOrOne(Staff);
        var unavailable = rows.Where(row => NumberOrOne(row.Staff) == staff &&
                Number(row.Start, out var rowStart) && Number(row.End, out var rowEnd) && start < rowEnd && rowStart < end)
            .Select(row => NumberOrOne(row.Voice)).ToHashSet();
        for (var voice = 1; voice <= maxVoices; voice++)
            if (!unavailable.Contains(voice)) return voice;
        return null;
    }

    private static int NumberOrOne(string value) =>
        int.TryParse(value, NumberStyles.Integer, Invariant, out var number) ? number : 1;

    private static void ValidateRests(TranscribedNote[] notes)
    {
        var indexed = notes.Select((note, index) => (Note: note, Row: index + 1));
        foreach (var lane in indexed.GroupBy(item => (Voice: item.Note.Notation?.Voice ?? 1, Staff: item.Note.Notation?.Staff ?? 1)))
        {
            double lastRestEnd = 0, lastNoteEnd = 0;
            foreach (var (note, row) in lane.OrderBy(item => item.Note.StartSeconds))
            {
                if (note.StartSeconds < lastRestEnd || (note.IsRest && note.StartSeconds < lastNoteEnd))
                    throw new FormatException($"Linha {row}: uma pausa se sobrepõe a outra pausa ou nota na voz {lane.Key.Voice}, pauta {lane.Key.Staff}.");
                if (note.IsRest) lastRestEnd = note.EndSeconds;
                else lastNoteEnd = Math.Max(lastNoteEnd, note.EndSeconds);
            }
        }
    }

    private TranscribedNote Parse(int row, double maxEnd, bool deriveAmplitude, int maxVoices)
    {
        if (!Number(Start, out var start) || !Number(End, out var end) || start < 0 || end <= start || end > maxEnd + 1e-6)
            throw new FormatException($"Linha {row}: use início e fim válidos dentro do áudio, com fim maior que início.");
        var notation = ParseNotation(row, maxVoices);
        if (IsRest)
            return new(start, end, -1, "Pausa", 0, Notation: notation, IsRest: true);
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

        return new(start, end, midi, MidiNoteName(midi), amplitude, velocity, notation);
    }

    private NoteNotation? ParseNotation(int row, int maxVoices)
    {
        var voice = ReadOptionalInteger(Voice, maxVoices, "voz", row) ?? 1;
        var staff = ReadOptionalInteger(Staff, 2, "pauta", row) ?? 1;
        var system = ReadOptionalInteger(SystemNumber, 999, "sistema", row);
        var type = Figure.Trim().ToLowerInvariant() switch
        {
            "semibreve" => "whole",
            "mínima" or "minima" => "half",
            "semínima" or "seminima" => "quarter",
            "colcheia" => "eighth",
            "semicolcheia" => "16th",
            "fusa" => "32nd",
            "semifusa" => "64th",
            var value => value
        };
        if (!FigureOptions.Any(option => option.Code == type))
            throw new FormatException($"Linha {row}: figura deve ser whole, half, quarter, eighth, 16th, 32nd ou 64th.");
        var stem = (IsRest ? "" : Stem.Trim().ToLowerInvariant()) switch
        {
            "cima" => "up",
            "baixo" => "down",
            "sem" => "none",
            var value => value
        };
        if (stem is not ("" or "up" or "down" or "none"))
            throw new FormatException($"Linha {row}: haste deve ser up, down ou none.");

        return voice == 1 && staff == 1 && system is null && type.Length == 0 && stem.Length == 0 ? null
            : new NoteNotation(voice, staff, type.Length == 0 ? null : type, stem.Length == 0 ? null : stem, system);
    }

    private static int? ReadOptionalInteger(string text, int maximum, string name, int row)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!int.TryParse(text, NumberStyles.Integer, Invariant, out var number) || number < 1 || number > maximum)
            throw new FormatException($"Linha {row}: use {name} de 1 a {maximum} ou deixe em branco.");
        return number;
    }

    private static string MidiNoteName(int midi) => $"{NoteNames[midi % 12]}{midi / 12 - 1}";

    private static bool TryMidi(string text, out int midi) =>
        int.TryParse(text, NumberStyles.Integer, Invariant, out midi) && midi is >= 0 and <= 127;

    private static bool Number(string value, out double number) =>
        double.TryParse(value.Replace(',', '.'), NumberStyles.Float, Invariant, out number) && double.IsFinite(number);
}
