namespace MaestriniDev.Services.PetAi;

internal sealed class FishLocalSynthesisAdapter(WslFishS2Session wsl, FishVulkanSession vulkan) : IVoiceSynthesisAdapter
{
    public async Task<VoiceSynthesisResult> SynthesizeAsync(VoiceSynthesisRequest request, CancellationToken cancellationToken)
    {
        const string prefix = "fish/reference/";
        cancellationToken.ThrowIfCancellationRequested();
        if (!request.VoiceId.StartsWith(prefix, StringComparison.Ordinal))
            throw new ArgumentException("Selecione uma referência Fish local.");

        var voice = request.VoiceId[prefix.Length..];
        var prompt = request.Text.Trim();
        var (audio, effectivePrompt) = request.Engine switch
        {
            PetVoiceEngine.Fish15Wsl => await WslFishVoice.SynthesizeWithPromptAsync(prompt, voice, cancellationToken).ConfigureAwait(false),
            PetVoiceEngine.FishS2Wsl => (await wsl.SynthesizeAsync(prompt, voice, cancellationToken, request.WslGpuCodec).ConfigureAwait(false), prompt),
            PetVoiceEngine.FishS2Vulkan => (await vulkan.SynthesizeAsync(request.Text, voice, cancellationToken, request.VulkanProfile).ConfigureAwait(false), request.Text),
            _ => throw new ArgumentException("Selecione um motor Fish local.")
        };
        return new VoiceSynthesisResult.PcmWave(request.Engine, request.VoiceId, effectivePrompt, audio);
    }
}
