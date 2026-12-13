using System.Runtime.InteropServices;

namespace MaestriniDev.Services.PetAi;

internal sealed class WindowsVoiceSynthesisAdapter : IVoiceSynthesisAdapter
{
    internal const string DefaultVoiceId = "windows/default-pt-BR";
    private const int AsyncPurgePlainText = 1 | 2 | 16;

    public Task<VoiceSynthesisResult> SynthesizeAsync(VoiceSynthesisRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Engine != PetVoiceEngine.WindowsSpeech || request.VoiceId != DefaultVoiceId)
            throw new ArgumentException("Selecione uma voz do Windows.");
        PetSpeechText.Validate(request.Text);
        return Task.FromResult<VoiceSynthesisResult>(new VoiceSynthesisResult.NativeSpeech(
            request.Engine, request.VoiceId, request.Text, token => PlayAsync(request.Text, token)));
    }

    // SAPI lives on the dispatcher that calls PlayAsync, including cancellation and release.
    private static async Task PlayAsync(string text, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var type = Type.GetTypeFromProgID("SAPI.SpVoice")
            ?? throw new InvalidOperationException("A síntese de voz do Windows está indisponível.");
        dynamic voice = Activator.CreateInstance(type)
            ?? throw new InvalidOperationException("Não foi possível iniciar a síntese de voz.");
        try
        {
            dynamic voices = voice.GetVoices("Language=416", "");
            try
            {
                if (voices.Count == 0)
                    throw new InvalidOperationException("Nenhuma voz de desktop em português do Brasil foi encontrada.");
                object selected = voices.Item(0);
                try { voice.Voice = selected; }
                finally { Marshal.ReleaseComObject(selected); }
                voice.Speak(text, AsyncPurgePlainText);
            }
            finally { Marshal.ReleaseComObject(voices); }

            while (!((bool)voice.WaitUntilDone(0)))
                await Task.Delay(40, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            voice.Speak("", AsyncPurgePlainText);
            throw;
        }
        finally { Marshal.ReleaseComObject(voice); }
    }
}
