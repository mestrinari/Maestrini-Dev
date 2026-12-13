namespace MaestriniDev.Services.PetAi;

internal sealed record PetLocalVoice(string? Region, string ModelKey)
{
    public string Id => Region is null ? $"fish/reference/{ModelKey}" : $"piper/{Region}/{ModelKey}";
    public string DisplayName => ModelKey;
}

internal enum PetVoiceSource { WindowsDefault, RegionalModel, RemoteReference, LocalReference }
internal enum PetVoicePlayback { Native, PcmWave, SavedFile }
internal enum PetVoiceHardware { None, WslCodec, VulkanProfile }
internal enum PetVoiceTags { PlainText, StripFishCues, FishCues }

internal sealed record PetVoiceDefinition(
    PetVoiceEngine Id, string Label, PetVoiceSource Source, PetVoicePlayback Playback,
    Func<FishAudioConfig, IVoiceSynthesisAdapter> OpenAdapter,
    PetVoiceHardware Hardware = PetVoiceHardware.None, PetVoiceTags Tags = PetVoiceTags.PlainText,
    string Description = "")
{
    internal bool UsesRegion => Source == PetVoiceSource.RegionalModel;
    internal bool UsesLocalReference => Source == PetVoiceSource.LocalReference;
    internal bool HasRemoteConfiguration => Source == PetVoiceSource.RemoteReference;
    internal bool ExportsLocalWave => UsesLocalReference && Playback == PetVoicePlayback.PcmWave;
    internal bool SelectsVoice => UsesRegion || UsesLocalReference;

    internal PetLocalVoice[] ListVoices(string? region) => Source switch
    {
        PetVoiceSource.RegionalModel when region is not null =>
            WslPiperVoice.ListModels(region).Select(model => new PetLocalVoice(region, model)).ToArray(),
        PetVoiceSource.LocalReference =>
            WslFishVoice.ListVoices().Select(name => new PetLocalVoice(null, name)).ToArray(),
        _ => []
    };

    internal string DisplayLabel(FishAudioConfig config) => !HasRemoteConfiguration ? Label
        : FishApiSynthesisAdapter.VoiceId(config) == FishAudioTtsService.DefaultReferenceId
            ? "Po Kung Fu Panda (Fish Audio API)" : "Fish Audio API (voz configurada)";

    internal string Availability(FishAudioConfig config, bool hasVoices)
    {
        if (HasRemoteConfiguration)
            return string.IsNullOrWhiteSpace(FishAudioTtsService.ResolveApiKey(config))
                ? "Fish Audio: informe a API Key em 'Configurar IAs' para sintetizar vozes."
                : $"Fish Audio ({(string.IsNullOrWhiteSpace(config.Model) ? FishAudioTtsService.DefaultModel : config.Model.Trim())}) • áudios em: {FishAudioTtsService.ResolveSaveDirectory(config)}";
        if (SelectsVoice && !hasVoices)
            return UsesRegion ? "Nenhuma voz Piper instalada para esta região." : "Nenhuma referência Fish Speech instalada.";
        return Tags switch
        {
            PetVoiceTags.FishCues => $"{Description} · aceita tags como [sad] e [happy]",
            PetVoiceTags.StripFishCues => $"{Description} · remove tags Fish conhecidas",
            _ => Description
        };
    }

    internal VoiceSynthesisRequest CreateRequest(string text, PetLocalVoice? voice, string? region, FishAudioConfig config,
        bool gpuCodec, FishVulkanProfile vulkanProfile)
    {
        var voiceId = Source switch
        {
            PetVoiceSource.WindowsDefault => WindowsVoiceSynthesisAdapter.DefaultVoiceId,
            PetVoiceSource.RemoteReference => FishApiSynthesisAdapter.VoiceId(config),
            PetVoiceSource.RegionalModel when region is not null && voice?.Region == region => voice.Id,
            PetVoiceSource.LocalReference when voice is { Region: null } => voice.Id,
            _ => throw new InvalidOperationException(Availability(config, hasVoices: false))
        };
        return new VoiceSynthesisRequest(Id, voiceId, text, Hardware == PetVoiceHardware.WslCodec && gpuCodec,
            Hardware == PetVoiceHardware.VulkanProfile ? vulkanProfile : FishVulkanHardware.Default);
    }
}

internal sealed class PetVoiceCatalog
{
    private readonly Dictionary<PetVoiceEngine, PetVoiceDefinition> _byId;
    internal IReadOnlyList<PetVoiceDefinition> Engines { get; }

    internal PetVoiceCatalog(IVoiceSynthesisAdapter windows, IVoiceSynthesisAdapter piper,
        IVoiceSynthesisAdapter localFish, Func<FishAudioConfig, IVoiceSynthesisAdapter> fishApi)
    {
        Engines =
        [
            new(PetVoiceEngine.WindowsSpeech, "Voz do Windows", PetVoiceSource.WindowsDefault, PetVoicePlayback.Native, _ => windows),
            new(PetVoiceEngine.PiperWsl, "Voz natural (WSL)", PetVoiceSource.RegionalModel, PetVoicePlayback.PcmWave, _ => piper),
            new(PetVoiceEngine.FishApi, "Fish Audio (API)", PetVoiceSource.RemoteReference, PetVoicePlayback.SavedFile, fishApi,
                Tags: PetVoiceTags.FishCues),
            new(PetVoiceEngine.Fish15Wsl, "Fish Speech 1.5 local (WSL)", PetVoiceSource.LocalReference, PetVoicePlayback.PcmWave, _ => localFish,
                Tags: PetVoiceTags.StripFishCues, Description: "Fish Speech 1.5 · geração local no WSL"),
            new(PetVoiceEngine.FishS2Wsl, "Fish S2 Pro local (WSL)", PetVoiceSource.LocalReference, PetVoicePlayback.PcmWave, _ => localFish,
                PetVoiceHardware.WslCodec, PetVoiceTags.FishCues, "Fish S2 Pro · geração local no WSL"),
            new(PetVoiceEngine.FishS2Vulkan, "Fish S2 Pro (GPU Vulkan)", PetVoiceSource.LocalReference, PetVoicePlayback.PcmWave, _ => localFish,
                PetVoiceHardware.VulkanProfile, PetVoiceTags.FishCues, "Fish S2 Pro Q4 · Vulkan + CPU")
        ];
        _byId = Engines.ToDictionary(engine => engine.Id);
    }

    internal PetVoiceDefinition? Find(PetVoiceEngine id) => _byId.GetValueOrDefault(id);
}
