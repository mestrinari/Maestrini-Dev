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
        CheckCubeWindowSixFacesAndMiniControls(check, wait);
        CheckStopAiFlowCancelsCurrentAndNextStages(check, wait);
    }

    private static void CheckCubeWindowSixFacesAndMiniControls(Action<bool, string> check, Action<Task> wait)
    {
        var cube = new PetVoiceCubeWindow
        {
            Left = -10000,
            Top = -10000,
            ShowActivated = false
        };
        try
        {
            var viewport = (System.Windows.Controls.Viewport3D)((System.Windows.Controls.Grid)cube.Content).Children[0];
            var cubeRoot = (System.Windows.Media.Media3D.ModelVisual3D)viewport.Children[1];
            var faces = cubeRoot.Children.OfType<System.Windows.Media.Media3D.Viewport2DVisual3D>().ToArray();

            check(faces.Length == 6, "PetVoiceCubeWindow creates 6 independent 3D faces without visual parent collisions");
            check(faces.All(f => f.Visual is System.Windows.Controls.Border),
                "Each PetVoiceCubeWindow face hosts its own Border visual");
        }
        finally
        {
            wait(cube.RequestCloseAsync());
        }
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

    private static void CheckStopAiFlowCancelsCurrentAndNextStages(Action<bool, string> check, Action<Task> wait)
    {
        var spoke = false;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tokenCanceled = false;
        var fakeSpeech = new FakeVoiceSynthesisAdapter(_ => spoke = true);
        var host = new PetVoiceWindow(
            async (_, token) =>
            {
                using var _reg = token.Register(() => tokenCanceled = true);
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
                return new PetReply("chat", "unreachable", "", []);
            },
            windowsSynthesis: fakeSpeech);
        try
        {
            host.StudioSelectAndSaveDefaultVoice(PetVoiceEngine.WindowsSpeech, null, null);
            var transcript = (TextBox)host.FindName("Transcript");
            var stopFlowButton = (Button)host.FindName("StopFlowButton");
            transcript.Text = "Teste de interrupção de fluxo.";

            var askTask = host.AskAsync(forceSpeak: true, suppressModals: true);
            wait(started.Task);

            check(host.StudioIsAiRunning && stopFlowButton.Visibility == Visibility.Visible,
                "StudioIsAiRunning is true and StopFlowButton is visible while AI is running");

            host.StudioStopAiFlow();
            wait(askTask);

            check(tokenCanceled && !spoke && !host.StudioIsAiRunning && stopFlowButton.Visibility == Visibility.Collapsed,
                "StudioStopAiFlow cancels the running AI stage, skips downstream TTS, and hides StopFlowButton");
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
