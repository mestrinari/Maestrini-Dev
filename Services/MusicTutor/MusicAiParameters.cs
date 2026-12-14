using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Services.MusicTutor;

public sealed record PitchFilterParameters(
    bool EnableHighpass = true,
    double HighpassCutoffHz = 55.0,
    int HighpassOrder = 4,
    double MinPitchHz = 40.0,
    double MaxPitchHz = 2000.0,
    double SwiftF0Confidence = 0.50,
    double PestoConfidence = 0.50,
    double PestoStepSizeMs = 10.0)
{
    [JsonIgnore]
    public bool IsDefault =>
        EnableHighpass
        && Math.Abs(HighpassCutoffHz - 55.0) < 1e-9
        && HighpassOrder == 4
        && Math.Abs(MinPitchHz - 40.0) < 1e-9
        && Math.Abs(MaxPitchHz - 2000.0) < 1e-9
        && Math.Abs(SwiftF0Confidence - 0.50) < 1e-9
        && Math.Abs(PestoConfidence - 0.50) < 1e-9
        && Math.Abs(PestoStepSizeMs - 10.0) < 1e-9;

    public PitchFilterParameters Validate()
    {
        if (!double.IsFinite(HighpassCutoffHz) || HighpassCutoffHz is < 15.0 or > 300.0)
            throw new FormatException("Afinador: frequência de corte passa-altas deve estar entre 15 e 300 Hz.");
        if (HighpassOrder is < 1 or > 8)
            throw new FormatException("Afinador: ordem Butterworth deve estar entre 1 e 8.");
        if (!double.IsFinite(MinPitchHz) || MinPitchHz is < 20.0 or > 500.0)
            throw new FormatException("Afinador: frequência mínima F0 deve estar entre 20 e 500 Hz.");
        if (!double.IsFinite(MaxPitchHz) || MaxPitchHz <= MinPitchHz || MaxPitchHz > 5000.0)
            throw new FormatException("Afinador: frequência máxima F0 deve ser maior que a mínima e até 5000 Hz.");
        if (!double.IsFinite(SwiftF0Confidence) || SwiftF0Confidence is < 0.01 or > 0.99)
            throw new FormatException("SwiftF0: confiança mínima deve estar entre 0,01 e 0,99.");
        if (!double.IsFinite(PestoConfidence) || PestoConfidence is < 0.01 or > 0.99)
            throw new FormatException("PESTO: confiança mínima deve estar entre 0,01 e 0,99.");
        if (!double.IsFinite(PestoStepSizeMs) || PestoStepSizeMs is < 5.0 or > 100.0)
            throw new FormatException("PESTO: passo de predição (step_size) deve estar entre 5 e 100 ms.");
        return this;
    }
}

public sealed record HarmonyParameters(
    double MinChordDurationSeconds = 0.25,
    bool MergeConsecutiveChords = true,
    double MinKeyConfidence = 0.50,
    string ChordinoOutput = "simplechord",
    string BtcVocabulary = "auto",
    double BtcEndToleranceFrames = 1.0)
{
    [JsonIgnore]
    public bool IsDefault =>
        Math.Abs(MinChordDurationSeconds - 0.25) < 1e-9
        && MergeConsecutiveChords
        && Math.Abs(MinKeyConfidence - 0.50) < 1e-9
        && ChordinoOutput == "simplechord"
        && BtcVocabulary == "auto"
        && Math.Abs(BtcEndToleranceFrames - 1.0) < 1e-9;

    public HarmonyParameters Validate()
    {
        if (!double.IsFinite(MinChordDurationSeconds) || MinChordDurationSeconds is < 0.05 or > 3.0)
            throw new FormatException("Harmonia: duração mínima do acorde deve estar entre 0,05 e 3,0 s.");
        if (!double.IsFinite(MinKeyConfidence) || MinKeyConfidence is < 0.10 or > 0.95)
            throw new FormatException("Harmonia: confiança mínima de tonalidade deve estar entre 0,10 e 0,95.");
        if (ChordinoOutput is not ("simplechord" or "chordnotes"))
            throw new FormatException("Chordino: saída Vamp deve ser 'simplechord' ou 'chordnotes'.");
        if (BtcVocabulary is not ("auto" or "170" or "25"))
            throw new FormatException("BTC: vocabulário deve ser 'auto', '170' ou '25'.");
        if (!double.IsFinite(BtcEndToleranceFrames) || BtcEndToleranceFrames is < 0.0 or > 10.0)
            throw new FormatException("BTC: tolerância final em frames deve estar entre 0 e 10.");
        return this;
    }
}

