using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.PetAi;
using MaestriniDev.Windows;
using MaestriniDev.Windows.VoiceStudio;

internal static class PetVoiceStudioChecks
{
    internal static void Run(Action<bool, string> check, Action<Task> wait)
    {
        var workspace = new PetVoiceStudioWorkspace();
        try
        {
            check(workspace.Host.IsDetachedStudioHost,
                "PetVoiceStudioWorkspace creates a detached PetVoiceWindow host");

            PetVoiceStudioModule[] order =
            [
                PetVoiceStudioModule.AudioCapture,
                PetVoiceStudioModule.Transcript,
                PetVoiceStudioModule.VoiceControls,
                PetVoiceStudioModule.PetReply,
                PetVoiceStudioModule.LiveDraft,
                PetVoiceStudioModule.HardwareMonitor,
                PetVoiceStudioModule.PipelineXray
            ];

            var detached = new Dictionary<PetVoiceStudioModule, FrameworkElement>();
            foreach (var module in order)
                detached[module] = workspace.Host.DetachModuleContent(module);

            check(detached.Count == 7,
                "PetVoiceStudioWorkspace detaches all 7 voice studio modules in order-independent fashion");

            var transcriptScope = NameScope.GetNameScope(detached[PetVoiceStudioModule.Transcript]);
            var liveDraftScope = NameScope.GetNameScope(detached[PetVoiceStudioModule.LiveDraft]);
            var transcriptBox = transcriptScope?.FindName("Transcript") as TextBox;
            var liveDraftBox = liveDraftScope?.FindName("LiveDraftBox") as TextBox;

            check(transcriptBox is not null && liveDraftBox is not null,
                "Detached voice studio panels preserve local NameScope for controls");

            workspace.Host.StudioStartTicket();
            workspace.Host.StudioAssembleDraft();
            check(!string.IsNullOrWhiteSpace(liveDraftBox?.Text),
                "Detached LiveDraft actions update LiveDraftBox on the shared host");
        }
        finally
        {
            wait(workspace.ShutdownAsync());
        }

        CheckDefaultVoicePersistence(check);
        CheckHandsFreeAskWithoutModals(check, wait);
    }

    private static void CheckDefaultVoicePersistence(Action<bool, string> check)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"panda-voice-cfg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "config.json");
            var config = new PetAiPipelineConfig
            {
                DefaultVoice = new DefaultVoiceConfig
                {
                    Engine = "PiperWsl",
                    Region = "Brasil",
                    VoiceId = "pt_BR-faber-medium"
                }
            };
            PetAiPipelineConfigStore.Save(config, path);
            var loaded = PetAiPipelineConfigStore.Load(path);
            check(loaded.DefaultVoice.Engine == "PiperWsl"
                && loaded.DefaultVoice.Region == "Brasil"
                && loaded.DefaultVoice.VoiceId == "pt_BR-faber-medium",
                "DefaultVoiceConfig round-trips cleanly through PetAiPipelineConfigStore");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void CheckHandsFreeAskWithoutModals(Action<bool, string> check, Action<Task> wait)
    {
        var spokeText = string.Empty;
        var fakeSpeech = new FakeVoiceSynthesisAdapter(text => spokeText = text);
        var host = new PetVoiceWindow(
            (_, _) => Task.FromResult(new PetReply("create_task", "Tarefa preparada sem modal.", "Revisar voz", ["Passo 1"])),
            windowsSynthesis: fakeSpeech);
        try
        {
            host.StudioSelectAndSaveDefaultVoice(PetVoiceEngine.WindowsSpeech, null, null);
            var transcript = (TextBox)host.FindName("Transcript");
            var reply = (TextBox)host.FindName("Reply");
            transcript.Text = "Crie uma tarefa para revisar o modulo de voz.";
            wait(host.AskAsync(forceSpeak: true, suppressModals: true));

            check(reply.Text == "Tarefa preparada sem modal." && spokeText == "Tarefa preparada sem modal.",
                "Hands-free AskAsync replies and speaks without opening any confirmation modal");
        }
        finally
        {
            wait(host.ShutdownDetachedHostAsync());
        }
    }

    private sealed class FakeVoiceSynthesisAdapter(Action<string> onSpeak) : IVoiceSynthesisAdapter
    {
        public Task<VoiceSynthesisResult> SynthesizeAsync(VoiceSynthesisRequest request, CancellationToken cancellationToken)
        {
            VoiceSynthesisResult result = new VoiceSynthesisResult.NativeSpeech(
                PetVoiceEngine.WindowsSpeech,
                "fake",
                request.Text,
                _ =>
                {
                    onSpeak(request.Text);
                    return Task.CompletedTask;
                });
            return Task.FromResult(result);
        }
    }
}
