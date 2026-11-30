using System.Globalization;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal readonly record struct ScoreTimingOverride(int? QuarterBpm, (int Numerator, int Denominator)? Meter)
{
    internal static ScoreTimingOverride Parse(string bpmText, string meterText)
    {
        int? bpm = null;
        if (!string.IsNullOrWhiteSpace(bpmText))
        {
            if (!int.TryParse(bpmText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                || parsed is < 30 or > 280)
                throw new FormatException("Informe o BPM em semínimas como um inteiro de 30 a 280, ou deixe o campo em branco.");
            bpm = parsed;
        }

        (int, int)? meter = null;
        if (!string.IsNullOrWhiteSpace(meterText))
        {
            var parts = meterText.Split('/', StringSplitOptions.TrimEntries);
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var numerator)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var denominator)
                || numerator is < 1 or > 32 || denominator is not (1 or 2 or 4 or 8 or 16))
                throw new FormatException("Informe o compasso no formato 4/4, com numerador de 1 a 32 e denominador 1, 2, 4, 8 ou 16.");
            meter = (numerator, denominator);
        }

        return new ScoreTimingOverride(bpm, meter);
    }

    internal RhythmAnalysis? Apply(RhythmAnalysis? detected, TranscriptionResult transcription)
    {
        if (QuarterBpm is null && Meter is null)
            return detected;

        var lastNoteEnd = transcription.Notes.Select(note => note.EndSeconds)
            .Where(end => double.IsFinite(end) && end > 0).DefaultIfEmpty(1).Max();
        var duration = Math.Max(lastNoteEnd, detected?.DurationSeconds ?? 0);
        var tempo = QuarterBpm is int bpm
            ? [new TempoSegment(0, duration, bpm, bpm, 1, 4, TempoTrend.Stable)]
            : detected?.Tempo ?? [];
        var meter = Meter is { } signature
            ? [new MeterSection(0, duration, signature.Numerator, signature.Denominator, 1)]
            : detected?.Meter ?? [];

        return new RhythmAnalysis(RhythmAnalysis.CurrentVersion, duration, detected?.Beats ?? [], tempo, meter);
    }
}
