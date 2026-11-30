using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed record BeatEvent(double Seconds, bool IsDownbeat, double Confidence);

[JsonConverter(typeof(JsonStringEnumConverter<TempoTrend>))]
internal enum TempoTrend { Stable, Accelerando, Ritardando, AbruptChange }

internal sealed record TempoSegment(double Start, double End, double StartBpm, double EndBpm,
    int PulseNumerator, int PulseDenominator, TempoTrend Trend);
internal sealed record MeterSection(double Start, double End, int? Numerator, int? Denominator, double Confidence);

internal sealed record RhythmAnalysis(int SchemaVersion, double DurationSeconds, BeatEvent[] Beats,
    TempoSegment[] Tempo, MeterSection[] Meter)
{
    internal const int CurrentVersion = 1;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static RhythmAnalysis Parse(string json)
    {
        var result = JsonSerializer.Deserialize<RhythmAnalysis>(json, Options)
            ?? throw new InvalidDataException("Análise rítmica ausente.");
        result.Validate();
        return result;
    }

    internal string Serialize()
    {
        Validate();
        return JsonSerializer.Serialize(this, Options);
    }

    private void Validate()
    {
        if (SchemaVersion != CurrentVersion || !Positive(DurationSeconds) || Beats is null || Tempo is null || Meter is null)
            throw new InvalidDataException("Versão ou duração inválida na análise rítmica.");

        var previous = -1d;
        foreach (var beat in Beats)
        {
            if (beat is null || !InTrack(beat.Seconds) || beat.Seconds <= previous || !ValidConfidence(beat.Confidence))
                throw new InvalidDataException("Batida inválida ou fora de ordem.");
            previous = beat.Seconds;
        }

        previous = 0;
        foreach (var segment in Tempo)
        {
            if (segment is null || !ValidInterval(segment.Start, segment.End, previous)
                || !Positive(segment.StartBpm) || !Positive(segment.EndBpm) || segment.PulseNumerator < 1
                || !ValidDenominator(segment.PulseDenominator) || !Enum.IsDefined(segment.Trend))
                throw new InvalidDataException("Segmento de andamento inválido.");
            previous = segment.End;
        }

        previous = 0;
        foreach (var section in Meter)
        {
            if (section is null || !ValidInterval(section.Start, section.End, previous)
                || !ValidConfidence(section.Confidence)
                || !(section.Numerator is null && section.Denominator is null
                    || section.Numerator is > 0 && section.Denominator is int denominator && ValidDenominator(denominator)))
                throw new InvalidDataException("Seção de compasso inválida.");
            previous = section.End;
        }
    }

    private bool InTrack(double seconds) => double.IsFinite(seconds) && seconds >= 0 && seconds <= DurationSeconds;
    private bool ValidInterval(double start, double end, double previous) =>
        InTrack(start) && InTrack(end) && start >= previous && end > start;
    private static bool Positive(double number) => double.IsFinite(number) && number > 0;
    private static bool ValidConfidence(double number) => number is >= 0 and <= 1;
    private static bool ValidDenominator(int number) => number > 0 && (number & (number - 1)) == 0;
}
