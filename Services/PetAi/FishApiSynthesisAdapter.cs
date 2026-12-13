using System.Net.Http;

namespace MaestriniDev.Services.PetAi;

internal sealed class FishApiSynthesisAdapter(FishAudioConfig config, HttpClient? client = null) : IVoiceSynthesisAdapter
{
    internal static string VoiceId(FishAudioConfig config) =>
        string.IsNullOrWhiteSpace(config.ReferenceId) ? FishAudioTtsService.DefaultReferenceId : config.ReferenceId.Trim();

    public async Task<VoiceSynthesisResult> SynthesizeAsync(VoiceSynthesisRequest request, CancellationToken cancellationToken)
    {
        if (request.Engine != PetVoiceEngine.FishApi || request.VoiceId != VoiceId(config))
            throw new ArgumentException("A referência selecionada não corresponde à configuração da Fish Audio API.");
        var (path, prompt) = await FishAudioTtsService.SynthesizeOutputAsync(
            request.Text, config, null, cancellationToken, client).ConfigureAwait(false);
        return new VoiceSynthesisResult.SavedAudio(request.Engine, request.VoiceId, prompt, path);
    }
}
