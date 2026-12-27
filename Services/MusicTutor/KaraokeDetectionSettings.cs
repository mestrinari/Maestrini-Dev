namespace MaestriniDev.Services.MusicTutor;

public sealed record KaraokeDetectionSettings(string ChordEngine = "chordino", double MinimumChordSeconds = 0.25,
    bool MergeChords = true, string VocalEngine = "swiftf0", double VocalConfidence = 0.55,
    double VocalStepSeconds = 0.04, double VocalMinHz = 75, double VocalMaxHz = 1200)
{
    public KaraokeDetectionSettings Validate()
    {
        if (ChordEngine is not ("chordino" or "btc") || VocalEngine is not ("swiftf0" or "pesto"))
            throw new FormatException("Selecione um motor de acordes e um motor vocal válidos.");
        new HarmonyParameters(MinimumChordSeconds, MergeChords).Validate();
        VocalOptions.Pitch!.Validate();
        if (!double.IsFinite(VocalStepSeconds) || VocalStepSeconds is < 0.01 or > 0.10)
            throw new FormatException("Resolução das notas: use entre 10 e 100 ms.");
        return this;
    }

    public MusicAnalysisOptions ChordOptions => new(MusicAnalysisMode.Chords, Engines: [ChordEngine],
        Harmony: new HarmonyParameters(MinimumChordSeconds, MergeChords));
    public MusicAnalysisOptions VocalOptions => new(MusicAnalysisMode.Tuner, Engines: [VocalEngine],
        Pitch: new PitchFilterParameters(HighpassCutoffHz: Math.Clamp(VocalMinHz * 0.75, 15, 300),
            MinPitchHz: VocalMinHz, MaxPitchHz: VocalMaxHz, SwiftF0Confidence: VocalConfidence,
            PestoConfidence: VocalConfidence, PestoStepSizeMs: VocalStepSeconds * 1000));
}