public sealed record BasicPitchParameters(
    double OnsetThreshold = 0.65,
    double FrameThreshold = 0.35,
    double MinimumNoteLengthMs = 80.0,
    bool MelodiaTrick = false,
    double MinimumFrequencyHz = 27.5,
    double MaximumFrequencyHz = 4186.01,
    bool MultiplePitchBends = false)
{
    [JsonIgnore]
    public bool IsDefault =>
        Math.Abs(OnsetThreshold - 0.65) < 1e-9
        && Math.Abs(FrameThreshold - 0.35) < 1e-9
        && Math.Abs(MinimumNoteLengthMs - 80.0) < 1e-9
        && !MelodiaTrick
        && Math.Abs(MinimumFrequencyHz - 27.5) < 1e-9
        && Math.Abs(MaximumFrequencyHz - 4186.01) < 1e-9
        && !MultiplePitchBends;

    public BasicPitchParameters Validate()
    {
        if (!double.IsFinite(OnsetThreshold) || OnsetThreshold is < 0.05 or > 0.95)
            throw new FormatException("Basic Pitch: onset_threshold deve estar entre 0,05 e 0,95.");
        if (!double.IsFinite(FrameThreshold) || FrameThreshold is < 0.05 or > 0.95)
            throw new FormatException("Basic Pitch: frame_threshold deve estar entre 0,05 e 0,95.");
        if (!double.IsFinite(MinimumNoteLengthMs) || MinimumNoteLengthMs is < 10.0 or > 500.0)
            throw new FormatException("Basic Pitch: duração mínima de nota deve estar entre 10 e 500 ms.");
        if (!double.IsFinite(MinimumFrequencyHz) || MinimumFrequencyHz is < 20.0 or > 1000.0)
            throw new FormatException("Basic Pitch: frequência mínima deve estar entre 20 e 1000 Hz.");
        if (!double.IsFinite(MaximumFrequencyHz) || MaximumFrequencyHz <= MinimumFrequencyHz || MaximumFrequencyHz > 5000.0)
            throw new FormatException("Basic Pitch: frequência máxima deve ser maior que a mínima e até 5000 Hz.");
        return this;
    }
}

public sealed record PianoParameters(
    double OnsetThreshold = 0.30,
    double OffsetThreshold = 0.30,
    double FrameThreshold = 0.10,
    double PedalOffsetThreshold = 0.20,
    double MinimumNoteDurationMs = 0.0,
    int? CpuThreads = null)
{
    [JsonIgnore]
    public bool IsDefault =>
        Math.Abs(OnsetThreshold - 0.30) < 1e-9
        && Math.Abs(OffsetThreshold - 0.30) < 1e-9
        && Math.Abs(FrameThreshold - 0.10) < 1e-9
        && Math.Abs(PedalOffsetThreshold - 0.20) < 1e-9
        && Math.Abs(MinimumNoteDurationMs - 0.0) < 1e-9
        && CpuThreads is null;

    public PianoParameters Validate()
    {
        if (!double.IsFinite(OnsetThreshold) || OnsetThreshold is < 0.02 or > 0.95)
            throw new FormatException("Piano: onset_threshold deve estar entre 0,02 e 0,95.");
        if (!double.IsFinite(OffsetThreshold) || OffsetThreshold is < 0.02 or > 0.95)
            throw new FormatException("Piano: offset_threshold deve estar entre 0,02 e 0,95.");
        if (!double.IsFinite(FrameThreshold) || FrameThreshold is < 0.02 or > 0.80)
            throw new FormatException("Piano: frame_threshold deve estar entre 0,02 e 0,80.");
        if (!double.IsFinite(PedalOffsetThreshold) || PedalOffsetThreshold is < 0.02 or > 0.80)
            throw new FormatException("Piano: pedal_offset_threshold deve estar entre 0,02 e 0,80.");
        if (!double.IsFinite(MinimumNoteDurationMs) || MinimumNoteDurationMs is < 0.0 or > 300.0)
            throw new FormatException("Piano: duração mínima de nota deve estar entre 0 e 300 ms.");
        if (CpuThreads is int threads && (threads < 1 || threads > 64))
            throw new FormatException("Piano: threads de CPU deve estar entre 1 e 64 ou vazio.");
        return this;
    }

    internal string ToCanonicalJson() => JsonSerializer.Serialize(new
    {
        onset_threshold = Math.Round(OnsetThreshold, 4),
        offset_threshold = Math.Round(OffsetThreshold, 4),
        frame_threshold = Math.Round(FrameThreshold, 4),
        pedal_offset_threshold = Math.Round(PedalOffsetThreshold, 4),
        min_note_ms = Math.Round(MinimumNoteDurationMs, 2),
        cpu_threads = CpuThreads
    });
}

