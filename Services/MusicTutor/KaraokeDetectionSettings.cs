namespace MaestriniDev.Services.MusicTutor;

public sealed record KaraokeDetectionSettings(string ChordEngine = "chordino", double MinimumChordSeconds = 0.25,
    bool MergeChords = true, string VocalEngine = "swiftf0", double VocalConfidence = 0.55,
    double VocalStepSeconds = 0.04, double VocalMinHz = 75, double VocalMaxHz = 1200,
    string InstrumentNoteEngine = "basic_pitch", BasicPitchParameters? NoteParameters = null,
    string RhythmSource = "direct", bool RhythmDbn = false, string MixPolicy = "audible",
    bool VocalMonophonicNoOverlap = false, bool FitVocalNotesToLyrics = false,
    bool CorrectVocalOctaveJumps = false, bool UseSecondaryVocalEngine = false,
    double VocalLyricSnapSeconds = 0.25, double ChordOffsetMs = 0, string BtcVocabulary = "auto")
{
    internal static IReadOnlyList<(string Name, KaraokeDetectionSettings Settings)> Presets { get; } =
    [
        ("Voz equilibrada", new(VocalMonophonicNoOverlap: true, FitVocalNotesToLyrics: true, CorrectVocalOctaveJumps: true)),
        ("Voz grave · 50–420 Hz", new(VocalEngine: "pesto", VocalMinHz: 50, VocalMaxHz: 420, VocalConfidence: 0.45,
            VocalMonophonicNoOverlap: true, FitVocalNotesToLyrics: true, CorrectVocalOctaveJumps: true, UseSecondaryVocalEngine: true)),
        ("Voz aguda · 140–1600 Hz", new(VocalEngine: "pesto", VocalMinHz: 140, VocalMaxHz: 1600, VocalConfidence: 0.48,
            VocalStepSeconds: 0.025, VocalMonophonicNoOverlap: true, FitVocalNotesToLyrics: true, CorrectVocalOctaveJumps: true,
            UseSecondaryVocalEngine: true, VocalLyricSnapSeconds: 0.18)),
        ("Canto rápido e trocas de acorde", new(MinimumChordSeconds: 0.10, MergeChords: false, VocalEngine: "pesto",
            VocalStepSeconds: 0.02, VocalConfidence: 0.50, VocalMonophonicNoOverlap: true, FitVocalNotesToLyrics: true,
            CorrectVocalOctaveJumps: true, VocalLyricSnapSeconds: 0.12)),
        ("Voz suave e sustentada", new(MinimumChordSeconds: 0.40, VocalEngine: "pesto", VocalConfidence: 0.38,
            VocalMonophonicNoOverlap: true, FitVocalNotesToLyrics: true, CorrectVocalOctaveJumps: true,
            UseSecondaryVocalEngine: true, VocalLyricSnapSeconds: 0.32)),
        ("Harmonia detalhada · BTC", new(ChordEngine: "btc", MinimumChordSeconds: 0.18, BtcVocabulary: "170",
            VocalMonophonicNoOverlap: true, FitVocalNotesToLyrics: true, CorrectVocalOctaveJumps: true))
    ];

    public KaraokeDetectionSettings Validate()
    {
        if (ChordEngine is not ("chordino" or "btc") || VocalEngine is not ("swiftf0" or "pesto"))
            throw new FormatException("Selecione um motor de acordes e um motor vocal válidos.");
        ChordOptions.Harmony!.Validate();
        if (InstrumentNoteEngine is not ("basic_pitch" or "piano_transcription")) throw new FormatException("Motor de notas instrumentais inválido.");
        NoteParameters?.Validate();
        if (RhythmSource is not ("direct" or "hpss")) throw new FormatException("Origem do ritmo inválida.");
        if (MixPolicy is not ("audible" or "all_enabled")) throw new FormatException("Política de entrada da mixagem inválida.");
        VocalOptions.Pitch!.Validate();
        if (!double.IsFinite(VocalStepSeconds) || VocalStepSeconds is < 0.01 or > 0.10)
            throw new FormatException("Resolução das notas: use entre 10 e 100 ms.");
        if (!double.IsFinite(VocalLyricSnapSeconds) || VocalLyricSnapSeconds is < 0 or > 0.5)
            throw new FormatException("Janela de encaixe da voz: use entre 0 e 500 ms.");
        if (!double.IsFinite(ChordOffsetMs) || ChordOffsetMs is < -500 or > 500)
            throw new FormatException("Deslocamento dos acordes: use entre -500 e +500 ms.");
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
        Harmony: new HarmonyParameters(MinimumChordSeconds, MergeChords, BtcVocabulary: BtcVocabulary));
    [System.Text.Json.Serialization.JsonIgnore]
    public MusicAnalysisOptions VocalOptions => new(MusicAnalysisMode.Tuner,
        Engines: UseSecondaryVocalEngine ? [VocalEngine, VocalEngine == "swiftf0" ? "pesto" : "swiftf0"] : [VocalEngine],
        Pitch: new PitchFilterParameters(HighpassCutoffHz: Math.Clamp(VocalMinHz * 0.75, 15, 300),
            MinPitchHz: VocalMinHz, MaxPitchHz: VocalMaxHz, SwiftF0Confidence: VocalConfidence,
            PestoConfidence: VocalConfidence, PestoStepSizeMs: VocalStepSeconds * 1000));
}
