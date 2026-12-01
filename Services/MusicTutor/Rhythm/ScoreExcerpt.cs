using System.Globalization;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class ScoreExcerpt
{
    internal static double ParseStart(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        if (!double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var start)
            || !double.IsFinite(start) || start < 0)
            throw new FormatException("Informe o início do PDF em segundos, a partir de zero.");
        return start;
    }

    internal static (TranscriptionResult Notes, HarmonicSummary? Harmony, RhythmAnalysis? Rhythm) From(
        TranscriptionResult transcription, HarmonicSummary? harmony, RhythmAnalysis? rhythm, double start)
    {
        if (start == 0) return (transcription, harmony, rhythm);

        var notes = transcription.Notes.Where(note => note.EndSeconds > start).Select(note => note with
        {
            StartSeconds = Math.Max(0, note.StartSeconds - start),
            EndSeconds = note.EndSeconds - start
        }).ToArray();
        if (notes.Length == 0) throw new FormatException("Não há notas a partir do início escolhido para o PDF.");

        if (harmony is not null)
            harmony = harmony with
            {
                Chords = harmony.Chords.Where(chord => chord.EndSeconds > start).Select(chord => chord with
                {
                    StartSeconds = Math.Max(0, chord.StartSeconds - start), EndSeconds = chord.EndSeconds - start
                }).ToArray()
            };

        if (rhythm is not null)
            rhythm = rhythm with
            {
                DurationSeconds = Math.Max(rhythm.DurationSeconds - start, notes.Max(note => note.EndSeconds)),
                Beats = rhythm.Beats.Where(beat => beat.Seconds >= start).Select(beat => beat with { Seconds = beat.Seconds - start }).ToArray(),
                Tempo = rhythm.Tempo.Where(tempo => tempo.End > start).Select(tempo => tempo with
                {
                    Start = Math.Max(0, tempo.Start - start), End = tempo.End - start,
                    StartBpm = tempo.Start >= start ? tempo.StartBpm : tempo.StartBpm
                        + (tempo.EndBpm - tempo.StartBpm) * ((start - tempo.Start) / (tempo.End - tempo.Start))
                }).ToArray(),
                Meter = rhythm.Meter.Where(meter => meter.End > start).Select(meter => meter with
                {
                    Start = Math.Max(0, meter.Start - start), End = meter.End - start
                }).ToArray()
            };

        var pedals = transcription.Pedals?
            .Where(pedal => pedal.EndSeconds > start)
            .Select(pedal => pedal with
            {
                StartSeconds = Math.Max(0, pedal.StartSeconds - start),
                EndSeconds = pedal.EndSeconds - start
            })
            .ToArray();

        return (transcription with { Notes = notes, Pedals = pedals, TotalPedals = pedals is null ? transcription.TotalPedals : pedals.Length }, harmony, rhythm);
    }
}
