using System.Text.Json.Serialization;

namespace MaestriniDev.Services.MusicTutor;

public enum MusicAnalysisMode
{
    Tuner,
    Chords,
    Transcribe,
    Full,
    PianoTranscribe
}

public sealed record MusicAnalysisOptions(
    MusicAnalysisMode Mode = MusicAnalysisMode.Full,
    IReadOnlyList<string>? Engines = null,
    TimeSpan? Timeout = null,
    PitchFilterParameters? Pitch = null,
    HarmonyParameters? Harmony = null,
    BasicPitchParameters? BasicPitch = null,
    PianoParameters? Piano = null)
{
    internal bool HasCustomMusicConfig =>
        (Pitch is not null && !Pitch.IsDefault)
        || (Harmony is not null && !Harmony.IsDefault)
        || (BasicPitch is not null && !BasicPitch.IsDefault);

    internal bool HasCustomPianoConfig => Piano is not null && !Piano.IsDefault;
}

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
    [property: JsonPropertyName("amplitude")] double Amplitude,
    [property: JsonPropertyName("velocity"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Velocity = null,
    [property: JsonPropertyName("notation"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NoteNotation? Notation = null,
    [property: JsonPropertyName("is_rest"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsRest = false);

public sealed record NoteNotation(
    [property: JsonPropertyName("voice")] int Voice = 1,
    [property: JsonPropertyName("staff")] int Staff = 1,
    [property: JsonPropertyName("type")] string? Type = null,
    [property: JsonPropertyName("stem")] string? Stem = null,
    [property: JsonPropertyName("system")] int? System = null);

public sealed record TranscribedPedal(
    [property: JsonPropertyName("start")] double StartSeconds,
    [property: JsonPropertyName("end")] double EndSeconds,
    [property: JsonPropertyName("control")] int Control = 64);

public sealed record TranscriptionResult(
    [property: JsonPropertyName("engine")] string Engine,
    [property: JsonPropertyName("latency_ms")] double LatencyMs,
    [property: JsonPropertyName("notes")] IReadOnlyList<TranscribedNote> Notes,
    [property: JsonPropertyName("pedals"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TranscribedPedal>? Pedals = null,
    [property: JsonPropertyName("total_notes"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TotalNotes = null,
    [property: JsonPropertyName("total_pedals"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TotalPedals = null,
    [property: JsonPropertyName("amplitude_source"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AmplitudeSource = null,
    [property: JsonPropertyName("timing_semantics"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TimingSemantics = null,
    [property: JsonPropertyName("voice_count"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? VoiceCount = null,
    [property: JsonPropertyName("quantization"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Quantization = null)
{
    internal const string PianoEngine = "piano_transcription";
}

public sealed record MusicAnalysisResult(
    [property: JsonPropertyName("schema_version")] string SchemaVersion,
    [property: JsonPropertyName("sample_rate")] int SampleRate,
    [property: JsonPropertyName("duration_s")] double DurationSeconds,
    [property: JsonPropertyName("tuner")] TunerComparisonResult? Tuner,
    [property: JsonPropertyName("chords")] ChordsComparisonResult? Chords,
    [property: JsonPropertyName("warnings")] IReadOnlyList<string> Warnings,
    [property: JsonPropertyName("transcription")] TranscriptionResult? Transcription = null)
{
    [JsonPropertyName("status"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Status { get; init; }

    [JsonPropertyName("engine_status"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? EngineStatus { get; init; }
}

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

