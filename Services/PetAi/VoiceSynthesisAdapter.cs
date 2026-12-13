using System.IO;

namespace MaestriniDev.Services.PetAi;

internal sealed record VoiceSynthesisRequest(PetVoiceEngine Engine, string VoiceId, string Text,
    bool WslGpuCodec = false, FishVulkanProfile VulkanProfile = FishVulkanProfile.MaximumVulkan);

internal interface IVoiceSynthesisAdapter
{
    Task<VoiceSynthesisResult> SynthesizeAsync(VoiceSynthesisRequest request, CancellationToken cancellationToken);
}

internal abstract record VoiceSynthesisResult(PetVoiceEngine Engine, string VoiceId, string EffectivePrompt)
{
    // The caller takes ownership of the stream and stops playback through its audio player.
    internal sealed record PcmWave(PetVoiceEngine Engine, string VoiceId, string EffectivePrompt, Stream Audio)
        : VoiceSynthesisResult(Engine, VoiceId, EffectivePrompt);

    // A published file remains available after the caller closes the audio player.
    internal sealed record SavedAudio(PetVoiceEngine Engine, string VoiceId, string EffectivePrompt, string Path)
        : VoiceSynthesisResult(Engine, VoiceId, EffectivePrompt);

    // The engine owns playback. The callback completes once playback ends or cancellation stops it.
    internal sealed record NativeSpeech(PetVoiceEngine Engine, string VoiceId, string EffectivePrompt,
        Func<CancellationToken, Task> PlayAsync) : VoiceSynthesisResult(Engine, VoiceId, EffectivePrompt);
}
