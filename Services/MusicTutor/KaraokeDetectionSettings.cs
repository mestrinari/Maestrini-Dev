namespace MaestriniDev.Services.MusicTutor;

public sealed record KaraokeDetectionSettings(string ChordEngine = "chordino", double MinimumChordSeconds = 0.25,
    bool MergeChords = true, string VocalEngine = "swiftf0", double VocalConfidence = 0.55,
    double VocalStepSeconds = 0.04, double VocalMinHz = 75, double VocalMaxHz = 1200,
    string InstrumentNoteEngine = "basic_pitch", BasicPitchParameters? NoteParameters = null,
    string RhythmSource = "direct", bool RhythmDbn = false, string MixPolicy = "audible",
    bool VocalMonophonicNoOverlap = false, bool FitVocalNotesToLyrics = false)
{
    public KaraokeDetectionSettings Validate()
    {
        if (ChordEngine is not ("chordino" or "btc") || VocalEngine is not ("swiftf0" or "pesto"))
            throw new FormatException("Selecione um motor de acordes e um motor vocal válidos.");
        new HarmonyParameters(MinimumChordSeconds, MergeChords).Validate();
        if (InstrumentNoteEngine is not ("basic_pitch" or "piano_transcription")) throw new FormatException("Motor de notas instrumentais inválido.");
        NoteParameters?.Validate();
        if (RhythmSource is not ("direct" or "hpss")) throw new FormatException("Origem do ritmo inválida.");
        if (MixPolicy is not ("audible" or "all_enabled")) throw new FormatException("Política de entrada da mixagem inválida.");
        VocalOptions.Pitch!.Validate();
        if (!double.IsFinite(VocalStepSeconds) || VocalStepSeconds is < 0.01 or > 0.10)
            throw new FormatException("Resolução das notas: use entre 10 e 100 ms.");
        return this;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string MixPolicyDescription => MixPolicy == "all_enabled"
        ? "Trilhas habilitadas (sem Mute/Solo)"
        : "Mixagem audível da mesa (respeita Mute/Solo)";

    [System.Text.Json.Serialization.JsonIgnore]
    public MusicAnalysisOptions InstrumentNoteOptions => InstrumentNoteEngine == "piano_transcription" ? new(MusicAnalysisMode.PianoTranscribe) :
        new(MusicAnalysisMode.Transcribe, Engines: ["basic_pitch"], BasicPitch: NoteParameters);
    [System.Text.Json.Serialization.JsonIgnore]
    public MusicAnalysisOptions ChordOptions => new(MusicAnalysisMode.Chords, Engines: [ChordEngine],
        Harmony: new HarmonyParameters(MinimumChordSeconds, MergeChords));
    [System.Text.Json.Serialization.JsonIgnore]
    public MusicAnalysisOptions VocalOptions => new(MusicAnalysisMode.Tuner, Engines: [VocalEngine],
        Pitch: new PitchFilterParameters(HighpassCutoffHz: Math.Clamp(VocalMinHz * 0.75, 15, 300),
            MinPitchHz: VocalMinHz, MaxPitchHz: VocalMaxHz, SwiftF0Confidence: VocalConfidence,
            PestoConfidence: VocalConfidence, PestoStepSizeMs: VocalStepSeconds * 1000));
}
