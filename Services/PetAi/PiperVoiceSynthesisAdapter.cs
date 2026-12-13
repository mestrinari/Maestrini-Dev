namespace MaestriniDev.Services.PetAi;

internal sealed class PiperVoiceSynthesisAdapter : IVoiceSynthesisAdapter
{
    public async Task<VoiceSynthesisResult> SynthesizeAsync(VoiceSynthesisRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var voice = request.VoiceId.Split('/', 3);
        if (request.Engine != PetVoiceEngine.PiperWsl || voice is not ["piper", var region, var model] ||
            !WslPiperVoice.Regions.Contains(region) || string.IsNullOrWhiteSpace(model))
            throw new ArgumentException("Selecione uma região e uma voz Piper instalada.");

        var audio = await WslPiperVoice.SynthesizeAsync(request.Text, region, model, cancellationToken).ConfigureAwait(false);
        return new VoiceSynthesisResult.PcmWave(request.Engine, request.VoiceId, request.Text, audio);
    }
}
