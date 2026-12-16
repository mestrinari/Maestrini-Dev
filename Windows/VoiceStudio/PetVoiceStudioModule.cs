using System.Collections.Generic;
using System.Linq;

namespace MaestriniDev.Windows.VoiceStudio;

public enum PetVoiceStudioModule
{
    AudioCapture,
    Transcript,
    VoiceControls,
    PetReply,
    LiveDraft,
    HardwareMonitor,
    PipelineXray
}

public sealed record PetVoiceStudioModuleDescriptor(
    PetVoiceStudioModule Module,
    string WindowTitle,
    string ShortLabel,
    double DefaultWidth,
    double DefaultHeight,
    double MinWidth,
    double MinHeight);

public static class PetVoiceStudioModules
{
    public static IReadOnlyList<PetVoiceStudioModuleDescriptor> All { get; } =
    [
        new(PetVoiceStudioModule.AudioCapture, "IA Voz · Áudio & Transcrição (STT)", "Áudio & STT", 680, 320, 500, 250),
        new(PetVoiceStudioModule.Transcript, "IA Voz · Transcrição Editável", "Transcrição", 560, 380, 380, 240),
        new(PetVoiceStudioModule.VoiceControls, "IA Voz · Motor de Voz & Síntese (TTS)", "Voz & Síntese", 700, 340, 520, 260),
        new(PetVoiceStudioModule.PetReply, "IA Voz · Resposta do Pet", "Resposta do Pet", 560, 380, 380, 240),
        new(PetVoiceStudioModule.LiveDraft, "IA Voz · Campo Vivo (Chamado / Tarefa / Texto)", "Campo Vivo", 540, 620, 420, 420),
        new(PetVoiceStudioModule.HardwareMonitor, "IA Voz · Monitor de IA & Hardware", "Monitor IA / GPU", 560, 520, 440, 360),
        new(PetVoiceStudioModule.PipelineXray, "IA Voz · Raio-X do Pipeline", "Raio-X Pipeline", 560, 380, 400, 240)
    ];

    private static readonly Dictionary<PetVoiceStudioModule, PetVoiceStudioModuleDescriptor> ByModule =
        All.ToDictionary(item => item.Module);

    public static PetVoiceStudioModuleDescriptor Get(PetVoiceStudioModule module) => ByModule[module];
}

