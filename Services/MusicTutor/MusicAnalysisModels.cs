using System.Text.Json.Serialization;

namespace MaestriniDev.Services.MusicTutor;

public enum MusicAnalysisMode
{
    Tuner,
    Chords,
    Transcribe,
    Full
}

public sealed record MusicAnalysisOptions(
    MusicAnalysisMode Mode = MusicAnalysisMode.Full,
    IReadOnlyList<string>? Engines = null,
    TimeSpan? Timeout = null);

public sealed record MusicHealthReport(
    [property: JsonPropertyName("schema_version")] string SchemaVersion,
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("engines")] IReadOnlyDictionary<string, bool> Engines,
    [property: JsonPropertyName("versions")] IReadOnlyDictionary<string, string> Versions,
    [property: JsonPropertyName("warnings")] IReadOnlyList<string> Warnings);

public sealed record PitchFrame(
    [property: JsonPropertyName("time_s")] double TimeSeconds,
    [property: JsonPropertyName("hz")] double Hz,
    [property: JsonPropertyName("confidence")] double Confidence);

public sealed record PitchEngineResult(
    [property: JsonPropertyName("engine")] string Engine,
    [property: JsonPropertyName("median_hz")] double? MedianHz,
    [property: JsonPropertyName("confidence")] double Confidence,
    [property: JsonPropertyName("latency_ms")] double LatencyMs,
    [property: JsonPropertyName("frames")] IReadOnlyList<PitchFrame> Frames);

public sealed record TunerComparisonResult(
    [property: JsonPropertyName("engines")] IReadOnlyDictionary<string, PitchEngineResult> Engines);

public sealed record ChordSegment(
    [property: JsonPropertyName("chord")] string Chord,
    [property: JsonPropertyName("start")] double StartSeconds,
    [property: JsonPropertyName("end")] double EndSeconds);

public sealed record ChordEngineResult(
    [property: JsonPropertyName("engine")] string Engine,
    [property: JsonPropertyName("latency_ms")] double LatencyMs,
    [property: JsonPropertyName("segments")] IReadOnlyList<ChordSegment> Segments,
    [property: JsonPropertyName("vocabulary")] string? Vocabulary = null);

public sealed record ChordsComparisonResult(
    [property: JsonPropertyName("engines")] IReadOnlyDictionary<string, ChordEngineResult> Engines);

public sealed record TranscribedNote(
    [property: JsonPropertyName("start")] double StartSeconds,
    [property: JsonPropertyName("end")] double EndSeconds,
    [property: JsonPropertyName("midi")] int Midi,
    [property: JsonPropertyName("note")] string Note,
    [property: JsonPropertyName("amplitude")] double Amplitude);

public sealed record TranscriptionResult(
    [property: JsonPropertyName("engine")] string Engine,
    [property: JsonPropertyName("latency_ms")] double LatencyMs,
    [property: JsonPropertyName("notes")] IReadOnlyList<TranscribedNote> Notes);

public sealed record MusicAnalysisResult(
    [property: JsonPropertyName("schema_version")] string SchemaVersion,
    [property: JsonPropertyName("sample_rate")] int SampleRate,
    [property: JsonPropertyName("duration_s")] double DurationSeconds,
    [property: JsonPropertyName("tuner")] TunerComparisonResult? Tuner,
    [property: JsonPropertyName("chords")] ChordsComparisonResult? Chords,
    [property: JsonPropertyName("warnings")] IReadOnlyList<string> Warnings,
    [property: JsonPropertyName("transcription")] TranscriptionResult? Transcription = null);

public sealed record GuitarStringTarget(string Name, double TargetHz);

public sealed record TuningDeviationResult(
    string StringName,
    double TargetHz,
    double DetectedHz,
    double Cents,
    double Confidence,
    string Status,
    string MechanicalAction,
    bool PossibleOctaveError);