public sealed record DemucsParameters(
    int Shifts = 1,
    double Overlap = 0.25,
    int? SegmentSeconds = null)
{
    [JsonIgnore]
    public bool IsDefault =>
        Shifts == 1
        && Math.Abs(Overlap - 0.25) < 1e-9
        && SegmentSeconds is null;

    public DemucsParameters Validate()
    {
        if (Shifts is < 0 or > 6)
            throw new FormatException("Demucs: shifts deve estar entre 0 e 6.");
        if (!double.IsFinite(Overlap) || Overlap is < 0.05 or > 0.60)
            throw new FormatException("Demucs: overlap deve estar entre 0,05 e 0,60.");
        if (SegmentSeconds is int seg && (seg < 5 || seg > 7))
            throw new FormatException("Demucs: segment deve estar entre 5 e 7 segundos ou vazio.");
        return this;
    }

    internal string ToCanonicalJson() => JsonSerializer.Serialize(new
    {
        shifts = Shifts,
        overlap = Math.Round(Overlap, 4),
        segment = SegmentSeconds
    });
}

public sealed record AiParameterInfo(
    string Engine,
    string Parameter,
    string DefaultValue,
    string Range,
    string Description);

public sealed record MusicAiParameterProfile(
    string Name,
    PitchFilterParameters Pitch,
    HarmonyParameters Harmony,
    BasicPitchParameters BasicPitch,
    PianoParameters Piano,
    BeatThisParameters BeatThis,
    OnsetParameters Onsets,
    TempoSegmentParameters Tempo,
    StructureParameters Structure,
    DemucsParameters Demucs)
{
    public static MusicAiParameterProfile Default { get; } = new(
        "Padrão Equilibrado",
        new PitchFilterParameters(),
        new HarmonyParameters(),
        new BasicPitchParameters(),
        new PianoParameters(),
        new BeatThisParameters(),
        new OnsetParameters(),
        new TempoSegmentParameters(),
        new StructureParameters(),
        new DemucsParameters());

    public static IReadOnlyList<MusicAiParameterProfile> BuiltInProfiles { get; } =
    [
        Default,
        Default with
        {
            Name = "Violão Dedilhado Sensível",
            BasicPitch = new BasicPitchParameters(
                OnsetThreshold: 0.45,
                FrameThreshold: 0.28,
                MinimumNoteLengthMs: 60.0,
                MelodiaTrick: true,
                MinimumFrequencyHz: 75.0,
                MaximumFrequencyHz: 1400.0),
            Harmony = new HarmonyParameters(MinChordDurationSeconds: 0.20, MinKeyConfidence: 0.45)
        },
        Default with
        {
            Name = "Piano Clássico Expressivo (Rubato)",
            Piano = new PianoParameters(
                OnsetThreshold: 0.24,
                OffsetThreshold: 0.25,
                FrameThreshold: 0.08,
                PedalOffsetThreshold: 0.16,
                MinimumNoteDurationMs: 25.0),
            BeatThis = new BeatThisParameters(Dbn: false),
            Tempo = new TempoSegmentParameters(Penalty: 0.001, MinimumSegmentIntervals: 4)
        },
        Default with
        {
            Name = "Guitarra Rock / Palhetada Firme",
            Pitch = new PitchFilterParameters(HighpassCutoffHz: 75.0, SwiftF0Confidence: 0.58, PestoConfidence: 0.58),
            BasicPitch = new BasicPitchParameters(
                OnsetThreshold: 0.72,
                FrameThreshold: 0.40,
                MinimumNoteLengthMs: 90.0,
                MelodiaTrick: false,
                MinimumFrequencyHz: 75.0,
                MaximumFrequencyHz: 1800.0),
            BeatThis = new BeatThisParameters(Dbn: true)
        }
    ];

    public static IReadOnlyList<AiParameterInfo> Catalog { get; } =
    [
        new("Pré-filtro F0", "Ativar passa-altas", "Ligado", "Ligado / Desligado", "Atenua rumble grave e DC antes de SwiftF0/PESTO. Desligar ajuda baixos de 5 cordas (B0), mas aumenta ruído grave."),
        new("Pré-filtro F0", "Corte passa-altas (Hz)", "55 Hz", "15 – 300 Hz", "Aumentar limpa batidas no tampo/palco; diminuir preserva fundamentais graves."),
        new("Pré-filtro F0", "Ordem Butterworth", "4", "1 – 8", "Inclinação do filtro. Ordens maiores cortam mais abruptamente nas bordas."),
        new("Pós-filtro F0", "F0 Mínima / Máxima (Hz)", "40 / 2000 Hz", "20–500 / até 5000", "Faixa válida aceita. Reduzir o teto corta falsos harmônicos agudos."),
        new("SwiftF0", "Confiança mínima", "0,50", "0,01 – 0,99", "Aumentar descarta frames incertos na troca de cordas; diminuir capta sustentação suave."),
        new("PESTO", "Confiança mínima", "0,50", "0,01 – 0,99", "Limiar neural próprio do PESTO (escala distinta da do SwiftF0)."),
        new("PESTO", "Passo temporal (ms)", "10 ms", "5 – 100 ms", "Intervalo entre frames. Menor dá mais detalhe temporal, maior economiza CPU."),
        new("Harmonia", "Duração mínima acorde (s)", "0,25 s", "0,05 – 3,0 s", "Filtra flicker harmônico. Subir suaviza a cifra; baixar capta acordes de passagem."),
        new("Harmonia", "Unificar consecutivos", "Ligado", "Ligado / Desligado", "Mescla segmentos adjacentes idênticos (ex.: C + C -> C)."),
        new("Harmonia", "Confiança mín. tonalidade", "0,50", "0,10 – 0,95", "Exigência mínima para definir EstimatedKey e a armadura de clave."),
        new("Chordino", "Saída Vamp", "simplechord", "simplechord / chordnotes", "Seleciona a saída do sonic-annotator para reconhecer acordes."),
        new("BTC", "Vocabulário harmônico", "auto (170)", "auto / 170 / 25", "170 inclui sétimas, diminutos e suspensões; 25 restringe a tríades maiores/menores."),
        new("BTC", "Tolerância final (frames)", "1,0", "0 – 10", "Margem ao final do áudio para descartar previsões do bloco de padding."),
        new("Basic Pitch", "onset_threshold", "0,65", "0,05 – 0,95", "Evidência mínima de ataque. Subir remove notas fantasmas; baixar capta dedilhado suave."),
        new("Basic Pitch", "frame_threshold", "0,35", "0,05 – 0,95", "Ativação de sustentação. Subir encurta ressonâncias; baixar alonga duração."),
        new("Basic Pitch", "minimum_note_length (ms)", "80 ms", "10 – 500 ms", "Descarta notas menores que este tempo. Baixar recupera arpejos; subir limpa ruídos."),
        new("Basic Pitch", "melodia_trick", "Desligado", "Ligado / Desligado", "Recupera notas residuais sem ataque nítido. Útil em ligados, mas pode gerar notas espúrias."),
        new("Basic Pitch", "Faixa Hz (mín / máx)", "27,5 / 4186", "20 – 5000 Hz", "Limita alturas (ex.: 80–1400 Hz para violão evita falsos harmônicos agudos)."),
        new("Basic Pitch", "multiple_pitch_bends", "Desligado", "Ligado / Desligado", "Permite detectar múltiplos pitch bends simultâneos na transcrição."),
        new("Piano Note_pedal", "onset_threshold", "0,30", "0,02 – 0,95", "Sensibilidade ao ataque das teclas. Baixar capta pianissimo; subir reduz rearticulações."),
        new("Piano Note_pedal", "offset_threshold", "0,30", "0,02 – 0,95", "Evidência de soltura da tecla. Subir prolonga notas; baixar corta mais rápido."),
        new("Piano Note_pedal", "frame_threshold", "0,10", "0,02 – 0,80", "Sensibilidade à manutenção do som das cordas no piano."),
        new("Piano Note_pedal", "pedal_offset_threshold", "0,20", "0,02 – 0,80", "Sensibilidade à soltura do pedal CC64. Subir junta pedaladas; baixar separa melhor."),
        new("Piano Note_pedal", "Duração mínima nota (ms)", "0 ms", "0 – 300 ms", "Filtra micro-artefatos abaixo desse tempo antes da quantização."),
        new("Piano Note_pedal", "Threads CPU", "Auto", "1 – 64 / vazio", "Threads PyTorch usadas na inferência CPU."),
        new("Beat This!", "DBN (regularização)", "Desligado", "Ligado / Desligado", "Ativa Dynamic Bayesian Network para pulso estável; desligar acompanha melhor rubato."),
        new("Onsets", "Corte passa-altas (Hz)", "80 Hz", "20 – 500 Hz", "Isola transientes percussivos para distinguir subdivisão binária vs. ternária (6/8)."),
        new("Onsets", "Proeminência / Distância", "0,06 / 40ms", "0,005–0,5 / 10–250ms", "Sensibilidade a ataques suaves e intervalo mínimo entre picos consecutivos."),
        new("Ruptures", "Penalidade mudança (pen)", "0,002", "0,0001 – 0,2", "Controla quebras de andamento. Menor detecta rubatos leves; maior mantém seções largas."),
        new("Ruptures", "Mínimo batidas/seção", "4", "2 – 64", "Tamanho mínimo de intervalo para criar um novo bloco de tempo."),
        new("MSAF Foote", "Kernel / Mediana / Picos", "24 / 3 / 20", "4–96 / 1–15 / 4–96", "Largura de novidade estrutural (~4,5s), suavização e distância mínima entre seções."),
        new("Demucs", "shifts", "1", "0 – 6", "Deslocamentos aleatórios promediados na CPU. Mais shifts melhora separação, multiplicando o tempo."),
        new("Demucs", "overlap / segment (s)", "0,25 / Auto", "0,05–0,60 / 5–7s", "Sobreposição entre janelas (reduz cortes audíveis) e duração dos blocos.")
    ];

    [JsonIgnore]
    public bool IsDefault =>
        Pitch.IsDefault && Harmony.IsDefault && BasicPitch.IsDefault && Piano.IsDefault
        && BeatThis.IsDefault && Onsets.IsDefault && Tempo.IsDefault && Structure.IsDefault && Demucs.IsDefault;

    public MusicAiParameterProfile Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
            throw new FormatException("Informe um nome para o perfil de parâmetros IA.");
        Pitch.Validate();
        Harmony.Validate();
        BasicPitch.Validate();
        Piano.Validate();
        BeatThis.Validate();
        Onsets.Validate();
        Tempo.Validate();
        Structure.Validate();
        Demucs.Validate();
        return this;
    }

    public RhythmPipelineParameters ToRhythmParameters() => new(BeatThis, Onsets, Tempo);

    public MusicAnalysisOptions ToAnalysisOptions(MusicAnalysisMode mode) =>
        new(mode, Pitch: Pitch, Harmony: Harmony, BasicPitch: BasicPitch, Piano: Piano);

    public string SummaryText()
    {
        var parts = new List<string>();
        if (!Pitch.IsDefault)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"F0(hp={Pitch.EnableHighpass}:{Pitch.HighpassCutoffHz:0}Hz, swift={Pitch.SwiftF0Confidence:0.##}, pesto={Pitch.PestoConfidence:0.##})"));
        if (!Harmony.IsDefault)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"Harm(min={Harmony.MinChordDurationSeconds:0.##}s, btc={Harmony.BtcVocabulary})"));
        if (!BasicPitch.IsDefault)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"BP(onset={BasicPitch.OnsetThreshold:0.##}, frame={BasicPitch.FrameThreshold:0.##}, min={BasicPitch.MinimumNoteLengthMs:0}ms, melodia={BasicPitch.MelodiaTrick})"));
        if (!Piano.IsDefault)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"Piano(onset={Piano.OnsetThreshold:0.##}, offset={Piano.OffsetThreshold:0.##}, frame={Piano.FrameThreshold:0.##}, pedal={Piano.PedalOffsetThreshold:0.##})"));
        if (!BeatThis.IsDefault || !Onsets.IsDefault || !Tempo.IsDefault)
            parts.Add(ToRhythmParameters().SummaryText());
        if (!Structure.IsDefault)
            parts.Add($"MSAF(M={Structure.GaussianKernel}, m={Structure.MedianFilter}, L={Structure.PeakDistance})");
        if (!Demucs.IsDefault)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"Demucs(shifts={Demucs.Shifts}, overlap={Demucs.Overlap:0.##})"));
        return parts.Count == 0 ? "Parâmetros padrão em todos os motores" : string.Join(" · ", parts);
    }

    internal static string BuildMusicConfigJson(MusicAnalysisOptions options)
    {
        var pitch = options.Pitch ?? new PitchFilterParameters();
        var harmony = options.Harmony ?? new HarmonyParameters();
        var bp = options.BasicPitch ?? new BasicPitchParameters();
        return JsonSerializer.Serialize(new
        {
            enable_highpass = pitch.EnableHighpass,
            highpass_cutoff_hz = Math.Round(pitch.HighpassCutoffHz, 4),
            highpass_order = pitch.HighpassOrder,
            min_pitch_hz = Math.Round(pitch.MinPitchHz, 4),
            max_pitch_hz = Math.Round(pitch.MaxPitchHz, 4),
            swiftf0_confidence = Math.Round(pitch.SwiftF0Confidence, 4),
            pesto_confidence = Math.Round(pitch.PestoConfidence, 4),
            pesto_step_size_ms = Math.Round(pitch.PestoStepSizeMs, 4),
            merge_consecutive_chords = harmony.MergeConsecutiveChords,
            chordino_output = harmony.ChordinoOutput,
            btc_vocabulary = harmony.BtcVocabulary,
            btc_end_tolerance_frames = Math.Round(harmony.BtcEndToleranceFrames, 4),
            basic_pitch_onset = Math.Round(bp.OnsetThreshold, 4),
            basic_pitch_frame = Math.Round(bp.FrameThreshold, 4),
            basic_pitch_min_note_ms = Math.Round(bp.MinimumNoteLengthMs, 4),
            basic_pitch_melodia_trick = bp.MelodiaTrick,
            basic_pitch_min_freq = Math.Round(bp.MinimumFrequencyHz, 4),
            basic_pitch_max_freq = Math.Round(bp.MaximumFrequencyHz, 4),
            basic_pitch_multiple_pitch_bends = bp.MultiplePitchBends
        });
    }
}

