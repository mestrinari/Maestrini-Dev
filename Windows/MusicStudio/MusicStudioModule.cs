using System;
using System.Collections.Generic;
using System.Linq;

namespace MaestriniDev.Windows.MusicStudio;

public enum MusicStudioModule
{
    SessionInput,
    Tuner,
    Harmony,
    Rhythm,
    Structure,
    Transcription,
    MusicXml,
    TutorRag,
    AiLab,
    Stems
}

public sealed record MusicStudioModuleDescriptor(
    MusicStudioModule Module,
    string WindowTitle,
    string ShortLabel,
    double DefaultWidth,
    double DefaultHeight,
    double MinWidth,
    double MinHeight,
    int? TabIndex);

public static class MusicStudioModules
{
    public static IReadOnlyList<MusicStudioModuleDescriptor> All { get; } =
    [
        new(MusicStudioModule.SessionInput, "IA Música · Entrada & Sessão", "Entrada & Áudio", 760, 270, 560, 220, null),
        new(MusicStudioModule.Tuner, "IA Música · Afinador (SwiftF0 + PESTO)", "Afinador (Ao Vivo)", 540, 440, 420, 340, 0),
        new(MusicStudioModule.Harmony, "IA Música · Acordes & Harmonia", "Acordes & Harmonia", 600, 480, 460, 360, 1),
        new(MusicStudioModule.Rhythm, "IA Música · Ritmo & Estudo", "Ritmo & Estudo", 780, 560, 560, 420, 2),
        new(MusicStudioModule.Structure, "IA Música · Estrutura (Seções)", "Estrutura (Seções)", 580, 460, 440, 340, 3),
        new(MusicStudioModule.Transcription, "IA Música · Transcrição & Partitura PDF", "Transcrição & PDF", 940, 620, 640, 440, 4),
        new(MusicStudioModule.MusicXml, "IA Música · MusicXML", "MusicXML", 660, 480, 460, 340, 5),
        new(MusicStudioModule.TutorRag, "IA Música · Tutor Panda & RAG", "Tutor Panda (Voz)", 800, 540, 580, 400, 6),
        new(MusicStudioModule.AiLab, "IA Música · Laboratório IA & Fusão", "Laboratório IA", 860, 540, 620, 400, 7),
        new(MusicStudioModule.Stems, "IA Música · Stems (Demucs)", "Stems (Demucs)", 800, 560, 580, 420, 8)
    ];

    private static readonly Dictionary<MusicStudioModule, MusicStudioModuleDescriptor> ByModule =
        All.ToDictionary(item => item.Module);

    private static readonly Dictionary<int, MusicStudioModule> ByTabIndex =
        All.Where(item => item.TabIndex.HasValue)
           .ToDictionary(item => item.TabIndex!.Value, item => item.Module);

    public static MusicStudioModuleDescriptor Get(MusicStudioModule module) => ByModule[module];

    public static bool TryFromTabIndex(int tabIndex, out MusicStudioModule module) =>
        ByTabIndex.TryGetValue(tabIndex, out module);
}

