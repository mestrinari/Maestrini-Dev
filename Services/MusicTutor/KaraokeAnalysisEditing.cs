using System.Globalization;
using System.Text.RegularExpressions;

namespace MaestriniDev.Services.MusicTutor;

internal static class KaraokeAnalysisEditing
{
    internal static SummarizedChordSegment[] ValidateChords(IEnumerable<SummarizedChordSegment> chords, bool allowOverlap = false)
    {
        var result = chords.Select(c => c with { Chord = (c.Chord ?? "").Trim(), RomanNumeral = null }).OrderBy(c => c.StartSeconds).ToArray();
        if (result.Length > 50000) throw new FormatException("A lista de acordes é muito grande.");
        foreach (var chord in result)
            if (!double.IsFinite(chord.StartSeconds) || !double.IsFinite(chord.EndSeconds) || chord.StartSeconds < 0 || chord.EndSeconds <= chord.StartSeconds
                || !Regex.IsMatch(chord.Chord, @"^(?:N|N\.C\.|[A-G][#b]?:?[a-zA-Z0-9#b+°ø()\-]*(?:/[A-G][#b]?)?)$"))
                throw new FormatException("Informe acordes como C, Am7, D/F# ou N, com início ≥ 0 e fim maior que o início.");
        for (var i = 1; i < result.Length; i++)
            if (!allowOverlap && result[i].StartSeconds < result[i - 1].EndSeconds - 0.000001)
                throw new FormatException("Os intervalos dos acordes não podem se sobrepor.");
        return result;
    }

    internal static int ParseNote(string note)
    {
        var match = Regex.Match(note.Trim(), @"^([A-Ga-g])([#b]?)(-?\d)$");
        if (!match.Success) throw new FormatException("Use uma nota com oitava, como C4, F#3 ou Bb4.");
        var pc = match.Groups[1].Value.ToUpperInvariant() switch { "C" => 0, "D" => 2, "E" => 4, "F" => 5, "G" => 7, "A" => 9, _ => 11 };
        pc += match.Groups[2].Value switch { "#" => 1, "b" => -1, _ => 0 };
        var midi = (int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) + 1) * 12 + pc;
        return midi is >= 0 and <= 127 ? midi : throw new FormatException("A nota precisa estar entre MIDI 0 e 127.");
    }

    internal static VocalPitchReference CorrectNote(VocalPitchReference reference, double start, double end, string note)
    {
        if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start || end > reference.DurationSeconds + reference.StepSeconds)
            throw new FormatException("Informe um intervalo válido dentro da duração da voz.");
        var midi = ParseNote(note); var hz = 440 * Math.Pow(2, (midi - 69) / 12.0);
        if (!reference.Points.Any(p => p.TimeSeconds >= start && p.TimeSeconds < end))
            throw new FormatException("Não há pontos de voz nesse intervalo. Escolha um trecho detectado.");
        return reference with { ManuallyEdited = true, Points = reference.Points.Select(p => p.TimeSeconds >= start && p.TimeSeconds < end
            ? p with { Midi = midi, Hz = hz } : p).ToArray() };
    }
}
