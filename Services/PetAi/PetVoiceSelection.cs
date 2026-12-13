namespace MaestriniDev.Services.PetAi;

public enum PetVoiceEngine
{
    WindowsSpeech, PiperWsl, FishApi, Fish15Wsl, FishS2Wsl, FishS2Vulkan
}

internal sealed record PetLocalVoice(string? Region, string ModelKey)
{
    public string Id => Region is null ? $"fish/reference/{ModelKey}" : $"piper/{Region}/{ModelKey}";
    public string DisplayName => ModelKey;
}