internal sealed class MusicAiProfileStore(string rootDirectory)
{
    private readonly string _filePath = Path.Combine(Path.GetFullPath(rootDirectory), "AiProfiles.json");

    public IReadOnlyList<MusicAiParameterProfile> LoadAll()
    {
        var list = MusicAiParameterProfile.BuiltInProfiles.ToList();
        if (!File.Exists(_filePath))
            return list;

        try
        {
            var custom = JsonSerializer.Deserialize<MusicAiParameterProfile[]>(File.ReadAllText(_filePath, Encoding.UTF8));
            if (custom is null)
                return list;
            foreach (var profile in custom)
            {
                if (profile is null || string.IsNullOrWhiteSpace(profile.Name))
                    continue;
                try
                {
                    var normalized = NormalizeLoadedProfile(profile);
                    normalized.Validate();
                    var existing = list.FindIndex(item => string.Equals(item.Name, normalized.Name, StringComparison.OrdinalIgnoreCase));
                    if (existing >= 0)
                        list[existing] = normalized;
                    else
                        list.Add(normalized);
                }
                catch (Exception ex) when (ex is FormatException or NullReferenceException or ArgumentException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
        }
        return list;
    }

    private static MusicAiParameterProfile NormalizeLoadedProfile(MusicAiParameterProfile profile) => profile with
    {
        Pitch = profile.Pitch ?? new(),
        Harmony = profile.Harmony ?? new(),
        BasicPitch = profile.BasicPitch ?? new(),
        Piano = profile.Piano ?? new(),
        BeatThis = profile.BeatThis ?? new(),
        Onsets = profile.Onsets ?? new(),
        Tempo = profile.Tempo ?? new(),
        Structure = profile.Structure ?? new(),
        Demucs = profile.Demucs ?? new()
    };

    public void SaveCustom(MusicAiParameterProfile profile)
    {
        profile.Validate();
        var builtInNames = MusicAiParameterProfile.BuiltInProfiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (builtInNames.Contains(profile.Name.Trim()))
            throw new InvalidOperationException($"O perfil '{profile.Name}' é um perfil padrão e não pode ser sobrescrito. Escolha outro nome.");
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        var existing = LoadAll().Where(p => !builtInNames.Contains(p.Name) && !string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        existing.Add(profile);
        var temp = _filePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(existing, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        File.Move(temp, _filePath, overwrite: true);
    }
}

