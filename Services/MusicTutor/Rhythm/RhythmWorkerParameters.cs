using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

public sealed record BeatThisParameters(bool Dbn = false)
{
    public bool IsDefault => !Dbn;

    public BeatThisParameters Validate() => this;

    internal string ToCanonicalJson() => JsonSerializer.Serialize(new { dbn = Dbn });
}

public sealed record OnsetParameters(
    double HighpassHz = 80.0,
    double ProminenceRatio = 0.06,
    double MinDistanceMs = 40.0)
{
    public bool IsDefault =>
        Math.Abs(HighpassHz - 80.0) < 1e-9
        && Math.Abs(ProminenceRatio - 0.06) < 1e-9
        && Math.Abs(MinDistanceMs - 40.0) < 1e-9;

    public OnsetParameters Validate()
    {
        if (!double.IsFinite(HighpassHz) || HighpassHz is < 20.0 or > 500.0)
            throw new FormatException("Onsets: corte passa-altas deve estar entre 20 e 500 Hz.");
        if (!double.IsFinite(ProminenceRatio) || ProminenceRatio is < 0.005 or > 0.5)
            throw new FormatException("Onsets: proeminência deve estar entre 0,005 e 0,5.");
        if (!double.IsFinite(MinDistanceMs) || MinDistanceMs is < 10.0 or > 250.0)
            throw new FormatException("Onsets: distância mínima deve estar entre 10 e 250 ms.");
        return this;
    }

    internal string ToCanonicalJson() => JsonSerializer.Serialize(new
    {
        highpass_hz = Math.Round(HighpassHz, 4),
        prominence_ratio = Math.Round(ProminenceRatio, 4),
        min_distance_ms = Math.Round(MinDistanceMs, 4)
    });
}

public sealed record TempoSegmentParameters(
    double Penalty = 0.002,
    int MinimumSegmentIntervals = 4,
    int? FixedPulsesPerBar = null)
{
    public bool IsDefault =>
        Math.Abs(Penalty - 0.002) < 1e-9
        && MinimumSegmentIntervals == 4
        && FixedPulsesPerBar is null;

    public TempoSegmentParameters Validate()
    {
        if (!double.IsFinite(Penalty) || Penalty is < 0.0001 or > 0.2)
            throw new FormatException("Segmentação de andamento: penalidade (pen) deve estar entre 0,0001 e 0,2.");
        if (MinimumSegmentIntervals is < 2 or > 64)
            throw new FormatException("Segmentação de andamento: intervalo mínimo de batidas deve estar entre 2 e 64.");
        if (FixedPulsesPerBar is int pulses && pulses is < 2 or > 12)
            throw new FormatException("Ritmo: pulsos fixos por compasso devem estar entre 2 e 12 ou vazios.");
        return this;
    }

    internal string ToCanonicalJson() => JsonSerializer.Serialize(new
    {
        penalty = Math.Round(Penalty, 6),
        minimum_segment_intervals = MinimumSegmentIntervals,
        fixed_pulses_per_bar = FixedPulsesPerBar
    });
}

public sealed record StructureParameters(
    int GaussianKernel = 24,
    int MedianFilter = 3,
    int PeakDistance = 20)
{
    public bool IsDefault =>
        GaussianKernel == 24 && MedianFilter == 3 && PeakDistance == 20;

    public StructureParameters Validate()
    {
        if (GaussianKernel is < 4 or > 96)
            throw new FormatException("MSAF: kernel gaussiano (M_gaussian) deve estar entre 4 e 96.");
        if (MedianFilter is < 1 or > 15)
            throw new FormatException("MSAF: filtro mediano (m_median) deve estar entre 1 e 15.");
        if (PeakDistance is < 4 or > 96)
            throw new FormatException("MSAF: distância mínima de picos (L_peaks) deve estar entre 4 e 96.");
        return this;
    }

    internal string ToCanonicalJson() => JsonSerializer.Serialize(new
    {
        gaussian_kernel = GaussianKernel,
        median_filter = MedianFilter,
        peak_distance = PeakDistance
    });
}

public sealed record RhythmPipelineParameters(
    BeatThisParameters? BeatThis = null,
    OnsetParameters? Onsets = null,
    TempoSegmentParameters? Tempo = null)
{
    public static RhythmPipelineParameters Default { get; } = new(
        new BeatThisParameters(), new OnsetParameters(), new TempoSegmentParameters());

    [JsonIgnore]
    public bool IsDefault =>
        (BeatThis is null || BeatThis.IsDefault)
        && (Onsets is null || Onsets.IsDefault)
        && (Tempo is null || Tempo.IsDefault);

    public RhythmPipelineParameters Validate()
    {
        BeatThis?.Validate();
        Onsets?.Validate();
        Tempo?.Validate();
        return this;
    }

    internal string SummaryText() => string.Create(CultureInfo.InvariantCulture,
        $"BeatThis(dbn={(BeatThis?.Dbn == true)}), Onsets(hp={Onsets?.HighpassHz ?? 80:0}Hz, prom={Onsets?.ProminenceRatio ?? 0.06:0.###}, dist={Onsets?.MinDistanceMs ?? 40:0}ms), Ruptures(pen={Tempo?.Penalty ?? 0.002:0.####}, min={Tempo?.MinimumSegmentIntervals ?? 4}, pulsos={Tempo?.FixedPulsesPerBar?.ToString() ?? "auto"})");
}
