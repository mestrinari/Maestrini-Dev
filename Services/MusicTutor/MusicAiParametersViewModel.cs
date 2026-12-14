using System.ComponentModel;
using System.Globalization;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Services.MusicTutor;

[Flags]
internal enum AudioSettingsArea
{
    Pitch = 1, Harmony = 2, BasicPitch = 4, Piano = 8, Rhythm = 16, Structure = 32, Demucs = 64,
    All = Pitch | Harmony | BasicPitch | Piano | Rhythm | Structure | Demucs
}

internal sealed class MusicAiParametersViewModel : INotifyPropertyChanged
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool _enableHighpass;
    private string _highpassCutoffHz = "";
    private string _highpassOrder = "";
    private string _minPitchHz = "";
    private string _maxPitchHz = "";
    private string _swiftF0Confidence = "";
    private string _pestoConfidence = "";
    private string _pestoStepSizeMs = "";

    private string _minChordDurationSeconds = "";
    private bool _mergeConsecutiveChords;
    private string _minKeyConfidence = "";
    private string _chordinoOutput = "simplechord";
    private string _btcVocabulary = "auto";
    private string _btcEndToleranceFrames = "";

    private string _bpOnsetThreshold = "";
    private string _bpFrameThreshold = "";
    private string _bpMinNoteLengthMs = "";
    private bool _bpMelodiaTrick;
    private string _bpMinFreqHz = "";
    private string _bpMaxFreqHz = "";
    private bool _bpMultiplePitchBends;

    private string _pianoOnsetThreshold = "";
    private string _pianoOffsetThreshold = "";
    private string _pianoFrameThreshold = "";
    private string _pianoPedalOffsetThreshold = "";
    private string _pianoMinNoteMs = "";
    private string _pianoCpuThreads = "";

    private bool _beatThisDbn;
    private string _onsetHighpassHz = "";
    private string _onsetProminenceRatio = "";
    private string _onsetMinDistanceMs = "";
    private string _tempoPenalty = "";
    private string _tempoMinIntervals = "";
    private string _fixedPulsesPerBar = "";

    private string _structureGaussianKernel = "";
    private string _structureMedianFilter = "";
    private string _structurePeakDistance = "";

    private string _demucsShifts = "";
    private string _demucsOverlap = "";
    private string _demucsSegmentSeconds = "";

    public MusicAiParametersViewModel() => LoadFrom(MusicAiParameterProfile.Default);

    public IReadOnlyList<AiParameterInfo> Catalog => MusicAiParameterProfile.Catalog;

    public bool EnableHighpass { get => _enableHighpass; set => SetField(ref _enableHighpass, value, nameof(EnableHighpass)); }
    public string HighpassCutoffHz { get => _highpassCutoffHz; set => SetField(ref _highpassCutoffHz, value, nameof(HighpassCutoffHz)); }
    public string HighpassOrder { get => _highpassOrder; set => SetField(ref _highpassOrder, value, nameof(HighpassOrder)); }
    public string MinPitchHz { get => _minPitchHz; set => SetField(ref _minPitchHz, value, nameof(MinPitchHz)); }
    public string MaxPitchHz { get => _maxPitchHz; set => SetField(ref _maxPitchHz, value, nameof(MaxPitchHz)); }
    public string SwiftF0Confidence { get => _swiftF0Confidence; set => SetField(ref _swiftF0Confidence, value, nameof(SwiftF0Confidence)); }
    public string PestoConfidence { get => _pestoConfidence; set => SetField(ref _pestoConfidence, value, nameof(PestoConfidence)); }
    public string PestoStepSizeMs { get => _pestoStepSizeMs; set => SetField(ref _pestoStepSizeMs, value, nameof(PestoStepSizeMs)); }

    public string MinChordDurationSeconds { get => _minChordDurationSeconds; set => SetField(ref _minChordDurationSeconds, value, nameof(MinChordDurationSeconds)); }
    public bool MergeConsecutiveChords { get => _mergeConsecutiveChords; set => SetField(ref _mergeConsecutiveChords, value, nameof(MergeConsecutiveChords)); }
    public string MinKeyConfidence { get => _minKeyConfidence; set => SetField(ref _minKeyConfidence, value, nameof(MinKeyConfidence)); }
    public string ChordinoOutput { get => _chordinoOutput; set => SetField(ref _chordinoOutput, value, nameof(ChordinoOutput)); }
    public string BtcVocabulary { get => _btcVocabulary; set => SetField(ref _btcVocabulary, value, nameof(BtcVocabulary)); }
    public string BtcEndToleranceFrames { get => _btcEndToleranceFrames; set => SetField(ref _btcEndToleranceFrames, value, nameof(BtcEndToleranceFrames)); }

    public string BpOnsetThreshold { get => _bpOnsetThreshold; set => SetField(ref _bpOnsetThreshold, value, nameof(BpOnsetThreshold)); }
    public string BpFrameThreshold { get => _bpFrameThreshold; set => SetField(ref _bpFrameThreshold, value, nameof(BpFrameThreshold)); }
    public string BpMinNoteLengthMs { get => _bpMinNoteLengthMs; set => SetField(ref _bpMinNoteLengthMs, value, nameof(BpMinNoteLengthMs)); }
    public bool BpMelodiaTrick { get => _bpMelodiaTrick; set => SetField(ref _bpMelodiaTrick, value, nameof(BpMelodiaTrick)); }
    public string BpMinFreqHz { get => _bpMinFreqHz; set => SetField(ref _bpMinFreqHz, value, nameof(BpMinFreqHz)); }
    public string BpMaxFreqHz { get => _bpMaxFreqHz; set => SetField(ref _bpMaxFreqHz, value, nameof(BpMaxFreqHz)); }
    public bool BpMultiplePitchBends { get => _bpMultiplePitchBends; set => SetField(ref _bpMultiplePitchBends, value, nameof(BpMultiplePitchBends)); }

    public string PianoOnsetThreshold { get => _pianoOnsetThreshold; set => SetField(ref _pianoOnsetThreshold, value, nameof(PianoOnsetThreshold)); }
    public string PianoOffsetThreshold { get => _pianoOffsetThreshold; set => SetField(ref _pianoOffsetThreshold, value, nameof(PianoOffsetThreshold)); }
    public string PianoFrameThreshold { get => _pianoFrameThreshold; set => SetField(ref _pianoFrameThreshold, value, nameof(PianoFrameThreshold)); }
    public string PianoPedalOffsetThreshold { get => _pianoPedalOffsetThreshold; set => SetField(ref _pianoPedalOffsetThreshold, value, nameof(PianoPedalOffsetThreshold)); }
    public string PianoMinNoteMs { get => _pianoMinNoteMs; set => SetField(ref _pianoMinNoteMs, value, nameof(PianoMinNoteMs)); }
    public string PianoCpuThreads { get => _pianoCpuThreads; set => SetField(ref _pianoCpuThreads, value, nameof(PianoCpuThreads)); }

    public bool BeatThisDbn { get => _beatThisDbn; set => SetField(ref _beatThisDbn, value, nameof(BeatThisDbn)); }
    public string OnsetHighpassHz { get => _onsetHighpassHz; set => SetField(ref _onsetHighpassHz, value, nameof(OnsetHighpassHz)); }
    public string OnsetProminenceRatio { get => _onsetProminenceRatio; set => SetField(ref _onsetProminenceRatio, value, nameof(OnsetProminenceRatio)); }
    public string OnsetMinDistanceMs { get => _onsetMinDistanceMs; set => SetField(ref _onsetMinDistanceMs, value, nameof(OnsetMinDistanceMs)); }
    public string TempoPenalty { get => _tempoPenalty; set => SetField(ref _tempoPenalty, value, nameof(TempoPenalty)); }
    public string TempoMinIntervals { get => _tempoMinIntervals; set => SetField(ref _tempoMinIntervals, value, nameof(TempoMinIntervals)); }
    public string FixedPulsesPerBar { get => _fixedPulsesPerBar; set => SetField(ref _fixedPulsesPerBar, value, nameof(FixedPulsesPerBar)); }

    public string StructureGaussianKernel { get => _structureGaussianKernel; set => SetField(ref _structureGaussianKernel, value, nameof(StructureGaussianKernel)); }
    public string StructureMedianFilter { get => _structureMedianFilter; set => SetField(ref _structureMedianFilter, value, nameof(StructureMedianFilter)); }
    public string StructurePeakDistance { get => _structurePeakDistance; set => SetField(ref _structurePeakDistance, value, nameof(StructurePeakDistance)); }

    public string DemucsShifts { get => _demucsShifts; set => SetField(ref _demucsShifts, value, nameof(DemucsShifts)); }
    public string DemucsOverlap { get => _demucsOverlap; set => SetField(ref _demucsOverlap, value, nameof(DemucsOverlap)); }
    public string DemucsSegmentSeconds { get => _demucsSegmentSeconds; set => SetField(ref _demucsSegmentSeconds, value, nameof(DemucsSegmentSeconds)); }

    public void ResetDefaults() => LoadFrom(MusicAiParameterProfile.Default);

    public void LoadFrom(MusicAiParameterProfile profile, AudioSettingsArea areas = AudioSettingsArea.All)
    {
        if (areas.HasFlag(AudioSettingsArea.Pitch))
        {
            EnableHighpass = profile.Pitch.EnableHighpass;
            HighpassCutoffHz = profile.Pitch.HighpassCutoffHz.ToString(Invariant);
            HighpassOrder = profile.Pitch.HighpassOrder.ToString(Invariant);
            MinPitchHz = profile.Pitch.MinPitchHz.ToString(Invariant);
            MaxPitchHz = profile.Pitch.MaxPitchHz.ToString(Invariant);
            SwiftF0Confidence = profile.Pitch.SwiftF0Confidence.ToString(Invariant);
            PestoConfidence = profile.Pitch.PestoConfidence.ToString(Invariant);
            PestoStepSizeMs = profile.Pitch.PestoStepSizeMs.ToString(Invariant);
        }

        if (areas.HasFlag(AudioSettingsArea.Harmony))
        {
            MinChordDurationSeconds = profile.Harmony.MinChordDurationSeconds.ToString(Invariant);
            MergeConsecutiveChords = profile.Harmony.MergeConsecutiveChords;
            MinKeyConfidence = profile.Harmony.MinKeyConfidence.ToString(Invariant);
            ChordinoOutput = profile.Harmony.ChordinoOutput;
            BtcVocabulary = profile.Harmony.BtcVocabulary;
            BtcEndToleranceFrames = profile.Harmony.BtcEndToleranceFrames.ToString(Invariant);
        }

        if (areas.HasFlag(AudioSettingsArea.BasicPitch))
        {
            BpOnsetThreshold = profile.BasicPitch.OnsetThreshold.ToString(Invariant);
            BpFrameThreshold = profile.BasicPitch.FrameThreshold.ToString(Invariant);
            BpMinNoteLengthMs = profile.BasicPitch.MinimumNoteLengthMs.ToString(Invariant);
            BpMelodiaTrick = profile.BasicPitch.MelodiaTrick;
            BpMinFreqHz = profile.BasicPitch.MinimumFrequencyHz.ToString(Invariant);
            BpMaxFreqHz = profile.BasicPitch.MaximumFrequencyHz.ToString(Invariant);
            BpMultiplePitchBends = profile.BasicPitch.MultiplePitchBends;
        }

        if (areas.HasFlag(AudioSettingsArea.Piano))
        {
            PianoOnsetThreshold = profile.Piano.OnsetThreshold.ToString(Invariant);
            PianoOffsetThreshold = profile.Piano.OffsetThreshold.ToString(Invariant);
            PianoFrameThreshold = profile.Piano.FrameThreshold.ToString(Invariant);
            PianoPedalOffsetThreshold = profile.Piano.PedalOffsetThreshold.ToString(Invariant);
            PianoMinNoteMs = profile.Piano.MinimumNoteDurationMs.ToString(Invariant);
            PianoCpuThreads = profile.Piano.CpuThreads?.ToString(Invariant) ?? "";
        }

        if (areas.HasFlag(AudioSettingsArea.Rhythm))
        {
            BeatThisDbn = profile.BeatThis.Dbn;
            OnsetHighpassHz = profile.Onsets.HighpassHz.ToString(Invariant);
            OnsetProminenceRatio = profile.Onsets.ProminenceRatio.ToString(Invariant);
            OnsetMinDistanceMs = profile.Onsets.MinDistanceMs.ToString(Invariant);
            TempoPenalty = profile.Tempo.Penalty.ToString(Invariant);
            TempoMinIntervals = profile.Tempo.MinimumSegmentIntervals.ToString(Invariant);
            FixedPulsesPerBar = profile.Tempo.FixedPulsesPerBar?.ToString(Invariant) ?? "";
        }

        if (areas.HasFlag(AudioSettingsArea.Structure))
        {
            StructureGaussianKernel = profile.Structure.GaussianKernel.ToString(Invariant);
            StructureMedianFilter = profile.Structure.MedianFilter.ToString(Invariant);
            StructurePeakDistance = profile.Structure.PeakDistance.ToString(Invariant);
        }

        if (areas.HasFlag(AudioSettingsArea.Demucs))
        {
            DemucsShifts = profile.Demucs.Shifts.ToString(Invariant);
            DemucsOverlap = profile.Demucs.Overlap.ToString(Invariant);
            DemucsSegmentSeconds = profile.Demucs.SegmentSeconds?.ToString(Invariant) ?? "";
        }
    }

    internal void ApplyUsePreset(AudioSettingsArea area, string preset)
    {
        var defaults = MusicAiParameterProfile.Default;
        var profile = (area, preset) switch
        {
            (_, "default") => defaults,
            (AudioSettingsArea.Pitch, "bass") => defaults with
            {
                Pitch = defaults.Pitch with { HighpassCutoffHz = 25, MinPitchHz = 25, MaxPitchHz = 1000 }
            },
            (AudioSettingsArea.Pitch, "noise") => MusicAiParameterProfile.BuiltInProfiles[3],
            (AudioSettingsArea.Harmony, "passing") => MusicAiParameterProfile.BuiltInProfiles[1],
            (AudioSettingsArea.Harmony, "stable") => defaults with
            {
                Harmony = defaults.Harmony with { MinChordDurationSeconds = 0.50, MinKeyConfidence = 0.65 }
            },
            (AudioSettingsArea.BasicPitch, "soft") => MusicAiParameterProfile.BuiltInProfiles[1],
            (AudioSettingsArea.BasicPitch, "firm") => MusicAiParameterProfile.BuiltInProfiles[3],
            (AudioSettingsArea.Piano, "expressive") => MusicAiParameterProfile.BuiltInProfiles[2],
            (AudioSettingsArea.Piano, "clean") => defaults with
            {
                Piano = defaults.Piano with { OnsetThreshold = 0.42, FrameThreshold = 0.15, MinimumNoteDurationMs = 55 }
            },
            (AudioSettingsArea.Rhythm, "steady") => defaults with
            {
                BeatThis = new BeatThisParameters(Dbn: true),
                Tempo = defaults.Tempo with { Penalty = 0.008, MinimumSegmentIntervals = 8 }
            },
            (AudioSettingsArea.Rhythm, "rubato") => MusicAiParameterProfile.BuiltInProfiles[2],
            (AudioSettingsArea.Structure, "detail") => defaults with { Structure = new StructureParameters(12, 3, 10) },
            (AudioSettingsArea.Structure, "sections") => defaults with { Structure = new StructureParameters(36, 5, 32) },
            (AudioSettingsArea.Demucs, "fast") => defaults with { Demucs = new DemucsParameters(0) },
            (AudioSettingsArea.Demucs, "detail") => defaults with { Demucs = new DemucsParameters(2, 0.35) },
            (AudioSettingsArea.Demucs, "cpu") => defaults with { Demucs = new DemucsParameters(0, 0.25, 5) },
            _ => throw new ArgumentException("Perfil de uso desconhecido.", nameof(preset))
        };
        LoadFrom(profile, area);
    }

    public MusicAiParameterProfile BuildValidatedProfile(string name, AudioSettingsArea areas = AudioSettingsArea.All)
    {
        var cleanName = string.IsNullOrWhiteSpace(name) ? "Personalizado" : name.Trim();
        var defaults = MusicAiParameterProfile.Default;
        var profile = new MusicAiParameterProfile(
            cleanName,
            areas.HasFlag(AudioSettingsArea.Pitch) ? new PitchFilterParameters(
                EnableHighpass,
                ReadDouble(HighpassCutoffHz, "Corte passa-altas (Hz)"),
                ReadInt(HighpassOrder, "Ordem Butterworth"),
                ReadDouble(MinPitchHz, "F0 Mínima (Hz)"),
                ReadDouble(MaxPitchHz, "F0 Máxima (Hz)"),
                ReadDouble(SwiftF0Confidence, "Confiança SwiftF0"),
                ReadDouble(PestoConfidence, "Confiança PESTO"),
                ReadDouble(PestoStepSizeMs, "Passo PESTO (ms)")) : defaults.Pitch,
            areas.HasFlag(AudioSettingsArea.Harmony) ? new HarmonyParameters(
                ReadDouble(MinChordDurationSeconds, "Duração mínima acorde (s)"),
                MergeConsecutiveChords,
                ReadDouble(MinKeyConfidence, "Confiança mínima tonalidade"),
                string.IsNullOrWhiteSpace(ChordinoOutput) ? "simplechord" : ChordinoOutput.Trim(),
                string.IsNullOrWhiteSpace(BtcVocabulary) ? "auto" : BtcVocabulary.Trim(),
                ReadDouble(BtcEndToleranceFrames, "Tolerância final BTC")) : defaults.Harmony,
            areas.HasFlag(AudioSettingsArea.BasicPitch) ? new BasicPitchParameters(
                ReadDouble(BpOnsetThreshold, "Basic Pitch onset_threshold"),
                ReadDouble(BpFrameThreshold, "Basic Pitch frame_threshold"),
                ReadDouble(BpMinNoteLengthMs, "Basic Pitch min_note_length"),
                BpMelodiaTrick,
                ReadDouble(BpMinFreqHz, "Basic Pitch Freq. mínima"),
                ReadDouble(BpMaxFreqHz, "Basic Pitch Freq. máxima"),
                BpMultiplePitchBends) : defaults.BasicPitch,
            areas.HasFlag(AudioSettingsArea.Piano) ? new PianoParameters(
                ReadDouble(PianoOnsetThreshold, "Piano onset_threshold"),
                ReadDouble(PianoOffsetThreshold, "Piano offset_threshold"),
                ReadDouble(PianoFrameThreshold, "Piano frame_threshold"),
                ReadDouble(PianoPedalOffsetThreshold, "Piano pedal_offset_threshold"),
                ReadDouble(PianoMinNoteMs, "Piano duração mínima (ms)"),
                ReadOptionalInt(PianoCpuThreads, "Piano threads CPU")) : defaults.Piano,
            areas.HasFlag(AudioSettingsArea.Rhythm) ? new BeatThisParameters(BeatThisDbn) : defaults.BeatThis,
            areas.HasFlag(AudioSettingsArea.Rhythm) ? new OnsetParameters(
                ReadDouble(OnsetHighpassHz, "Onsets passa-altas (Hz)"),
                ReadDouble(OnsetProminenceRatio, "Onsets proeminência"),
                ReadDouble(OnsetMinDistanceMs, "Onsets distância mínima (ms)")) : defaults.Onsets,
            areas.HasFlag(AudioSettingsArea.Rhythm) ? new TempoSegmentParameters(
                ReadDouble(TempoPenalty, "Ruptures penalidade"),
                ReadInt(TempoMinIntervals, "Ruptures mínimo batidas"),
                ReadOptionalInt(FixedPulsesPerBar, "Pulsos fixos por compasso")) : defaults.Tempo,
            areas.HasFlag(AudioSettingsArea.Structure) ? new StructureParameters(
                ReadInt(StructureGaussianKernel, "MSAF M_gaussian"),
                ReadInt(StructureMedianFilter, "MSAF m_median"),
                ReadInt(StructurePeakDistance, "MSAF L_peaks")) : defaults.Structure,
            areas.HasFlag(AudioSettingsArea.Demucs) ? new DemucsParameters(
                ReadInt(DemucsShifts, "Demucs shifts"),
                ReadDouble(DemucsOverlap, "Demucs overlap"),
                ReadOptionalInt(DemucsSegmentSeconds, "Demucs segment")) : defaults.Demucs);

        return profile.Validate();
    }

    private static double ReadDouble(string text, string label)
    {
        var raw = (text ?? "").Trim();
        if (raw.Contains('.') && raw.Contains(','))
        {
            raw = raw.LastIndexOf(',') > raw.LastIndexOf('.')
                ? raw.Replace(".", "").Replace(',', '.')
                : raw.Replace(",", "");
        }
        else
        {
            raw = raw.Replace(',', '.');
        }
        if (!double.TryParse(raw, NumberStyles.Float, Invariant, out var value) || !double.IsFinite(value))
            throw new FormatException($"Parâmetro '{label}' inválido.");
        return value;
    }

    private static int ReadInt(string text, string label)
    {
        if (!int.TryParse((text ?? "").Trim(), NumberStyles.Integer, Invariant, out var value))
            throw new FormatException($"Parâmetro '{label}' deve ser um número inteiro.");
        return value;
    }

    private static int? ReadOptionalInt(string text, string label)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        return ReadInt(text, label);
    }

    private void SetField<T>(ref T field, T value, string propertyName)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

