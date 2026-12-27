using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.Wave;
using MaestriniDev.Models;
using MaestriniDev.Services;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.PetAi;
using MaestriniDev.Windows;
using MaestriniDev.Windows.TaskNotes;

internal static class Program
{
    private static int _checks;
    private static string _tempRoot = "";

    [STAThread]
    private static int Main(string[] args)
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "MaestriniDev_TaskNotesTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        try
        {
            if (args is ["--pet-capture-integration"])
            {
                if (AudioRecorderService.GetInputDevices().Count == 0)
                {
                    Console.WriteLine("SKIP: nenhum dispositivo de captura disponível nesta sessão.");
                    return 2;
                }
                Task.Run(async () =>
                {
                    using var input = new PetAudioInput(recordings: _tempRoot);
                    input.StartRecording(0);
                    await Task.Delay(700);
                    input.Import(await input.StopRecordingAsync());
                    using var prepared = PreparedWaveInput.PrepareForWhisper(input.SelectedPath!, default);
                    Check(prepared.Path == input.SelectedPath, "microfone gera WAV PCM mono de 16 kHz sem reconversão");
                }).GetAwaiter().GetResult();
                return 0;
            }
            if (args is ["--pet-asr-integration", var wav, var nextWav, var model])
            {
                TestPetAsrAsync(wav, nextWav, model).GetAwaiter().GetResult();
                return 0;
            }
            if (args is ["--pet-voice-checks"])
            {
                TestPetVoiceFlows();
                Console.WriteLine($"PASS: {_checks} checks completed successfully.");
                return 0;
            }
            if (args is ["--guitar-tutor-checks"])
            {
                TestApplicationExitWaitsForStemMixer(app);
                GuitarTutorWindowChecks.Run(Check, WaitForDispatcherTask);
                Console.WriteLine($"PASS: {_checks} checks completed successfully.");
                return 0;
            }
            if (args is ["--pet-speech-integration"] or ["--pet-speech-integration", "piper"])
            {
                WaitForDispatcherTask(app.Dispatcher.InvokeAsync(() => TestInstalledVoicesAsync(piperOnly: args.Length == 2)).Task.Unwrap(),
                    TimeSpan.FromMinutes(3));
                Console.WriteLine($"PASS: {_checks} checks completed successfully.");
                return 0;
            }
            if (args is ["--pet-speech-wsl"])
            {
                WaitForDispatcherTask(app.Dispatcher.InvokeAsync(TestWslFishVoicesAsync).Task.Unwrap(), TimeSpan.FromMinutes(10));
                return 0;
            }
            if (args is ["--pet-speech-windows"])
            {
                WaitForDispatcherTask(app.Dispatcher.InvokeAsync(async () =>
                {
                    var window = new PetVoiceWindow();
                    try
                    {
                        ((System.Windows.Controls.ComboBox)window.FindName("VoiceEngine")).SelectedValue = PetVoiceEngine.WindowsSpeech;
                        ((System.Windows.Controls.TextBox)window.FindName("Reply")).Text = "Olá, Panda.";
                        await ClickAndWaitForSpeechAsync(window, "SpeakButton");
                        Check(true, "Ouvir conclui a reprodução nativa do Windows");
                    }
                    finally { await window.RequestCloseAsync(); }
                }).Task.Unwrap());
                return 0;
            }
            TestApplicationExitHonorsCloseCancellation(app);
            TestApplicationExitOverIpc(app);
            TestApplicationExitWaitsForStemMixer(app);
            if (args is ["--exit-checks"])
            {
                Test9_CloseWindowDuringWrite();
                Console.WriteLine($"PASS: {_checks} checks completed successfully.");
                return 0;
            }
            Test1_CreateAndSaveNote();
            Test2_CloseAndReopenWithoutDataLoss();
            Test3_CheckAndUncheckItems();
            Test4_UndoAndRedoCheckmarks();
            Test5_UndoAndRedoDeletions();
            Test6_ReorderChecklistItems();
            Test7_ExplicitNoteCompletion();
            Test8_FullChecklistDoesNotAutoCompleteNote();
            Test9_CloseWindowDuringWrite();
            Test10_SimulateWriteFailure();
            Test11_RecoverPendingChanges();
            Test12_OpenSameNoteInMultipleWindows();
            Test13_PreventSilentOverwrite();
            Test14_RestorePositionAfterResolutionChange();
            Test15_OpenInvalidFilesWithoutDestroyingThem();
            Test16_ValidateFormatCompatibility();
            Test17_ComplementaryFeaturesAndEditorConversion();
            Test18_ImageIntegrationAndBidirectionalStepSync();
            Test19_CSharpLogToJsonAndObjectInitializers();
            Test20_TxtToMarkdownTechnicalReportAndFolding();
            Test21_DefaultRichPasteAcrossTextEditors();
            Test22_LinkedImageSaveFailuresCanBeRetried();
            Test23_ImageThumbnailsAreReusedAndRefreshed();
            Test24_ManualSaveRemainsResponsive();
            Test25_NoteManagerRefreshPublishesOnlyLatestScan();
            Test26_ReloadWindowPreservesNewEdits();
            Test27_MarkdownExportKeepsWindowResponsive();
            Test28_ClipboardHistoryIgnoresItsOwnPaste();
            Test29_ClipboardCaptureQueue();
            Test30_ClipboardPauseKeepsManualHistoryAvailable();
            Test31_ClipboardPackTransfersKeepHistoryAvailable();
            Test32_ClipboardPackEditingKeepsHistoryIntact();
            Test33_QuickClipboardRefreshesOnlyTheActiveSource();
            Test34_ClipboardHonorsWindowsPrivacyFormats();
            TestPetVoiceFlows();
            HttpFlowWindowChecks.Run(_tempRoot, Check);
            GuitarTutorWindowChecks.Run(Check, WaitForDispatcherTask);
            NotesEditorBaseline.Run(Check);
            NotesEditorBaseline.TestFormatSnapshot(Check, WaitForDispatcherTask);
            NotesEditorBaseline.TestCSharpTypography(Check);
            NotesEditorBaseline.TestMarkdownReading(Check, WaitForDispatcherTask);
            NotesEditorBaseline.TestJsonTypography(Check);
            NotesEditorBaseline.TestCssTypography(Check);
            NotesEditorBaseline.TestJavaScriptTypography(Check);
            NotesEditorBaseline.TestJsxTypography(Check);
            TypographyVisualChecks.Run(Check);
            TypographyVisualChecks.TestProfileOverlay(_tempRoot, Check, WaitForDispatcherTask);
            TypographyVisualChecks.TestLinkedProfiles(_tempRoot, Check, WaitForDispatcherTask);
            TypographyVisualChecks.TestDefaultCSharpProfile(_tempRoot, Check, WaitForDispatcherTask);

            Console.WriteLine($"PASS: {_checks} checks completed successfully.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            try { app.Shutdown(); } catch { }
            try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    private static void TestPetVoiceFlows()
    {
        WaitForDispatcherTask(Dispatcher.CurrentDispatcher.InvokeAsync(TestSpeechEntryPointsAsync).Task.Unwrap());
        WaitForDispatcherTask(Dispatcher.CurrentDispatcher.InvokeAsync(TestApiAndNativeSpeechAsync).Task.Unwrap());
        TestPetVoiceIds();
        Test35_PetVoiceHonorsCloseCancellation();
        Test36_PetVoiceUsesTranscriptSelection();
        Test37_PetVoiceReleasesPendingQuery();
        Test38_PetVoiceClosesDuringPendingQuery();
        Test39_PetVoiceRetriesOpeningSavedTask();
        TestPetProofreadingPreservesEdits();
    }

    private static async Task TestSpeechEntryPointsAsync()
    {
        const string piperEnv = "MAESTRINI_PIPER_MODELS_WINDOWS";
        var previous = Environment.GetEnvironmentVariable(piperEnv);
        var folder = Directory.CreateDirectory(Path.Combine(NewTestDir("speech-adapter"), "Brasil"));
        const string model = "pt_BR-panda-experimental";
        File.WriteAllBytes(Path.Combine(folder.FullName, model + ".onnx"), []);
        File.WriteAllText(Path.Combine(folder.FullName, model + ".onnx.json"), "{}");
        Environment.SetEnvironmentVariable(piperEnv, folder.Parent!.FullName);
        var adapter = new RecordingSpeechAdapter();
        var played = new List<byte[]>();
        try
        {
            var window = new PetVoiceWindow((_, _) => Task.FromResult(new PetReply("chat", "Resposta do Panda.", "", [])),
                piperSynthesis: adapter, openLocalAudioDevice: () => new CapturingVoicePlayer(played.Add));
            try
            {
                SelectPetVoice(window, PetVoiceEngine.PiperWsl, $"piper/Brasil/{model}");
                var transcript = (System.Windows.Controls.TextBox)window.FindName("Transcript");
                var reply = (System.Windows.Controls.TextBox)window.FindName("Reply");
                transcript.Text = "Frase inteira com acentuação.";
                await ClickAndWaitForSpeechAsync(window, "ReadTranscriptButton");
                transcript.Select(6, 7);
                await ClickAndWaitForSpeechAsync(window, "ReadTranscriptButton");
                reply.Text = "Ouvir só a seleção.";
                reply.Select(9, 9);
                await ClickAndWaitForSpeechAsync(window, "SpeakButton");
                ((System.Windows.Controls.CheckBox)window.FindName("SpeakAutomatically")).IsChecked = true;
                await ClickAndWaitForSpeechAsync(window, "AskButton");
                Check(adapter.Requests.Select(request => request.Text).SequenceEqual(
                    ["Frase inteira com acentuação.", "inteira", "a seleção", "Resposta do Panda."]),
                    "leitura inteira, trecho, Ouvir e resposta automática passam o texto escolhido");
                Check(adapter.Requests.All(request => request.Engine == PetVoiceEngine.PiperWsl &&
                    request.VoiceId == $"piper/Brasil/{model}") && played.Count == 4,
                    "as quatro ações levam o mesmo motor e ID ao adaptador e reproduzem o PCM devolvido");

                var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                adapter.Delay = finish.Task;
                adapter.Entered = entered;
                var listen = (System.Windows.Controls.Button)window.FindName("SpeakButton");
                var stop = (System.Windows.Controls.Button)window.FindName("StopSpeakingButton");
                listen.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                stop.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                finish.SetResult();
                var started = System.Diagnostics.Stopwatch.StartNew();
                while (!listen.IsEnabled && started.Elapsed < TimeSpan.FromSeconds(5))
                    await Task.Delay(20);
                Check(listen.IsEnabled && adapter.LastToken.IsCancellationRequested && played.Count == 4,
                    "Parar voz cancela o adaptador e descarta PCM tardio antes do player");
            }
            finally { await window.RequestCloseAsync(); }
        }
        finally { Environment.SetEnvironmentVariable(piperEnv, previous); }
    }

    private static async Task TestInstalledVoicesAsync(bool piperOnly)
    {
        var played = new List<byte[]>();
        var window = new PetVoiceWindow((_, _) => Task.FromResult(new PetReply("chat", "Olá, aqui é o Panda.", "", [])),
            openLocalAudioDevice: () => new CapturingVoicePlayer(played.Add));
        try
        {
            var reply = (System.Windows.Controls.TextBox)window.FindName("Reply");
            reply.Text = "Olá, aqui é o Panda.";
            foreach (var model in new[] { "pt_BR-panda-experimental", "pt_BR-panda-v2" })
            {
                var id = $"piper/Brasil/{model}";
                SelectPetVoice(window, PetVoiceEngine.PiperWsl, id);
                InferenceRun.ClearEvents();
                await ClickAndWaitForSpeechAsync(window, "SpeakButton", TimeSpan.FromMinutes(1));
                var events = InferenceRun.RecentEvents();
                Check(events.Contains($"piper · speechSynthesis · {model}") &&
                      events.Contains($"Síntese local · PiperWsl · {id} · WAV PCM") && played[^1].Length > 4000,
                    $"Ouvir executa o Piper no WSL para {model} e entrega PCM ao player");
            }
            Check(!played[0].SequenceEqual(played[1]), "as duas versões produzem áudio distinto para a mesma frase");
            if (piperOnly) return;

            SelectPetVoice(window, PetVoiceEngine.FishS2Vulkan, "fish/reference/Panda");
            var engines = (System.Windows.Controls.ComboBox)window.FindName("VoiceEngine");
            var vulkan = (System.Windows.Controls.ComboBoxItem)engines.SelectedItem;
            engines.Items.Remove(vulkan);
            engines.Items.Insert(0, vulkan);
            SelectPetVoice(window, PetVoiceEngine.FishS2Vulkan, "fish/reference/Panda");
            var profiles = (System.Windows.Controls.ComboBox)window.FindName("VulkanFullHardware");
            foreach (var (profile, log) in new[]
            {
                (FishVulkanProfile.MaximumVulkan, "36/36 camadas na GPU · codec solicitado Vulkan"),
                (FishVulkanProfile.Hybrid, "24/36 camadas na GPU · codec solicitado CPU")
            })
            {
                profiles.SelectedValue = profile;
                var hybrid = profile == FishVulkanProfile.Hybrid;
                var voiceId = hybrid ? "fish/reference/Panda - Acolhimento" : "fish/reference/Panda";
                SelectPetVoice(window, PetVoiceEngine.FishS2Vulkan, voiceId);
                InferenceRun.ClearEvents();
                if (hybrid)
                {
                    ((System.Windows.Controls.TextBox)window.FindName("Transcript")).Text = "Cumprimente o Panda.";
                    ((System.Windows.Controls.CheckBox)window.FindName("SpeakAutomatically")).IsChecked = true;
                }
                await ClickAndWaitForSpeechAsync(window, hybrid ? "AskButton" : "SpeakButton", TimeSpan.FromMinutes(1));
                var events = InferenceRun.RecentEvents();
                Check(events.Contains(log) && events.Contains($"Síntese local · FishS2Vulkan · {voiceId} · WAV PCM") &&
                      played[^1].Length > 4000 && engines.SelectedIndex == 0,
                    $"{(hybrid ? "Leitura automática" : "Ouvir")} usa {voiceId} no Vulkan reordenado com o perfil {profile}");
            }
            InferenceRun.ClearEvents();
            await ClickAndWaitForSpeechAsync(window, "ReplayFishButton");
            Check(played.Count == 5 && played[3].SequenceEqual(played[4]) &&
                  !InferenceRun.RecentEvents().Contains("speechSynthesis"),
                "replay entrega o mesmo PCM do Vulkan sem solicitar nova síntese");
        }
        finally { await window.RequestCloseAsync(); }
    }

    private static async Task TestWslFishVoicesAsync()
    {
        var played = new List<byte[]>();
        var window = new PetVoiceWindow((_, _) => throw new InvalidOperationException(),
            openLocalAudioDevice: () => new CapturingVoicePlayer(played.Add));
        try
        {
            ((System.Windows.Controls.TextBox)window.FindName("Reply")).Text = "[happy] Olá, Panda.";
            foreach (var engine in new[] { PetVoiceEngine.Fish15Wsl, PetVoiceEngine.FishS2Wsl })
            {
                SelectPetVoice(window, engine, "fish/reference/Panda");
                InferenceRun.ClearEvents();
                await ClickAndWaitForSpeechAsync(window, "SpeakButton", TimeSpan.FromMinutes(7));
                Check(played[^1].Length > 4000 &&
                      InferenceRun.RecentEvents().Contains($"Síntese local · {engine} · fish/reference/Panda · WAV PCM"),
                    $"Ouvir usa o motor real {engine} e entrega PCM ao player");
            }
        }
        finally { await window.RequestCloseAsync(); }
    }

    private static async Task TestApiAndNativeSpeechAsync()
    {
        var directory = NewTestDir("speech-api");
        using var wave = new MemoryStream();
        using (var writer = new WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(wave), new WaveFormat(16000, 16, 1)))
            writer.Write(new byte[3200], 0, 3200);
        var handler = new SpeechApiHandler(wave.ToArray());
        using var mock = new System.Net.Http.HttpClient(handler);
        var played = new List<byte[]>();
        var native = new RecordingNativeAdapter();
        string? reference = null;
        var window = new PetVoiceWindow((_, _) => throw new InvalidOperationException(),
            openLocalAudioDevice: () => new CapturingVoicePlayer(played.Add), windowsSynthesis: native,
            fishApiSynthesis: selected => new FishApiSynthesisAdapter(new FishAudioConfig
            {
                ApiKey = "test-key", SaveDirectory = directory, Format = "wav", Model = "s3-pro-free",
                ReferenceId = reference = FishApiSynthesisAdapter.VoiceId(selected), EnablePromptFormatting = false
            }, mock));
        try
        {
            var engine = (System.Windows.Controls.ComboBox)window.FindName("VoiceEngine");
            var reply = (System.Windows.Controls.TextBox)window.FindName("Reply");
            reply.Text = "Olá, Panda.";
            engine.SelectedValue = PetVoiceEngine.WindowsSpeech;
            await ClickAndWaitForSpeechAsync(window, "SpeakButton");
            Check(native.Played && native.Request == new VoiceSynthesisRequest(PetVoiceEngine.WindowsSpeech,
                WindowsVoiceSynthesisAdapter.DefaultVoiceId, reply.Text), "Ouvir executa o resultado nativo do adaptador Windows");
            engine.SelectedValue = PetVoiceEngine.FishApi;
            reply.Text = "[happy]Olá, Panda. 🐼";
            await ClickAndWaitForSpeechAsync(window, "SpeakButton", savedFile: true);
            using var json = JsonDocument.Parse(handler.Body!);
            Check(handler.Model == "s3-pro-free" && json.RootElement.GetProperty("reference_id").GetString() == reference &&
                  json.RootElement.GetProperty("text").GetString() == "[happy] Olá, Panda." && played.Count == 1 &&
                  Directory.GetFiles(directory, "*.wav").Length == 1,
                "Ouvir envia modelo, voz e prompt pela API simulada, toca o áudio e mantém o arquivo");
        }
        finally { await window.RequestCloseAsync(); }
    }

    private sealed class RecordingNativeAdapter : IVoiceSynthesisAdapter
    {
        internal VoiceSynthesisRequest? Request { get; private set; }
        internal bool Played { get; private set; }
        public Task<VoiceSynthesisResult> SynthesizeAsync(VoiceSynthesisRequest request, CancellationToken token)
        {
            Request = request;
            return Task.FromResult<VoiceSynthesisResult>(new VoiceSynthesisResult.NativeSpeech(
                request.Engine, request.VoiceId, request.Text, _ => { Played = true; return Task.CompletedTask; }));
        }
    }

    private sealed class SpeechApiHandler(byte[] wave) : System.Net.Http.HttpMessageHandler
    {
        internal string? Body { get; private set; }
        internal string? Model { get; private set; }
        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken token)
        {
            Body = await request.Content!.ReadAsStringAsync(token);
            Model = request.Headers.GetValues("model").Single();
            return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
                { Content = new System.Net.Http.ByteArrayContent(wave) };
        }
    }

    private static void SelectPetVoice(PetVoiceWindow window, PetVoiceEngine engine, string voiceId)
    {
        ((System.Windows.Controls.ComboBox)window.FindName("VoiceEngine")).SelectedValue = engine;
        var voices = (System.Windows.Controls.ComboBox)window.FindName("PiperModel");
        voices.SelectedValue = voiceId;
        if (!Equals(voices.SelectedValue, voiceId))
            throw new InvalidOperationException($"Voz indisponível para o teste: {voiceId}.");
    }

    private static async Task ClickAndWaitForSpeechAsync(PetVoiceWindow window, string buttonName, TimeSpan? timeout = null,
        bool savedFile = false)
    {
        var button = (System.Windows.Controls.Button)window.FindName(buttonName);
        if (!button.IsEnabled) throw new InvalidOperationException($"Botão indisponível: {buttonName}.");
        var status = (System.Windows.Controls.TextBlock)window.FindName("Status");
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        var started = System.Diagnostics.Stopwatch.StartNew();
        while (savedFile ? !status.Text.StartsWith("Áudio concluído", StringComparison.Ordinal) : status.Text != "Leitura finalizada.")
        {
            if (status.Text.StartsWith("Não foi possível", StringComparison.Ordinal))
                throw new InvalidOperationException(status.Text);
            if (started.Elapsed > (timeout ?? TimeSpan.FromSeconds(5)))
                throw new TimeoutException($"A leitura não acabou. Estado: {status.Text}");
            await Task.Delay(20);
        }
    }

    private sealed class RecordingSpeechAdapter : IVoiceSynthesisAdapter
    {
        internal List<VoiceSynthesisRequest> Requests { get; } = [];
        internal Task Delay { get; set; } = Task.CompletedTask;
        internal TaskCompletionSource? Entered { get; set; }
        internal CancellationToken LastToken { get; private set; }

        public async Task<VoiceSynthesisResult> SynthesizeAsync(VoiceSynthesisRequest request, CancellationToken token)
        {
            Requests.Add(request);
            LastToken = token;
            Entered?.TrySetResult();
            await Delay.ConfigureAwait(false);
            var stream = new MemoryStream();
            using (var writer = new WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(stream), new WaveFormat(16000, 16, 1)))
                writer.Write(new byte[320], 0, 320);
            stream.Position = 0;
            return new VoiceSynthesisResult.PcmWave(request.Engine, request.VoiceId, request.Text, stream);
        }
    }

    private sealed class CapturingVoicePlayer(Action<byte[]> capture) : IWavePlayer
    {
        private IWaveProvider _source = null!;
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;
        public float Volume { get; set; }
        public PlaybackState PlaybackState { get; private set; }
        public WaveFormat OutputWaveFormat => _source.WaveFormat;
        public void Init(IWaveProvider waveProvider) => _source = waveProvider;
        public void Pause() => PlaybackState = PlaybackState.Paused;
        public void Stop()
        {
            PlaybackState = PlaybackState.Stopped;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs());
        }
        public void Play()
        {
            PlaybackState = PlaybackState.Playing;
            using var pcm = new MemoryStream();
            var buffer = new byte[4096];
            int count;
            while ((count = _source.Read(buffer, 0, buffer.Length)) > 0)
                pcm.Write(buffer, 0, count);
            capture(pcm.ToArray());
            Dispatcher.CurrentDispatcher.BeginInvoke(Stop);
        }
        public void Dispose() { }
    }

    private static async Task TestPetAsrAsync(string wav, string nextWav, string model)
    {
        using var source = new PetAudioInput();
        using var asr = new PetAudioTranscription();
        foreach (var wsl in new[] { false, true })
        {
            source.Import(wav);
            using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var pending = wsl
                ? asr.WslAsync(source.SelectedPath!, "small", stop.Token)
                : asr.WindowsAsync(source.SelectedPath!, model, null, new CancelOnInference(stop), stop.Token);
            if (wsl)
            {
                while (!pending.IsCompleted && !PetProcessRunner.RunningWorkers().Any(w => w.Name.Contains("whisper")))
                    await Task.Delay(10, stop.Token).ConfigureAwait(false);
                stop.Cancel();
            }
            var cancelled = false;
            try { await pending.ConfigureAwait(false); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { cancelled = true; }
            Check(cancelled, $"Whisper {(wsl ? "WSL" : "Windows")} aceita cancelamento em andamento");
            source.Import(nextWav);
            var text = wsl ? await asr.WslAsync(source.SelectedPath!, "small", default).ConfigureAwait(false)
                : await asr.WindowsAsync(source.SelectedPath!, model, null, null, default).ConfigureAwait(false);
            Check(!string.IsNullOrWhiteSpace(text), "uma nova importação pode ser transcrita após cancelar");
        }
    }

    private sealed class CancelOnInference(CancellationTokenSource stop) : IProgress<string>
    {
        public void Report(string message)
        {
            if (message.StartsWith("Transcrevendo", StringComparison.Ordinal)) stop.Cancel();
        }
    }

    private static void TestPetVoiceIds()
    {
        const string piperEnv = "MAESTRINI_PIPER_MODELS_WINDOWS";
        const string fishEnv = "MAESTRINI_FISH_REFERENCES_WINDOWS";
        var previousPiper = Environment.GetEnvironmentVariable(piperEnv);
        var previousFish = Environment.GetEnvironmentVariable(fishEnv);
        var root = Path.Combine(_tempRoot, "voice-ids");
        var brasil = Directory.CreateDirectory(Path.Combine(root, "Brasil"));
        foreach (var key in new[] { "pt_BR-panda-experimental", "pt_BR-panda-v2" })
        {
            File.WriteAllText(Path.Combine(brasil.FullName, key + ".onnx"), "");
            File.WriteAllText(Path.Combine(brasil.FullName, key + ".onnx.json"), "{}");
        }
        var panda = Directory.CreateDirectory(Path.Combine(root, "Panda"));
        File.WriteAllText(Path.Combine(panda.FullName, "reference.wav"), "");
        File.WriteAllText(Path.Combine(panda.FullName, "reference.lab"), "Olá.");
        PetVoiceWindow? window = null;
        try
        {
            Environment.SetEnvironmentVariable(piperEnv, root);
            Environment.SetEnvironmentVariable(fishEnv, root);
            window = new PetVoiceWindow();
            var engine = (System.Windows.Controls.ComboBox)window.FindName("VoiceEngine");
            var voices = (System.Windows.Controls.ComboBox)window.FindName("PiperModel");
            var region = (System.Windows.Controls.ComboBox)window.FindName("VoiceRegion");
            var codec = (FrameworkElement)window.FindName("FishGpuCodec");
            var vulkanProfiles = (System.Windows.Controls.ComboBox)window.FindName("VulkanFullHardware");
            var exports = (FrameworkElement)window.FindName("FishExportControls");
            Check(engine.Items.Cast<System.Windows.Controls.ComboBoxItem>().Select(item => (PetVoiceEngine)item.Tag)
                .Order().SequenceEqual(Enum.GetValues<PetVoiceEngine>().Order()), "o catálogo fornece uma opção por ID de motor");
            engine.SelectedValue = PetVoiceEngine.Fish15Wsl;
            Check(voices.IsEnabled && !region.IsEnabled && codec.Visibility == Visibility.Collapsed &&
                  vulkanProfiles.Visibility == Visibility.Collapsed && exports.Visibility == Visibility.Visible,
                "o catálogo habilita referência e exportação para Fish 1.5");
            engine.SelectedValue = PetVoiceEngine.FishS2Wsl;
            Check(codec.Visibility == Visibility.Visible && vulkanProfiles.Visibility == Visibility.Collapsed,
                "o catálogo oferece GPU no codec para o S2 no WSL");
            engine.SelectedValue = PetVoiceEngine.FishApi;
            Check(!voices.IsEnabled && !region.IsEnabled && exports.Visibility == Visibility.Collapsed && voices.Items.Count == 0,
                "a API usa a referência configurada e dispensa o seletor de vozes locais");
            var vulkan = engine.Items.Cast<System.Windows.Controls.ComboBoxItem>().Single(
                item => Equals(item.Tag, PetVoiceEngine.FishS2Vulkan));
            engine.Items.Remove(vulkan);
            engine.Items.Insert(0, vulkan);
            foreach (var key in new[] { "pt_BR-panda-experimental", "pt_BR-panda-v2" })
            {
                engine.SelectedValue = PetVoiceEngine.PiperWsl;
                var id = $"piper/Brasil/{key}";
                voices.SelectedValue = id;
                Check(voices.SelectedItem is PetLocalVoice { Region: "Brasil" } voice && voice.ModelKey == key,
                    $"Piper resolve {key} pelo ID");
                engine.SelectedValue = PetVoiceEngine.FishS2Vulkan;
                Check(engine.SelectedIndex == 0 && Equals(voices.SelectedValue, "fish/reference/Panda") &&
                    ((FrameworkElement)window.FindName("VulkanFullHardware")).Visibility == Visibility.Visible,
                    "Vulkan reordenado mantém referência Panda e controles de hardware");
                engine.SelectedValue = PetVoiceEngine.PiperWsl;
                Check(Equals(voices.SelectedValue, id), "retornar ao Piper restaura a versão selecionada por ID");
            }
            Check(vulkanProfiles.Items.Cast<System.Windows.Controls.ComboBoxItem>().Any(item => Equals(item.Tag, FishVulkanProfile.MaximumVulkan)) &&
                  vulkanProfiles.Items.Cast<System.Windows.Controls.ComboBoxItem>().Any(item => Equals(item.Tag, FishVulkanProfile.Hybrid)),
                "Máximo e Híbrido continuam disponíveis com IDs distintos");
        }
        finally
        {
            window?.Close();
            Environment.SetEnvironmentVariable(piperEnv, previousPiper);
            Environment.SetEnvironmentVariable(fishEnv, previousFish);
        }
    }

    private static void TestPetProofreadingPreservesEdits()
    {
        var pending = new TaskCompletionSource<ProofreadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var voice = new PetVoiceWindow((_, _) => throw new InvalidOperationException("Unexpected chat request"),
            proofread: (_, _, _) => pending.Task);
        var transcript = (System.Windows.Controls.TextBox)voice.FindName("Transcript");
        var status = (System.Windows.Controls.TextBlock)voice.FindName("Status");
        try
        {
            WaitForDispatcherTask(voice.Dispatcher.InvokeAsync(async () =>
            {
                transcript.Text = "transcrição inicial";
                var operation = voice.ProofreadCurrentTranscriptAsync();
                transcript.Text = "edição mais recente";
                pending.SetResult(new("transcrição inicial", "revisão atrasada", [], [], "teste"));
                await operation;
                Check(transcript.Text == "edição mais recente" && status.Text.Contains("preservado"),
                    "A revisão atrasada preserva uma edição feita após o envio.");

                pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
                transcript.Text = "Executar 2 testes.";
                operation = voice.ProofreadCurrentTranscriptAsync();
                pending.SetResult(new("Executar 2 testes.", "Executar 3 testes.", [], [], "teste",
                    ProtectedContentWarning: TranscriptProofreaderService.AuditProtectedContent("Executar 2 testes.", "Executar 3 testes.")));
                await operation;
                Check(transcript.Text == "Executar 2 testes." && status.Text.Contains("números"),
                    "A revisão que altera conteúdo protegido preserva a transcrição.");

                pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
                transcript.Text = "texto para revisão";
                operation = voice.ProofreadCurrentTranscriptAsync();
                pending.SetResult(new("texto para revisão", "Texto revisado.", [], [], "teste",
                    KnowledgeWarning: "Base de conhecimento indisponível."));
                await operation;
                Check(transcript.Text == "Texto revisado." && status.Text.Contains("Base de conhecimento indisponível"),
                    "Uma revisão válida permanece aplicável e informa recuperação de contexto degradada.");
            }).Task.Unwrap());
        }
        finally { voice.Close(); }
    }

    private static void Test35_PetVoiceHonorsCloseCancellation()
    {
        var voice = new PetVoiceWindow();
        var veto = true;
        var closed = 0;
        voice.Closing += (_, args) => args.Cancel = veto;
        voice.Closed += (_, _) => closed++;

        var declined = voice.RequestCloseAsync();
        Check(declined.IsCompletedSuccessfully && !declined.Result && closed == 0 && voice.CanStartRecording,
            "Panda Voice stays available when a close request is vetoed");

        veto = false;
        var accepted = voice.RequestCloseAsync();
        Check(accepted.IsCompletedSuccessfully && accepted.Result && closed == 1 &&
              voice.RequestCloseAsync().Result && closed == 1,
            "Panda Voice reports closure once and accepts repeated close requests");
    }

    private static void Test36_PetVoiceUsesTranscriptSelection()
    {
        var voice = new PetVoiceWindow();
        try
        {
            var transcript = (System.Windows.Controls.TextBox)voice.FindName("Transcript");
            const string excerpt = "trecho com acento e ação";
            var prefix = new string('a', 8193);
            transcript.Text = prefix + " " + excerpt + " fim";
            var fullRevision = voice.TranscriptRequestRevision;
            transcript.Select(prefix.Length + 1, excerpt.Length);
            Check(voice.TranscriptExcerpt == excerpt && transcript.Text == prefix + " " + excerpt + " fim",
                "Panda Voice uses the selection without changing a long transcript");
            var excerptRevision = voice.TranscriptRequestRevision;
            Check(excerptRevision != fullRevision, "selecting an excerpt invalidates a request for the full transcript");

            transcript.Select(0, 0);
            Check(voice.TranscriptExcerpt == transcript.Text, "Panda Voice uses the full transcript when there is no selection");
            var clearedRevision = voice.TranscriptRequestRevision;
            transcript.Select(2, 0);
            Check(clearedRevision != excerptRevision && voice.TranscriptRequestRevision == clearedRevision,
                "clearing the selection invalidates the request while moving only the caret keeps it valid");

            transcript.Select(prefix.Length + 1, excerpt.Length);
            Check(voice.TranscriptExcerpt == excerpt && voice.TranscriptRequestRevision != excerptRevision,
                "reselecting the original range does not revive the earlier request");
        }
        finally
        {
            voice.Close();
        }
    }

    private static void Test37_PetVoiceReleasesPendingQuery()
    {
        CheckPetVoiceReleasesPendingQuery(cancelWithButton: false);
        CheckPetVoiceReleasesPendingQuery(cancelWithButton: true);
    }

    private static void CheckPetVoiceReleasesPendingQuery(bool cancelWithButton)
    {
        var firstReply = new TaskCompletionSource<PetReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondReply = new TaskCompletionSource<PetReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<(string Text, CancellationToken Token)>();
        var voice = new PetVoiceWindow((text, token) =>
        {
            requests.Add((text, token));
            return requests.Count == 1 ? firstReply.Task : secondReply.Task;
        });

        try
        {
            WaitForDispatcherTask(voice.Dispatcher.InvokeAsync(async () =>
            {
                var transcript = (System.Windows.Controls.TextBox)voice.FindName("Transcript");
                var reply = (System.Windows.Controls.TextBox)voice.FindName("Reply");
                var send = (System.Windows.Controls.Button)voice.FindName("AskButton");
                var cancel = (System.Windows.Controls.Button)voice.FindName("CancelButton");
                var status = (System.Windows.Controls.TextBlock)voice.FindName("Status");
                transcript.Text = "texto anterior e novo trecho";
                var first = voice.AskAsync();
                if (cancelWithButton)
                    cancel.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                else
                    transcript.Select(17, 11);
                Check(requests.Count == 1 && requests[0].Token.IsCancellationRequested && send.IsEnabled &&
                      !cancel.IsEnabled && !first.IsCompleted,
                    cancelWithButton
                        ? "Cancel frees Send immediately while the pending Ollama request is completing"
                        : "changing the excerpt cancels the pending Ollama request and frees Send immediately");
                if (cancelWithButton)
                {
                    Check(status.Text == "Consulta cancelada.", "Cancel shows the query status immediately");
                    transcript.Select(17, 11);
                }

                var second = voice.AskAsync();
                Check(requests.Count == 2 && requests[1].Text == "novo trecho" && !send.IsEnabled,
                    "the updated excerpt can be sent while the old request is still completing");
                if (cancelWithButton)
                    firstReply.SetException(new IOException("falha tardia"));
                else
                    firstReply.SetResult(new PetReply("chat", "Resposta antiga", "", []));
                await first;
                Check(!send.IsEnabled && reply.Text == "" && status.Text == "Consultando o Ollama…",
                    "late completion leaves the newer request in control");

                secondReply.SetResult(new PetReply("chat", "Resposta atual", "", []));
                await second;
                Check(reply.Text == "Resposta atual" && send.IsEnabled, "only the current response appears in the window");
            }).Task.Unwrap());
        }
        finally
        {
            firstReply.TrySetCanceled();
            secondReply.TrySetCanceled();
            voice.Close();
        }
    }

    private static void Test38_PetVoiceClosesDuringPendingQuery()
    {
        var response = new TaskCompletionSource<PetReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken queryToken = default;
        var voice = new PetVoiceWindow((_, token) =>
        {
            queryToken = token;
            return response.Task;
        });
        var veto = true;
        var closed = 0;
        voice.Closing += (_, args) => args.Cancel = veto;
        voice.Closed += (_, _) => closed++;

        try
        {
            WaitForDispatcherTask(voice.Dispatcher.InvokeAsync(async () =>
            {
                var transcript = (System.Windows.Controls.TextBox)voice.FindName("Transcript");
                var reply = (System.Windows.Controls.TextBox)voice.FindName("Reply");
                transcript.Text = "consulta de teste";
                reply.Text = "resposta anterior";
                var running = voice.AskAsync();

                var declined = voice.RequestCloseAsync();
                Check(declined.IsCompletedSuccessfully && !declined.Result && queryToken.CanBeCanceled &&
                      !queryToken.IsCancellationRequested && closed == 0,
                    "a vetoed close keeps the pending Ollama query active");

                veto = false;
                var closing = voice.RequestCloseAsync();
                Check(closing.IsCompletedSuccessfully && closing.Result && queryToken.IsCancellationRequested &&
                      !running.IsCompleted && closed == 1,
                    "closing cancels the HTTP query and closes without waiting for its response");

                response.SetResult(new PetReply("chat", "resposta atrasada", "", []));
                await running;
                Check(reply.Text == "resposta anterior" && closed == 1,
                    "a late response after closing leaves the reply and closure unchanged");
            }).Task.Unwrap());
        }
        finally
        {
            response.TrySetCanceled();
            veto = false;
            _ = voice.RequestCloseAsync();
        }
    }

    private static void Test39_PetVoiceRetriesOpeningSavedTask()
    {
        var store = new TaskNoteStore(NewTestDir("panda-open"));
        var document = TaskNoteDocument.Create("Tarefa de teste");
        var path = store.Save(document);
        var bytes = File.ReadAllBytes(path);
        var openedPaths = new List<string>();
        var voice = new PetVoiceWindow(
            (_, _) => throw new InvalidOperationException("Consulta inesperada."),
            (savedId, savedPath, savedStore) =>
            {
                openedPaths.Add(savedPath);
                if (openedPaths.Count == 1)
                    throw new IOException("Falha de abertura simulada.");
                Check(savedId == document.Id && ReferenceEquals(savedStore, store) && savedStore.Load(savedPath).Id == document.Id,
                    "opening again uses the original store and saved task");
            });

        try
        {
            var retry = (System.Windows.Controls.Button)voice.FindName("RetryOpenTaskButton");
            Check(retry.Visibility == Visibility.Collapsed, "the retry button appears only after an opening failure");
            var result = voice.OpenSavedTask(document.Id, path, document.Title, store);
            Check(retry.Visibility == Visibility.Visible && retry.IsEnabled && result.Contains(path, StringComparison.Ordinal),
                "an opening failure exposes the saved task and the retry button");

            retry.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(retry.Visibility == Visibility.Collapsed && openedPaths.SequenceEqual(new[] { path, path }) &&
                  File.ReadAllBytes(path).SequenceEqual(bytes) && store.LoadAll().Notes.Count == 1,
                "retrying opens the same note without saving it again");
        }
        finally
        {
            voice.Close();
        }
    }

    private static string NewTestDir(string name)
    {
        var dir = Path.Combine(_tempRoot, name + "_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Check(bool condition, string name)
    {
        if (!condition)
            throw new Exception("FAIL: " + name);
        _checks++;
        Console.WriteLine("PASS: " + name);
        Console.Out.Flush();
    }

    private static void Test1_CreateAndSaveNote()
    {
        var store = new TaskNoteStore(NewTestDir("t1"));
        using var session = TaskNoteSession.CreateNew(store, "Implementar autenticação", "Preparar o acesso à aplicação.", "Validar também o comportamento sem conexão.");
        Check(session.IsDirty && session.SaveState == TaskNoteSaveState.Unsaved, "new note starts dirty and unsaved");

        var item1 = session.AddChecklistItem("Criar formulário de login");
        var item2 = session.AddChecklistItem("Tratar erros de autenticação");
        session.SetChecklistItemDone(item1.Id, true);
        session.SetStatus(TaskNoteStatus.InProgress);

        var savedPath = session.Save();
        Check(File.Exists(savedPath), "saved .manote file exists on disk");
        Check(!session.IsDirty && session.SaveState == TaskNoteSaveState.Saved && session.SaveStateText == "Salvo", "session marks Saved state only after disk confirmation");
    }

    private static void Test2_CloseAndReopenWithoutDataLoss()
    {
        var store = new TaskNoteStore(NewTestDir("t2"));
        Guid noteId;
        Guid item1Id, item2Id, logId;
        string savedPath;

        using (var session = TaskNoteSession.CreateNew(store, "Refatorar módulo de rede", "Isolar captura HTTP", "Linhas de anotação\nSegunda linha"))
        {
            noteId = session.Document.Id;
            item1Id = session.AddChecklistItem("Extrair interface").Id;
            item2Id = session.AddChecklistItem("Criar testes").Id;
            session.SetChecklistItemDone(item1Id, true);
            logId = session.AddExecutionLogEntry("Iniciada análise dos pacotes").Id;
            session.SetStatus(TaskNoteStatus.InProgress);
            savedPath = session.Save();
        }

        using var reopened = TaskNoteSession.OpenShared(savedPath, store);
        var doc = reopened.Document;
        Check(doc.Id == noteId, "reopened note preserves Id");
        Check(doc.Title == "Refatorar módulo de rede", "reopened note preserves Title");
        Check(doc.Description == "Isolar captura HTTP", "reopened note preserves Description");
        Check(doc.Notes == "Linhas de anotação\nSegunda linha", "reopened note preserves Notes");
        Check(doc.Status == TaskNoteStatus.InProgress && doc.CompletedAt == null, "reopened note preserves Status");
        Check(doc.Checklist.Count == 2 && doc.Checklist[0].Id == item1Id && doc.Checklist[0].Done && doc.Checklist[1].Id == item2Id && !doc.Checklist[1].Done, "reopened note preserves Checklist items and states");
        Check(doc.ExecutionLog.Count == 1 && doc.ExecutionLog[0].Id == logId && doc.ExecutionLog[0].Text == "Iniciada análise dos pacotes", "reopened note preserves ExecutionLog");
        Check(!reopened.IsDirty && reopened.SaveState == TaskNoteSaveState.Saved, "reopened note starts clean and Saved");
    }

    private static void Test3_CheckAndUncheckItems()
    {
        var store = new TaskNoteStore(NewTestDir("t3"));
        using var session = TaskNoteSession.CreateNew(store, "Checklist interativo");
        var a = session.AddChecklistItem("Item 1");
        var b = session.AddChecklistItem("Item 2");
        var c = session.AddChecklistItem("Item 3");

        Check(session.CompletedChecklistCount == 0 && session.TotalChecklistCount == 3, "initial progress 0 of 3");
        Check(session.ProgressSummary == "0 de 3 itens concluídos", "initial progress text formatted");

        session.SetChecklistItemDone(a.Id, true);
        session.ToggleChecklistItem(c.Id);
        Check(session.CompletedChecklistCount == 2 && session.ProgressSummary == "2 de 3 itens concluídos", "checking items updates progress count");

        session.SetChecklistItemDone(a.Id, false);
        Check(session.CompletedChecklistCount == 1 && !session.Document.Checklist[0].Done, "unchecking item updates state and progress");
    }

    private static void Test4_UndoAndRedoCheckmarks()
    {
        var store = new TaskNoteStore(NewTestDir("t4"));
        using var session = TaskNoteSession.CreateNew(store, "Undo de marcações");
        var item = session.AddChecklistItem("Configurar CI");
        Check(!session.Document.Checklist[0].Done, "item initially unchecked");

        session.SetChecklistItemDone(item.Id, true);
        Check(session.Document.Checklist[0].Done, "item checked");

        Check(session.Undo(), "undo checkmark succeeds");
        Check(!session.Document.Checklist[0].Done, "undo restores unchecked state");

        Check(session.Redo(), "redo checkmark succeeds");
        Check(session.Document.Checklist[0].Done, "redo restores checked state");
    }

    private static void Test5_UndoAndRedoDeletions()
    {
        var store = new TaskNoteStore(NewTestDir("t5"));
        using var session = TaskNoteSession.CreateNew(store, "Undo de exclusões");
        var first = session.AddChecklistItem("Passo A");
        var second = session.AddChecklistItem("Passo B");
        var third = session.AddChecklistItem("Passo C");
        session.SetChecklistItemDone(second.Id, true);

        Check(session.RemoveChecklistItem(second.Id), "remove middle item");
        Check(session.Document.Checklist.Count == 2 && session.Document.Checklist.All(x => x.Id != second.Id), "item removed from checklist");

        Check(session.Undo(), "undo deletion succeeds");
        Check(session.Document.Checklist.Count == 3 &&
              session.Document.Checklist[1].Id == second.Id &&
              session.Document.Checklist[1].Text == "Passo B" &&
              session.Document.Checklist[1].Done,
              "undo restores deleted item at original index with original Id, Text and Done state");

        Check(session.Redo(), "redo deletion succeeds");
        Check(session.Document.Checklist.Count == 2, "redo removes item again");
    }

    private static void Test6_ReorderChecklistItems()
    {
        var store = new TaskNoteStore(NewTestDir("t6"));
        using var session = TaskNoteSession.CreateNew(store, "Reordenação");
        var i1 = session.AddChecklistItem("Primeiro");
        var i2 = session.AddChecklistItem("Segundo");
        var i3 = session.AddChecklistItem("Terceiro");

        Check(session.MoveChecklistItemDown(i1.Id), "move first item down");
        Check(session.Document.Checklist[0].Id == i2.Id && session.Document.Checklist[1].Id == i1.Id, "order after MoveDown is [i2, i1, i3]");

        Check(session.MoveChecklistItemUp(i3.Id), "move third item up");
        Check(session.Document.Checklist[1].Id == i3.Id && session.Document.Checklist[2].Id == i1.Id, "order after MoveUp is [i2, i3, i1]");

        Check(session.MoveChecklistItem(i1.Id, 0), "move i1 back to index 0");
        Check(session.Document.Checklist[0].Id == i1.Id, "i1 at index 0");

        Check(session.Undo(), "undo reorder restores previous order");
        Check(session.Document.Checklist[2].Id == i1.Id, "i1 returned to index 2 after undo");
    }

    private static void Test7_ExplicitNoteCompletion()
    {
        var store = new TaskNoteStore(NewTestDir("t7"));
        using var session = TaskNoteSession.CreateNew(store, "Conclusão explícita");
        session.AddChecklistItem("Item pendente");

        Check(session.Document.Status == TaskNoteStatus.Todo && session.Document.CompletedAt == null, "initial status is Todo without CompletedAt");

        session.CompleteNote();
        Check(session.Document.Status == TaskNoteStatus.Completed && session.Document.CompletedAt != null, "explicit CompleteNote sets Status=Completed and CompletedAt");

        var path = session.Save();
        var loaded = store.Load(path);
        Check(loaded.Status == TaskNoteStatus.Completed && loaded.CompletedAt == session.Document.CompletedAt, "persisted completed note retains CompletedAt");

        session.SetStatus(TaskNoteStatus.InProgress);
        Check(session.Document.Status == TaskNoteStatus.InProgress && session.Document.CompletedAt == null, "changing status back to InProgress clears CompletedAt");
    }

    private static void Test8_FullChecklistDoesNotAutoCompleteNote()
    {
        var store = new TaskNoteStore(NewTestDir("t8"));
        using var session = TaskNoteSession.CreateNew(store, "Checklist 100% não conclui nota");
        session.SetStatus(TaskNoteStatus.InProgress);
        var i1 = session.AddChecklistItem("Etapa 1");
        var i2 = session.AddChecklistItem("Etapa 2");

        session.SetChecklistItemDone(i1.Id, true);
        session.SetChecklistItemDone(i2.Id, true);

        Check(session.CompletedChecklistCount == 2 && session.TotalChecklistCount == 2 && session.ProgressRatio == 1.0, "all checklist items are done (100%)");
        Check(session.Document.Status == TaskNoteStatus.InProgress && session.Document.CompletedAt == null, "CRITICAL: completing all checklist items does NOT auto-complete the note");
    }

    private static void TestApplicationExitHonorsCloseCancellation(Application app)
    {
        var owner = new Window { ShowActivated = false };
        owner.Show();
        var child = new Window { Owner = owner, ShowActivated = false };
        var allowClose = false;
        var closeRequests = 0;
        child.Closing += (_, e) =>
        {
            closeRequests++;
            e.Cancel = !allowClose;
        };
        child.Show();
        try
        {
            var declined = Maestrini_Dev.App.TryCloseWindowsAsync(app).GetAwaiter().GetResult();
            Check(!declined && closeRequests == 1 && owner.IsVisible && child.IsVisible,
                "Application exit honors an owned window's refusal without closing its owner");

            allowClose = true;
            var accepted = Maestrini_Dev.App.TryCloseWindowsAsync(app).GetAwaiter().GetResult();
            Check(accepted && closeRequests == 2 && app.Windows.Count == 0,
                "A later exit request closes both windows after consent");
        }
        finally
        {
            allowClose = true;
            if (app.Windows.OfType<Window>().Contains(child)) child.Close();
            if (app.Windows.OfType<Window>().Contains(owner)) owner.Close();
        }
    }

    private static void TestApplicationExitOverIpc(Application app)
    {
        var window = new Window();
        var veto = true;
        var exitRequested = false;
        window.Closing += (_, error) => error.Cancel = veto;
        var coordinator = new AppExitCoordinator(() => Maestrini_Dev.App.TryCloseWindowsAsync(app),
            () => exitRequested = true);
        using var serverLifetime = new CancellationTokenSource();
        var server = AppShutdownPipe.ListenAsync(respond => app.Dispatcher.InvokeAsync(
            () => coordinator.RequestAsync(respond)).Task.Unwrap(), serverLifetime.Token);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var declined = AppShutdownPipe.RequestAsync(Environment.ProcessId, deadline.Token);
            WaitForDispatcherTask(declined);
            Check(declined.Result == AppShutdownReply.Declined && !exitRequested && app.Windows.OfType<Window>().Contains(window),
                "IPC leaves a WPF window open when it vetoes application exit");

            veto = false;
            var accepted = AppShutdownPipe.RequestAsync(Environment.ProcessId, deadline.Token);
            WaitForDispatcherTask(accepted);
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Check(accepted.Result == AppShutdownReply.Approved && exitRequested && app.Windows.Count == 0,
                "IPC acknowledges WPF exit after the window accepts closure");
        }
        finally
        {
            veto = false;
            if (app.Windows.OfType<Window>().Contains(window)) window.Close();
            serverLifetime.Cancel();
            WaitForDispatcherTask(server);
        }
    }

    private static void TestApplicationExitWaitsForStemMixer(Application app)
    {
        var path = Path.Combine(NewTestDir("stem-mixer-exit"), "stem.wav");
        using (var wave = new NAudio.Wave.WaveFileWriter(path, new NAudio.Wave.WaveFormat(8000, 16, 1)))
            wave.Write(new byte[16000], 0, 16000);

        var mixer = new StemMixerWindow([new StemFileInfo("guitar", path, path)]);
        var playback = (SemaphoreSlim)typeof(StemMixerWindow).GetField("_switchGate",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(mixer)!;
        var pendingDuringPlayback = false;
        var sharedClose = false;
        playback.Wait();
        var exit = app.Dispatcher.InvokeAsync(async () =>
        {
            Task<bool> closing;
            try
            {
                closing = Maestrini_Dev.App.TryCloseWindowsAsync(app);
                sharedClose = ReferenceEquals(mixer.RequestCloseAsync(), mixer.RequestCloseAsync());
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                pendingDuringPlayback = !closing.IsCompleted && app.Windows.OfType<Window>().Contains(mixer);
            }
            finally { playback.Release(); }
            return await closing;
        }).Task.Unwrap();

        try
        {
            WaitForDispatcherTask(exit);
            Check(pendingDuringPlayback && sharedClose, "Application exit shares the mixer close while playback stops");
            Check(exit.Result && app.Windows.Count == 0, "Application exit resumes once the mixer has closed");
        }
        finally
        {
            if (app.Windows.OfType<Window>().Contains(mixer)) mixer.Close();
        }
    }

    private static void Test9_CloseWindowDuringWrite()
    {
        var dir = NewTestDir("t9");
        var store = new TaskNoteStore(dir);
        var prefsStore = new TaskNotePreferencesStore(Path.Combine(dir, "prefs.json"));
        using var session = TaskNoteSession.CreateNew(store, "Fechar durante gravação");
        session.AddChecklistItem("Gravação em andamento");

        using var writeStarted = new ManualResetEventSlim(false);
        using var allowFinishWrite = new ManualResetEventSlim(false);

        store.WriteInterceptor = (_, _) =>
        {
            writeStarted.Set();
            if (!allowFinishWrite.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("The dispatcher could not release the blocked write.");
        };

        var window = new TaskNoteWindow(session, prefsStore) { AutosaveEnabled = false };
        var saveTask = session.SaveAsync();
        Check(writeStarted.Wait(TimeSpan.FromSeconds(3)), "async save entered disk write stage");
        Check(session.SaveState == TaskNoteSaveState.Saving && session.SaveStateText == "Salvando", "SaveState is Saving while write is in flight");

        var dispatcherResponded = false;
        var requestsShareFlush = false;
        var closing = window.Dispatcher.InvokeAsync(() =>
        {
            var exit = Maestrini_Dev.App.TryCloseWindowsAsync(Application.Current);
            Check(!exit.IsCompleted, "Application exit waits for the note's pending write");
            dispatcherResponded = true;
            requestsShareFlush = ReferenceEquals(window.RequestCloseAsync(), window.RequestCloseAsync());
            allowFinishWrite.Set();
            return exit;
        }).Task.Unwrap();

        WaitForDispatcherTask(closing);
        Check(closing.GetAwaiter().GetResult(), "Application exit can proceed after the note has closed");
        Check(dispatcherResponded, "dispatcher remains responsive while the close is waiting on disk");
        Check(requestsShareFlush, "repeated close requests share a single in-flight flush");
        var completedOk = saveTask.GetAwaiter().GetResult();
        store.WriteInterceptor = null;

        Check(completedOk, "in-flight save completed cleanly during window close");
        var savedOnDisk = store.Load(session.FilePath!);
        Check(savedOnDisk.Title == "Fechar durante gravação" && savedOnDisk.Checklist.Count == 1, "file on disk is valid and complete after closing during write");
    }

    private static void CloseTaskNoteAndWait(TaskNoteWindow window)
    {
        var closed = false;
        var frame = new DispatcherFrame();
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        timeout.Tick += (_, _) => frame.Continue = false;
        EventHandler onClosed = (_, _) =>
        {
            closed = true;
            frame.Continue = false;
        };

        window.Closed += onClosed;
        try
        {
            window.Close();
            if (!closed)
            {
                timeout.Start();
                Dispatcher.PushFrame(frame);
            }

            if (!closed)
                throw new TimeoutException("The task note window did not finish closing.");
        }
        finally
        {
            timeout.Stop();
            window.Closed -= onClosed;
        }
    }

    private static void Test10_SimulateWriteFailure()
    {
        var store = new TaskNoteStore(NewTestDir("t10"));
        using var session = TaskNoteSession.CreateNew(store, "Versão inicial estável");
        session.AddChecklistItem("Item salvo antes da falha");
        var path = session.Save();

        // Mutate the session and simulate an I/O failure during save.
        session.SetTitle("Título editado pendente");
        session.SetNotes("Anotação importante que não pode ser perdida");
        store.WriteInterceptor = (_, _) => throw new IOException("Disco cheio simulado");

        var saved = session.TrySave(out var error);
        store.WriteInterceptor = null;

        Check(!saved && error != null && error.Contains("Disco cheio simulado"), "TrySave reports simulated write failure");
        Check(session.SaveState == TaskNoteSaveState.Failed && session.SaveStateText == "Falha ao salvar", "SaveState transitions to Failed");
        Check(session.IsDirty, "session remains dirty when save fails");
        Check(session.Document.Title == "Título editado pendente" && session.Document.Notes == "Anotação importante que não pode ser perdida", "pending changes are preserved in memory");

        var diskDoc = store.Load(path);
        Check(diskDoc.Title == "Versão inicial estável" && string.IsNullOrEmpty(diskDoc.Notes), "original file on disk was NOT corrupted or truncated by failed write");
    }

    private static void Test11_RecoverPendingChanges()
    {
        var store = new TaskNoteStore(NewTestDir("t11"));
        Guid noteId;
        string path;

        using (var session = TaskNoteSession.CreateNew(store, "Nota original"))
        {
            noteId = session.Document.Id;
            path = session.Save();

            // User makes edits, then save fails and session is disposed (simulating unexpected close after failure).
            session.SetTitle("Nota com alterações pendentes para recuperação");
            session.AddChecklistItem("Item recuperado após falha");
            session.SetNotes("Conteúdo recuperado com sucesso");

            store.WriteInterceptor = (_, _) => throw new IOException("Falha de escrita antes de encerrar");
            session.TrySave(out _);
            store.WriteInterceptor = null;
        }

        // Reopen the note from disk: disk still has "Nota original", but recovery snapshot has the pending changes.
        using var reopened = TaskNoteSession.OpenShared(path, store);
        Check(reopened.Document.Title == "Nota original", "disk document loaded initially");
        Check(reopened.HasPendingRecovery && reopened.PendingRecoveryDocument != null, "reopened session detects pending recovery snapshot");
        Check(reopened.PendingRecoveryDocument!.Title == "Nota com alterações pendentes para recuperação", "recovery snapshot holds the exact unsaved edits");

        Check(reopened.RecoverPendingChanges(), "RecoverPendingChanges applies recovery snapshot");
        Check(!reopened.HasPendingRecovery && reopened.IsDirty, "recovered state is active and marked dirty");
        Check(reopened.Document.Title == "Nota com alterações pendentes para recuperação" &&
              reopened.Document.Checklist.Count == 1 &&
              reopened.Document.Notes == "Conteúdo recuperado com sucesso",
              "all pending changes restored into session");

        reopened.Save();
        Check(!reopened.IsDirty && reopened.SaveState == TaskNoteSaveState.Saved, "recovered changes saved to disk");
        Check(store.TryLoadRecovery(noteId) == null, "recovery snapshot cleaned up after successful save");
    }

    private static void Test12_OpenSameNoteInMultipleWindows()
    {
        var dir = NewTestDir("t12");
        var store = new TaskNoteStore(dir);
        var prefsStore = new TaskNotePreferencesStore(Path.Combine(dir, "prefs.json"));

        using var baseSession = TaskNoteSession.CreateNew(store, "Nota compartilhada entre janelas");
        var path = baseSession.Save();

        var session1 = TaskNoteSession.OpenShared(path, store);
        var session2 = TaskNoteSession.OpenShared(path, store);
        Check(ReferenceEquals(session1, session2), "OpenShared returns the exact same TaskNoteSession instance for the same note");

        var window1 = new TaskNoteWindow(session1, prefsStore) { AutosaveEnabled = false };
        var window2 = new TaskNoteWindow(session2, prefsStore) { AutosaveEnabled = false };

        Check(session1.AttachedViewCount == 2, "session tracks both attached windows");

        var added = session1.AddChecklistItem("Adicionado na Janela 1");
        session1.SetNotes("Editado na Janela 1");

        Check(window2.Session.Document.Checklist.Count == 1 &&
              window2.Session.Document.Checklist[0].Id == added.Id &&
              window2.Session.Document.Notes == "Editado na Janela 1",
              "Window 2 sees edits made in Window 1 immediately without conflict");

        CloseTaskNoteAndWait(window1);
        CloseTaskNoteAndWait(window2);
    }

    private static void Test13_PreventSilentOverwrite()
    {
        var store = new TaskNoteStore(NewTestDir("t13"));
        using var initial = TaskNoteSession.CreateNew(store, "Concorrência de arquivos");
        var path = initial.Save();

        // Simulate two independent sessions opened on the same file.
        using var sessionA = TaskNoteSession.LoadIsolated(path, store);
        using var sessionB = TaskNoteSession.LoadIsolated(path, store);

        sessionA.SetNotes("Alteração salva pela Sessão A");
        sessionA.Save();

        sessionB.SetNotes("Alteração concorrente da Sessão B");
        var threwConcurrency = false;
        try
        {
            sessionB.Save();
        }
        catch (TaskNoteConcurrencyException)
        {
            threwConcurrency = true;
        }

        Check(threwConcurrency, "saving stale isolated session throws TaskNoteConcurrencyException instead of silently overwriting");
        Check(sessionB.HasExternalConflict && sessionB.SaveState == TaskNoteSaveState.Failed, "sessionB flags HasExternalConflict and Failed state");

        var onDisk = store.Load(path);
        Check(onDisk.Notes == "Alteração salva pela Sessão A", "Session A's saved changes on disk were NOT silently overwritten");

        // Verify Session B can reload from disk while keeping its previous attempt in Undo history.
        sessionB.ReloadFromDisk();
        Check(!sessionB.HasExternalConflict && sessionB.Document.Notes == "Alteração salva pela Sessão A", "ReloadFromDisk synchronizes with disk version");
        Check(sessionB.CanUndo, "Session B's pre-reload edits remain available in undo stack");
    }

    private static void Test14_RestorePositionAfterResolutionChange()
    {
        var dir = NewTestDir("t14");
        var prefsStore = new TaskNotePreferencesStore(Path.Combine(dir, "prefs.json"));
        var noteId = Guid.NewGuid();

        // Saved when user had a second 4K monitor to the right (X=2800, Y=1100, Size=600x750).
        prefsStore.Save(new TaskNoteWindowPreferences
        {
            NoteId = noteId,
            Left = 2800,
            Top = 1100,
            Width = 600,
            Height = 750,
            ExpandedWidth = 600,
            ExpandedHeight = 750,
            Opacity = 0.85,
            IsTopmost = true,
            IsCompact = false
        });

        var loadedPrefs = prefsStore.Load(noteId);

        // Now monitor 2 is disconnected and resolution decreased to 1366x768.
        var smallerScreen = new Rect(0, 0, 1366, 768);
        var smallerWorkArea = new Rect(0, 0, 1366, 728);
        var restored = TaskNotePreferencesStore.RestoreBoundsWithinScreen(loadedPrefs, smallerScreen, smallerWorkArea);

        Check(restored.Left >= smallerScreen.Left &&
              restored.Top >= smallerScreen.Top &&
              restored.Right <= smallerScreen.Right &&
              restored.Bottom <= smallerScreen.Bottom,
              "restored window bounds fit completely inside the new smaller 1366x768 resolution");

        // Also test negative off-screen coordinates and oversized window dimensions.
        var offscreenPrefs = loadedPrefs with
        {
            Left = -1500,
            Top = -900,
            ExpandedWidth = 3000,
            ExpandedHeight = 2000
        };
        var clampedOffscreen = TaskNotePreferencesStore.RestoreBoundsWithinScreen(offscreenPrefs, smallerScreen, smallerWorkArea);
        Check(clampedOffscreen.Left == 0 && clampedOffscreen.Top == 0 &&
              clampedOffscreen.Width == 1366 && clampedOffscreen.Height == 768,
              "offscreen negative coordinates and oversized dimensions are clamped to visible screen");
    }

    private static void Test15_OpenInvalidFilesWithoutDestroyingThem()
    {
        var dir = NewTestDir("t15");
        var store = new TaskNoteStore(dir);

        var corruptedPath = Path.Combine(dir, "corrompido.manote");
        var rawCorruptedContent = "{ \"schemaVersion\": 1, \"title\": \"JSON truncado...";
        File.WriteAllText(corruptedPath, rawCorruptedContent, Encoding.UTF8);

        var unknownFieldPath = Path.Combine(dir, "campo_desconhecido.manote");
        var rawUnknownField = """
        {
          "schemaVersion": 1,
          "id": "6c4e9f52-55a4-4f21-9b30-2a1d7c499111",
          "title": "Nota com campo extra",
          "status": "todo",
          "description": "",
          "checklist": [],
          "notes": "",
          "executionLog": [],
          "createdAt": "2026-11-19T14:00:00Z",
          "updatedAt": "2026-11-19T14:00:00Z",
          "completedAt": null,
          "unexpectedField": true
        }
        """;
        File.WriteAllText(unknownFieldPath, rawUnknownField, Encoding.UTF8);

        var rejectedCorrupted = false;
        try { store.Load(corruptedPath); }
        catch (InvalidDataException) { rejectedCorrupted = true; }
        Check(rejectedCorrupted, "corrupted JSON is rejected with InvalidDataException");
        Check(File.Exists(corruptedPath) && File.ReadAllText(corruptedPath, Encoding.UTF8) == rawCorruptedContent,
              "corrupted .manote file is preserved intact without deletion or modification");

        var rejectedUnknown = false;
        try { store.Load(unknownFieldPath); }
        catch (InvalidDataException) { rejectedUnknown = true; }
        Check(rejectedUnknown, "unmapped JSON field is rejected with InvalidDataException");
        Check(File.Exists(unknownFieldPath) && File.ReadAllText(unknownFieldPath, Encoding.UTF8) == rawUnknownField,
              "invalid .manote file with unknown field is preserved intact");

        // Verify LoadAll isolates invalid files while loading valid ones.
        var validNote = TaskNoteDocument.Create("Nota válida na mesma pasta");
        store.Save(validNote);
        var (notes, unreadable) = store.LoadAll();
        Check(notes.Count == 1 && notes[0].Document.Id == validNote.Id && unreadable.Count == 2,
              "LoadAll returns valid notes and reports unreadable files without deleting them");

        // Verify TaskNoteSession refuses to automatically overwrite an invalid file on disk.
        using var session = TaskNoteSession.CreateNew(store, "Tentativa sobre arquivo inválido");
        var overwriteSaved = session.TrySave(out _, path: corruptedPath, forceOverwrite: false);
        Check(!overwriteSaved && File.ReadAllText(corruptedPath, Encoding.UTF8) == rawCorruptedContent,
              "session refuses to overwrite an existing invalid .manote file automatically");
    }

    private static void Test16_ValidateFormatCompatibility()
    {
        var dir = NewTestDir("t16");
        var store = new TaskNoteStore(dir);

        // Validate exact schema structure from specification Section 3.
        var sampleJson = """
        {
          "schemaVersion": 1,
          "id": "2c5f4e88-9b34-4c1a-8e33-91b7c5432101",
          "title": "Implementar autenticação",
          "status": "in_progress",
          "description": "Preparar o acesso à aplicação.",
          "checklist": [
            { "id": "a1111111-1111-1111-1111-111111111111", "text": "Criar formulário de login", "done": true },
            { "id": "b2222222-2222-2222-2222-222222222222", "text": "Tratar erros de autenticação", "done": false }
          ],
          "notes": "Validar também o comportamento sem conexão.",
          "executionLog": [],
          "createdAt": "2026-11-19T14:00:00Z",
          "updatedAt": "2026-11-19T15:30:00Z",
          "completedAt": null
        }
        """;

        var samplePath = Path.Combine(dir, "spec_sample.manote");
        File.WriteAllText(samplePath, sampleJson, Encoding.UTF8);

        var loaded = store.Load(samplePath);
        Check(loaded.SchemaVersion == 1 &&
              loaded.Title == "Implementar autenticação" &&
              loaded.Status == TaskNoteStatus.InProgress &&
              loaded.Checklist.Count == 2 &&
              loaded.Checklist[0].Done &&
              !loaded.Checklist[1].Done &&
              loaded.Notes == "Validar também o comportamento sem conexão." &&
              loaded.CompletedAt == null,
              "specification JSON schema deserializes accurately");

        var reserialized = TaskNoteStore.Serialize(loaded);
        using var jsonDoc = JsonDocument.Parse(reserialized);
        var root = jsonDoc.RootElement;
        Check(root.GetProperty("schemaVersion").GetInt32() == 1 &&
              root.GetProperty("status").GetString() == "in_progress" &&
              !root.TryGetProperty("progressText", out _) &&
              !root.TryGetProperty("completedChecklistCount", out _),
              "serialized .manote uses snake_case status and excludes computed UI properties");

        // Unsupported future version is rejected and preserved untouched.
        var futureJson = sampleJson.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 99");
        var futurePath = Path.Combine(dir, "future_v99.manote");
        File.WriteAllText(futurePath, futureJson, Encoding.UTF8);

        var rejectedFuture = false;
        try { store.Load(futurePath); }
        catch (InvalidDataException) { rejectedFuture = true; }
        Check(rejectedFuture && File.ReadAllText(futurePath, Encoding.UTF8) == futureJson,
              "unsupported schemaVersion 99 is rejected and preserved without modification");
    }

    private static void Test17_ComplementaryFeaturesAndEditorConversion()
    {
        var dir = NewTestDir("t17");
        var store = new TaskNoteStore(dir);
        var prefsStore = new TaskNotePreferencesStore(Path.Combine(dir, "prefs.json"));

        // 1. Text conversion rule: 100% of text preserved in Notes, 0 items auto-created in Checklist.
        var originalCodeAndText = "Linha 1: Revisar contrato HTTP.\n- [ ] Isso parece item mas é texto original\n    if (x > 0) {\n        return true;\n    }";
        var convertedDoc = TaskNoteDocument.FromTextContent("Contrato HTTP", originalCodeAndText);
        Check(convertedDoc.Notes == originalCodeAndText && convertedDoc.Checklist.Count == 0,
              "converting text document preserves 100% of original text in Notes and does not create checklist items");

        // 2. Compact vs Expanded mode and Topmost on the same TaskNoteWindow.
        using var session = new TaskNoteSession(store, convertedDoc);
        var item1 = session.AddChecklistItem("Validar cabeçalhos");
        var item2 = session.AddChecklistItem("Testar timeout");
        session.SetChecklistItemDone(item1.Id, true);
        var logEntry = session.AddExecutionLogEntry("Teste de carga concluído com sucesso");

        // Verify normal editing does not modify ExecutionLog retroactively.
        session.SetNotes(originalCodeAndText + "\nObservação adicional.");
        Check(session.Document.ExecutionLog.Count == 1 &&
              session.Document.ExecutionLog[0].Id == logEntry.Id &&
              session.Document.ExecutionLog[0].Text == "Teste de carga concluído com sucesso",
              "editing notes does not alter existing ExecutionLog entries");

        var window = new TaskNoteWindow(session, prefsStore) { AutosaveEnabled = false };
        Check(!window.IsCompactMode && window.AnnotationsComponent.Visibility == Visibility.Visible,
              "window starts in Expanded mode with Annotations visible");

        window.SetCompactMode(true);
        Check(window.IsCompactMode &&
              window.ChecklistComponent.Visibility == Visibility.Visible &&
              window.AnnotationsComponent.Visibility == Visibility.Collapsed &&
              window.ExecutionLogComponent.Visibility == Visibility.Collapsed,
              "Compact mode hides Annotations and ExecutionLog while keeping Checklist in the same window");

        window.SetCompactMode(false);
        Check(!window.IsCompactMode &&
              window.AnnotationsComponent.Visibility == Visibility.Visible &&
              window.ExecutionLogComponent.Visibility == Visibility.Visible,
              "Expanded mode restores Annotations and ExecutionLog in the same window");

        window.SetWindowTopmost(false);
        Check(!window.Topmost && !prefsStore.Load(session.Document.Id).IsTopmost, "Topmost toggle updates window and local preferences");
        window.SetWindowTopmost(true);
        Check(window.Topmost && prefsStore.Load(session.Document.Id).IsTopmost, "Topmost re-enabled and persisted locally");
        CloseTaskNoteAndWait(window);

        // 3. Markdown export (- [ ] and - [x], annotations and execution log).
        var markdown = TaskNoteStore.ExportMarkdown(session.Document);
        Check(markdown.Contains("- [x] Validar cabeçalhos", StringComparison.Ordinal) &&
              markdown.Contains("- [ ] Testar timeout", StringComparison.Ordinal) &&
              markdown.Contains("Observação adicional.", StringComparison.Ordinal) &&
              markdown.Contains("Teste de carga concluído com sucesso", StringComparison.Ordinal),
              "Markdown export includes - [x], - [ ], annotations and execution log entries");

        // 4. Search and Status Filters in TaskNotesListWindow.
        var noteTodo = TaskNoteDocument.Create("Migrar banco de dados", "PostgreSQL", "Ajustar índices");
        var noteInProgress = session.Document with { Status = TaskNoteStatus.InProgress, UpdatedAt = DateTimeOffset.UtcNow };
        var noteCompleted = TaskNoteDocument.Create("Publicar release", "Versão 1.2", "Build assinado") with
        {
            Status = TaskNoteStatus.Completed,
            CompletedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        store.Save(noteTodo);
        store.Save(noteInProgress);
        store.Save(noteCompleted);

        var (allNotes, _) = store.LoadAll();
        Check(allNotes.Count == 3, "store loads all 3 saved notes");
        var onlyCompleted = TaskNotesListWindow.FilterEntries(allNotes, searchQuery: null, statusFilter: TaskNoteStatus.Completed);
        Check(onlyCompleted.Count == 1 && onlyCompleted[0].Document.Id == noteCompleted.Id, "status filter isolates Completed notes");

        var bySearch = TaskNotesListWindow.FilterEntries(allNotes, searchQuery: "PostgreSQL", statusFilter: null);
        Check(bySearch.Count == 1 && bySearch[0].Document.Id == noteTodo.Id, "search query matches note content");

        // 5. Verify selecting a created task in TaskNotesListWindow displays all of its details (Title, Description, Status, Checklist, Notes, ExecutionLog).
        var listWindow = new TaskNotesListWindow(store, prefsStore);
        WaitForDispatcherTask(listWindow.RefreshNotesAsync());
        listWindow.SelectNoteById(session.Document.Id);
        Check(listWindow.DetailTitleText.Text == session.Document.Title &&
              listWindow.DetailDescriptionText.Text.Length > 0 &&
              listWindow.DetailChecklistPanel.Children.Count == 2 &&
              listWindow.DetailNotesText.Text.Contains("Observação adicional.", StringComparison.Ordinal) &&
              listWindow.DetailExecutionLogPanel.Children.Count == 1,
              "selecting a task in TaskNotesListWindow shows all of its details (title, description, checklist, notes and execution log)");
        listWindow.Close();
    }

    private static void Test18_ImageIntegrationAndBidirectionalStepSync()
    {
        var dir = NewTestDir("t18");
        var store = new TaskNoteStore(dir);
        var prefsStore = new TaskNotePreferencesStore(Path.Combine(dir, "prefs.json"));

        using var noteSession = TaskNoteSession.CreateNew(store, "Fluxo de Autenticação Visual", "Documentar telas e etapas do login.");
        var step1 = noteSession.AddChecklistItem(
            text: "Validar campos do formulário de login",
            code: "LOGIN-01",
            description: "Conferir máscara de e-mail e bloqueio de botão",
            color: "#22C55E");

        // Long text (> 80 chars) and long description (> 240 chars) to test safe normalization in ImageFiles.Validate while preserving full text in .manote.
        var longTitle = new string('A', 95) + " — Etapa longa";
        var longDesc = new string('B', 260) + " — Descrição extensa";
        var step2 = noteSession.AddChecklistItem(
            text: longTitle,
            code: "",
            description: longDesc,
            color: "#0EA5E9");

        // 1. Open in Image Editor (Page1Window) focused on step1.
        var editorWindow = TaskNoteImageBridge.OpenInImageEditor(noteSession, focusedStepId: step1.Id);
        var imageSession = editorWindow.Session;

        Check(noteSession.Document.Images.Count == 1, "opening in Image Editor creates and registers a TaskNoteImageLink");
        var imageLink = noteSession.Document.Images[0];
        Check(File.Exists(imageLink.FilePath), "linked .maimage file is persisted on disk");

        Check(imageSession.Document.Steps.Count == 2, "both checklist items are projected as ImageSteps in the ImageDocument");
        Check(imageSession.Document.Steps[0].Id == step1.Id.ToString("N") &&
              imageSession.Document.Steps[0].Code == "LOGIN-01" &&
              imageSession.Document.Steps[0].Description == "Conferir máscara de e-mail e bloqueio de botão" &&
              imageSession.Document.Steps[0].Color == "#22C55E",
              "step 1 preserves 1:1 Id, Code, Description and Color");
        Check(imageSession.Document.Steps[1].Id == step2.Id.ToString("N") &&
              imageSession.Document.Steps[1].Code == "PASSO-02" &&
              imageSession.Document.Steps[1].Name.Length <= 80 &&
              imageSession.Document.Steps[1].Description.Length <= 240,
              "step 2 auto-generates unique code and truncates Name/Description to ImageFiles limits");
        Check(imageSession.ActiveStepId == step1.Id.ToString("N"), "focusedStepId is set as ActiveStepId in ImageEditorSession");

        // 2. Open the same linked image in FloatingCanvasWindow and verify shared session and step selector.
        var canvasWindow = TaskNoteImageBridge.OpenInFloatingCanvas(noteSession, imageLink.Id, focusedStepId: step2.Id);
        Check(ReferenceEquals(canvasWindow.Session, editorWindow.Session),
              "Page1Window and FloatingCanvasWindow share the exact same ImageEditorSession for the linked task image");
        Check(canvasWindow.Session.ActiveStepId == step2.Id.ToString("N"),
              "opening in FloatingCanvasWindow updates the shared ActiveStepId");
        Check(canvasWindow.ActiveStepCombo.Items.Count == 3,
              "FloatingCanvasWindow step selector contains free-edit option plus the 2 synced task steps");

        // 3. Bidirectional sync (Image -> TaskNote): create a new step and draw a tracked layer in the Image Editor.
        var newImageStep = new ImageStep
        {
            Id = Guid.NewGuid().ToString("N"),
            Code = "API-03",
            Name = "Inspecionar token JWT",
            Description = "Destacar header Authorization no payload",
            Color = "#A855F7"
        };
        imageSession.Document.Steps.Add(newImageStep);
        imageSession.Document.Items.Add(new ImageItem
        {
            Kind = "Rectangle",
            X = 40,
            Y = 40,
            Width = 240,
            Height = 120,
            Color = newImageStep.Color,
            Fill = newImageStep.Color,
            Opacity = 0.2,
            StepId = newImageStep.Id
        });
        imageSession.Commit();
        imageSession.NotifyChanged(editorWindow);

        Check(noteSession.Document.Checklist.Count == 3,
              "creating a step in Image Editor automatically adds a corresponding item to TaskNoteSession.Checklist");
        var syncedStep3 = noteSession.Document.Checklist[2];
        Check(syncedStep3.Id == Guid.Parse(newImageStep.Id) &&
              syncedStep3.Code == "API-03" &&
              syncedStep3.Text == "Inspecionar token JWT" &&
              syncedStep3.Description == "Destacar header Authorization no payload" &&
              syncedStep3.Color == "#A855F7",
              "synced checklist item in TaskNote matches Code, Name, Description, Color and Id from ImageStep");
        Check(noteSession.Document.Checklist[1].Text == longTitle &&
              noteSession.Document.Checklist[1].Description == longDesc,
              "long title (>80) and long description (>240) in TaskNote are NOT truncated back when syncing from Image Editor");
        Check(noteSession.Document.Images[0].LayerCount == 1,
              "TaskNoteImageLink metadata updates LayerCount when layers are drawn in the image editor");

        // 4. Bidirectional sync (TaskNote -> Image Editor & Floating Canvas): add a 4th item in TaskNoteSession.
        var step4 = noteSession.AddChecklistItem(
            text: "Registrar log de auditoria",
            code: "AUDIT-04",
            description: "Confirmar gravação do evento de login",
            color: "#F59E0B");

        Check(imageSession.Document.Steps.Count == 4 &&
              imageSession.Document.Steps[3].Id == step4.Id.ToString("N") &&
              imageSession.Document.Steps[3].Code == "AUDIT-04" &&
              imageSession.Document.Steps[3].Description == "Confirmar gravação do evento de login",
              "adding a checklist item in TaskNoteSession immediately updates ImageDocument.Steps");

        // 5. Render thumbnail, save .manote, and verify TaskNotesListWindow displays linked images and step descriptions.
        var thumb = TaskNoteImageBridge.RenderThumbnail(noteSession.Document.Images[0]);
        Check(thumb != null && thumb.PixelWidth > 0 && thumb.PixelHeight > 0,
              "RenderThumbnail renders a valid BitmapSource preview of the linked .maimage with step tracking");

        var savedNotePath = noteSession.Save();
        var reloadedNote = store.Load(savedNotePath);
        Check(reloadedNote.Images.Count == 1 &&
              reloadedNote.Checklist.Count == 4 &&
              reloadedNote.Checklist[2].Code == "API-03" &&
              reloadedNote.Checklist[2].Description == "Destacar header Authorization no payload",
              "reloaded .manote preserves Images collection and enriched Checklist step fields");

        var noteWindow = new TaskNoteWindow(noteSession, prefsStore) { AutosaveEnabled = false };
        Check(noteWindow.ImagesComponent.ImagesHostPanel.Children.Count == 1,
              "TaskNoteWindow ImagesComponent renders the linked image card");

        var listWindow = new TaskNotesListWindow(store, prefsStore);
        WaitForDispatcherTask(listWindow.RefreshNotesAsync());
        listWindow.SelectNoteById(noteSession.Document.Id);
        Check(listWindow.DetailImagesPanel.Children.Count == 1 &&
              listWindow.DetailChecklistPanel.Children.Count == 4,
              "TaskNotesListWindow details panel displays linked images and all 4 synced steps");

        listWindow.Close();
        CloseTaskNoteAndWait(noteWindow);
        canvasWindow.Close();
        editorWindow.Close();
    }

    private static void Test19_CSharpLogToJsonAndObjectInitializers()
    {
        // 1. Validate NoteLanguages registration for C#LogTOJSON.
        var lang = NoteLanguages.Get("C#LogTOJSON");
        Check(lang.Id == "C#LogTOJSON" && lang.Extension == "json" && lang.Highlighting == "C#" && lang.CanValidate,
              "C#LogTOJSON language is registered with .json extension and C# syntax highlighting");

        // 2. Test linear C#/ORM entity log conversion to C# Object Initializers following all strict rules.
        var rawLog = """
            [2026-11-19 14:32:10] [INF] Pedido { Id = 1042, Codigo = "PED-2026-009", DataCriacao = 19/11/2026 14:30:00, Ativo = True, Observacao = null, ValorTotal = 350.75, ClienteNav = Castle.Proxies.ClienteProxy, UsuarioAuditoria = System.Data.Entity.DynamicProxies.Usuario_5F3A1B2C3D4E }
            EnderecoEntrega { Id = 88, Logradouro = "Av. Paulista", Numero = 1000, Complemento = , Padrao = False }
            List<ItemPedido> itens = [ { Id = 1, Nome = "Exemplo", Quantidade = 2, Preco = 150.00 }, { Id = 2, Nome = "Cabo HDMI", Quantidade = 1, Preco = 50.75 } ]
            """;

        var formattedCSharp = CSharpLogFormatter.FormatToCSharp(rawLog);

        Check(formattedCSharp.Contains("Pedido pedido = new Pedido\r\n{\r\n", StringComparison.Ordinal) ||
              formattedCSharp.Contains("Pedido pedido = new Pedido\n{\n", StringComparison.Ordinal),
              "formats entity header using 'NomeDaClasse objeto = new NomeDaClasse'");
        Check(formattedCSharp.Contains("    Id = 1042,", StringComparison.Ordinal) &&
              formattedCSharp.Contains("    Codigo = \"PED-2026-009\",", StringComparison.Ordinal) &&
              formattedCSharp.Contains("    DataCriacao = DateTime.Parse(\"19/11/2026 14:30:00\"),", StringComparison.Ordinal) &&
              formattedCSharp.Contains("    Ativo = true,", StringComparison.Ordinal) &&
              formattedCSharp.Contains("    Observacao = null,", StringComparison.Ordinal) &&
              formattedCSharp.Contains("    ValorTotal = 350.75,", StringComparison.Ordinal) &&
              formattedCSharp.Contains("    ClienteNav = \"Castle.Proxies.ClienteProxy\",", StringComparison.Ordinal) &&
              formattedCSharp.Contains("    UsuarioAuditoria = \"System.Data.Entity.DynamicProxies.Usuario_5F3A1B2C3D4E\"", StringComparison.Ordinal),
              "preserves all properties with 4-space indentation, DateTime.Parse, booleans, null, numbers, strings and descriptive proxies");

        Check(formattedCSharp.Contains("EnderecoEntrega enderecoEntrega = new EnderecoEntrega", StringComparison.Ordinal) &&
              formattedCSharp.Contains("    Complemento = null,", StringComparison.Ordinal) &&
              formattedCSharp.Contains("    Padrao = false", StringComparison.Ordinal),
              "separates second entity into its own independent C# block and represents empty value as null");

        Check(formattedCSharp.Contains("List<ItemPedido> itens = new()", StringComparison.Ordinal) &&
              formattedCSharp.Contains("    new() { Id = 1, Nome = \"Exemplo\", Quantidade = 2, Preco = 150.00 },", StringComparison.Ordinal) &&
              formattedCSharp.Contains("    new() { Id = 2, Nome = \"Cabo HDMI\", Quantidade = 1, Preco = 50.75 }", StringComparison.Ordinal),
              "formats entity lists using 'List<T> nome = new()' with one 'new() { ... }' record per line");

        // 3. Test NoteFormatter.FormatAsync with C#LogTOJSON.
        var asyncFormatted = NoteFormatter.FormatAsync(rawLog, "C#LogTOJSON", 4, CancellationToken.None).GetAwaiter().GetResult();
        Check(asyncFormatted == formattedCSharp, "NoteFormatter.FormatAsync routes C#LogTOJSON to CSharpLogFormatter");

        // 4. Test conversion of the same unformatted log text to valid structured JSON.
        var formattedJson = CSharpLogFormatter.FormatToJson(rawLog);
        using var parsedDoc = JsonDocument.Parse(formattedJson);
        Check(parsedDoc.RootElement.ValueKind == JsonValueKind.Array && parsedDoc.RootElement.GetArrayLength() == 3,
              "FormatToJson converts multi-entity linear log into valid indented JSON array");

        var firstEntityJson = parsedDoc.RootElement[0];
        Check(firstEntityJson.GetProperty("$type").GetString() == "Pedido" &&
              firstEntityJson.GetProperty("Id").GetInt64() == 1042 &&
              firstEntityJson.GetProperty("Codigo").GetString() == "PED-2026-009" &&
              firstEntityJson.GetProperty("DataCriacao").GetString() == "19/11/2026 14:30:00" &&
              firstEntityJson.GetProperty("Ativo").GetBoolean() &&
              firstEntityJson.GetProperty("Observacao").ValueKind == JsonValueKind.Null &&
              firstEntityJson.GetProperty("ClienteNav").GetString() == "Castle.Proxies.ClienteProxy",
              "JSON output preserves all original property names, IDs, dates, booleans, nulls and proxy strings");

        // 5. Test ConsoleWindow button actions (FormatLogToCSharp and FormatTxtToJson).
        var console = new ConsoleWindow();
        console.DocumentText = rawLog;
        var csResult = console.FormatLogToCSharp();
        Check(csResult.Contains("Pedido pedido = new Pedido", StringComparison.Ordinal) &&
              console.DocumentText == csResult &&
              console.CurrentLanguage == "C#LogTOJSON",
              "ConsoleWindow.FormatLogToCSharp formats editor text into C# Object Initializers and selects C#LogTOJSON");

        console.DocumentText = rawLog;
        var jsonResult = console.FormatTxtToJson();
        using var consoleJsonDoc = JsonDocument.Parse(jsonResult);
        Check(consoleJsonDoc.RootElement.ValueKind == JsonValueKind.Array &&
              console.DocumentText == jsonResult &&
              console.CurrentLanguage == "C#LogTOJSON",
              "ConsoleWindow.FormatTxtToJson formats editor text into valid indented JSON and selects C#LogTOJSON");
        console.Close();
    }

    private static void Test20_TxtToMarkdownTechnicalReportAndFolding()
    {
        var lang = NoteLanguages.Get("TXTToMarkdown");
        Check(lang.Id == "TXTToMarkdown" && lang.Extension == "md" && lang.Highlighting == "MarkDown" && lang.CanValidate,
              "TXTToMarkdown language is registered with .md extension and MarkDown syntax highlighting");

        var referenceReportTxt = """
            Relatório Técnico — Regra de Exibição de Variações em Contratos Encerrados
            Endpoint: GET /gestaoenergia/api/longo-prazo/listar?listarContrato=1
            Data: 2025-11-19
            Objetivo: Documentar o comportamento atual do backend para abertura de chamado de alinhamento de regra de negócio.

            1. Parâmetro listarContrato
            Definido pelo enum PeriodoVigenciaContratoEnum:

            Valor  Nome  Descrição
            1  Passado  Contratos encerrados
            2  Presente  Contratos vigentes
            3  Futuro  Contratos futuros
            2. Filtro aplicado pelo backend para listarContrato=1 (Passado)
            Arquivo: Api/Controllers/ContratoLongoPrazoController.cs

            _ => contratos.Contratos
                .Where(x => x.FimVigencia < DateTimeBrasilia.Now)
                .ToList()

            Copy
            csharp
            Observação crítica: o caso Passado (default _) não aplica o filtro x.Caracteristicas != null && x.Caracteristicas.Id > 0, ao contrário dos casos Presente e Futuro:

            PeriodoVigenciaContratoEnum.Presente => contratos.Contratos
                .Where(x => x.Caracteristicas != null && x.Caracteristicas.Id > 0)  // ← tem filtro
                ...
            PeriodoVigenciaContratoEnum.Futuro => contratos.Contratos
                .Where(x => x.Caracteristicas != null && x.Caracteristicas.Id > 0)  // ← tem filtro
                ...
            _ => contratos.Contratos
                .Where(x => x.FimVigencia < DateTimeBrasilia.Now)                   // ← sem filtro de características
                .ToList()

            Copy
            3. Regra de população de variacoes[]
            Arquivo: Domain/Services/Contratos/ContratoService.cs

            O campo variacoes de cada contrato é populado manualmente no service após o mapeamento AutoMapper. A lógica é:

            contratoRef.Variacoes é sempre inicializado como lista vazia

            O bloco de população só executa se contratoRef.Caracteristicas != null

            Dentro do bloco, variacaoListContrato é montado conforme o tipo do contrato:

            TipoContratoDGPrecoFixoId  IsAnual  Registros selecionados
            1 (DescontoGarantido)  true  Mes == 0 (masters anuais)
            1 (DescontoGarantido)  false / null  Mes != 0 (mensais)
            2 (PrecoFixo)  qualquer  1 registro por ano (maior Id)
            outro  qualquer  nenhum — lista fica vazia
            Para cada ano distinto em variacaoListContrato, um item é adicionado a contratoRef.Variacoes

            4. Estado atual do banco
            Resultado da query:

            SELECT c.Id, c.InicioVigencia, c.FimVigencia, COUNT(v.Id) as QtdVariacoes
            FROM ContratoNew c
            LEFT JOIN VariacoesContrato v ON v.ContratoId = c.Id
            WHERE c.FimVigencia < GETDATE()
            GROUP BY c.Id, c.InicioVigencia, c.FimVigencia
            HAVING COUNT(v.Id) > 0

            Copy
            sql
            Resultado: 0 linhas — nenhum contrato com FimVigencia < hoje possui variações cadastradas.

            O único contrato com variações (Id 5499) tem FimVigencia = 2026-02-28, portanto é classificado como Futuro, não Passado.

            5. Comportamento observado
            listarContrato=1 retorna contratos com variacoes: [] — correto dado o estado do banco

            O frontend exibe a coluna/campo de variações na tabela de contratos encerrados

            Não há dados históricos de variações para contratos já encerrados no banco

            6. Questões para alinhamento
            A exibição do campo variacoes na tabela de contratos encerrados é intencional? Se sim, qual é a regra esperada — exibir as variações que existiam na época da vigência?

            Contratos encerrados deveriam ter suas variações preservadas no banco? Atualmente não há nenhum registro de VariacoesContrato para contratos com FimVigencia < hoje.

            O filtro de Caracteristicas.Id > 0 deve ser aplicado também para Passado? Atualmente Presente e Futuro filtram contratos sem características, mas Passado não.

            Se a regra for "exibir variações de contratos encerrados", será necessário verificar se os dados históricos existem ou se precisam ser migrados/preservados.

            7. Arquivos envolvidos
            Arquivo  Responsabilidade
            Api/Controllers/ContratoLongoPrazoController.cs  Filtro por período e montagem da resposta
            Domain/Services/Contratos/ContratoService.cs  População de variacoes[] por tipo de contrato
            Domain/Extensions/Enums/PeriodoVigenciaContratoEnum.cs  Definição dos valores do enum de período
            Infra.CrossCutting/AutoMapper/Profiles/EntityToViewModel.cs  Mapeamento ContratoNew → ListarContratosInternoViewModel com Variacoes ignorado
            """;

        var md = TxtToMarkdownFormatter.FormatToMarkdown(referenceReportTxt);

        Check(md.StartsWith("# Relatório Técnico — Regra de Exibição de Variações em Contratos Encerrados", StringComparison.Ordinal),
              "formats main document title as H1 (#)");
        Check(md.Contains("> - **Endpoint:** `GET /gestaoenergia/api/longo-prazo/listar?listarContrato=1`", StringComparison.Ordinal) &&
              md.Contains("> - **Data:** `2025-11-19`", StringComparison.Ordinal) &&
              md.Contains("> - **Objetivo:** Documentar o comportamento atual do backend", StringComparison.Ordinal),
              "formats top header metadata block with bold keys and inline code");

        Check(md.Contains("## 1. Parâmetro `listarContrato`", StringComparison.Ordinal) &&
              md.Contains("## 2. Filtro aplicado pelo backend para `listarContrato=1` (Passado)", StringComparison.Ordinal) &&
              md.Contains("## 3. Regra de população de `variacoes[]`", StringComparison.Ordinal) &&
              md.Contains("## 4. Estado atual do banco", StringComparison.Ordinal) &&
              md.Contains("## 5. Comportamento observado", StringComparison.Ordinal) &&
              md.Contains("## 6. Questões para alinhamento", StringComparison.Ordinal) &&
              md.Contains("## 7. Arquivos envolvidos", StringComparison.Ordinal),
              "formats all 7 numbered sections as H2 (##) with inline technical backticks");

        Check(md.Contains("  ```csharp", StringComparison.Ordinal) &&
              md.Contains("  ```sql", StringComparison.Ordinal) &&
              !md.Contains("\nCopy\n", StringComparison.Ordinal) &&
              !md.Contains("\r\nCopy\r\n", StringComparison.Ordinal),
              "wraps C# and SQL blocks in indented code fences and strips Copy/language noise lines");

        Check(md.Contains("| Valor | Nome     | Descrição            |", StringComparison.Ordinal) &&
              md.Contains("| TipoContratoDGPrecoFixoId | IsAnual      | Registros selecionados        |", StringComparison.Ordinal) &&
              md.Contains("| `Api/Controllers/ContratoLongoPrazoController.cs`", StringComparison.Ordinal),
              "converts space-separated tables into padded, vertically aligned Markdown tables");

        Check(md.Contains("  > **⚠️ Observação crítica:**", StringComparison.Ordinal) &&
              md.Contains("  > **📌 Resultado:**", StringComparison.Ordinal),
              "converts 'Observação crítica:' and 'Resultado:' into highlighted callout blockquotes");

        Check(md.Contains("  - `contratoRef.Variacoes` é sempre inicializado como lista vazia", StringComparison.Ordinal) &&
              md.Contains("  - `listarContrato=1` retorna contratos com `variacoes: []`", StringComparison.Ordinal) &&
              md.Contains("  1. A exibição do campo", StringComparison.Ordinal) &&
              md.Contains("  4. Se a regra for", StringComparison.Ordinal),
              "formats observations as indented bullet lists and alignment questions as indented numbered lists");

        var console = new ConsoleWindow();
        console.DocumentText = referenceReportTxt;
        var editorMd = console.FormatTxtToMarkdown();
        Check(editorMd == md &&
              console.CurrentLanguage == "TXTToMarkdown" &&
              console.FoldingCount >= 11,
              "ConsoleWindow.FormatTxtToMarkdown formats text, selects TXTToMarkdown and creates collapsible fold regions for header, 7 sections, 3 tables and 3 code blocks");
        console.Close();
    }

    private static void Test21_DefaultRichPasteAcrossTextEditors()
    {
        // 1. ClipboardHtml.Render: nested blocks, white-space: pre, rgba, lists, and tables.
        var nestedHtml = "<div><div><p>Primeiro parágrafo</p></div></div>";
        var nestedDoc = ClipboardHtml.Render(nestedHtml);
        var nestedPlain = RichClipboardPaste.ExtractPlainText(nestedDoc);
        Check(nestedDoc.Blocks.Count == 1 && nestedPlain == "Primeiro parágrafo",
              "ClipboardHtml.Render avoids phantom leading blank lines on nested wrapper blocks");

        var codeHtml = "<div style=\"white-space: pre; color: rgba(86, 204, 242, 0.9)\">  if (x &gt; 0)\n    return x;</div>";
        var codeDoc = ClipboardHtml.Render(codeHtml);
        var codePlain = RichClipboardPaste.ExtractPlainText(codeDoc);
        Check(codePlain.Contains("  if (x > 0)", StringComparison.Ordinal) &&
              codePlain.Contains("    return x;", StringComparison.Ordinal),
              "ClipboardHtml.Render preserves indentation inside CSS white-space: pre blocks");

        var structuredHtml = """
            <ul><li>Item A</li><li>Item B</li></ul>
            <ol><li>Passo 1</li><li>Passo 2</li></ol>
            <table><tr><th>Coluna</th><th>Valor</th></tr><tr><td>Ok</td><td>10</td></tr></table>
            """;
        var structuredDoc = ClipboardHtml.Render(structuredHtml);
        var lists = structuredDoc.Blocks.OfType<List>().ToList();
        var tables = structuredDoc.Blocks.OfType<Table>().ToList();
        Check(lists.Count == 2 &&
              lists[0].MarkerStyle == TextMarkerStyle.Disc &&
              lists[1].MarkerStyle == TextMarkerStyle.Decimal &&
              tables.Count == 1 &&
              tables[0].RowGroups[0].Rows.Count == 2,
              "ClipboardHtml.Render builds real WPF List (ul/ol) and Table blocks");

        // 2. RichClipboardPaste.EnsureReadableContrast: dark-on-dark cleared, intentional colors & bg blocks kept.
        var contrastDoc = new FlowDocument();
        var p = new Paragraph();
        var darkText = new Run("Escuro") { Foreground = Brushes.Black };
        var cyanText = new Run("Ciano") { Foreground = new SolidColorBrush(Color.FromRgb(86, 204, 242)) };
        var badgeText = new Run("Badge")
        {
            Foreground = Brushes.Black,
            Background = Brushes.White
        };
        p.Inlines.Add(darkText);
        p.Inlines.Add(cyanText);
        p.Inlines.Add(badgeText);
        contrastDoc.Blocks.Add(p);

        RichClipboardPaste.EnsureReadableContrast(contrastDoc, Color.FromRgb(11, 17, 32));
        Check(darkText.ReadLocalValue(TextElement.ForegroundProperty) == DependencyProperty.UnsetValue &&
              cyanText.ReadLocalValue(TextElement.ForegroundProperty) != DependencyProperty.UnsetValue &&
              badgeText.ReadLocalValue(TextElement.ForegroundProperty) != DependencyProperty.UnsetValue,
              "EnsureReadableContrast clears low-contrast foreground on dark surface while preserving readable colors and explicit background blocks");

        // 3. ConsoleWindow: regular paste preserves TXT and the explicit HTML action enables rich text.
        var console = new ConsoleWindow();
        Check(console.CurrentLanguage == "TXT" && !console.IsRichTextMode,
              "ConsoleWindow starts in plain TXT mode");

        var htmlFragment = "<!--StartFragment--><p><b>Título</b> e <span style=\"color: rgba(255, 100, 100, 1)\">destaque</span></p><!--EndFragment-->";
        var htmlData = new DataObject();
        htmlData.SetData(DataFormats.Html, htmlFragment);
        htmlData.SetData(DataFormats.UnicodeText, "Título e destaque");

        Check(console.TryPasteDataObject(htmlData) && !console.IsRichTextMode &&
              console.DocumentText.Contains("Título e destaque", StringComparison.Ordinal),
              "ConsoleWindow pastes plain text from HTML clipboard data on regular TXT paste");
        console.DocumentText = "";
        var pastedInConsole = console.PasteHtmlRich(htmlData);
        Check(pastedInConsole &&
              console.IsRichTextMode &&
              console.CurrentLanguage == "TXT" &&
              console.DocumentText.Contains("Título e destaque", StringComparison.Ordinal),
              "ConsoleWindow enters rich mode through the explicit HTML action without applying external formatters");

        var convertedSession = console.ConvertCurrentDocumentToTaskNoteSession();
        Check(!string.IsNullOrWhiteSpace(convertedSession.Document.NotesRtf) &&
              convertedSession.Document.Notes.Contains("Título e destaque", StringComparison.Ordinal),
              "ConsoleWindow.ConvertCurrentDocumentToTaskNoteSession preserves NotesRtf from rich mode");
        convertedSession.Dispose();

        // Explicitly choosing a formatter or code language exits rich mode and formats the text.
        var mdOut = console.FormatTxtToMarkdown();
        Check(!console.IsRichTextMode &&
              console.CurrentLanguage == "TXTToMarkdown" &&
              mdOut.Contains("Título e destaque", StringComparison.Ordinal),
              "ConsoleWindow.FormatTxtToMarkdown exits rich mode only when user explicitly invokes formatter");

        // Re-enter rich paste and verify ChooseLanguage("CS") exits rich mode.
        console.ChooseLanguage("TXT");
        console.DocumentText = "";
        Check(console.PasteHtmlRich(htmlData) && console.IsRichTextMode,
              "ConsoleWindow re-enters rich mode through the explicit HTML action after returning to TXT");
        console.ChooseLanguage("CS");
        Check(!console.IsRichTextMode && console.CurrentLanguage == "CS",
              "ConsoleWindow exits rich mode when user explicitly selects a code language");
        console.Close();

        // 4. TaskNoteAnnotations: inline rich paste by default + explicit ConvertToPlainText().
        var store = new TaskNoteStore(NewTestDir("t21"));
        using var noteSession = TaskNoteSession.CreateNew(store, "Nota com colagem rica");
        var prefsStore = new TaskNotePreferencesStore(Path.Combine(store.DirectoryPath, "prefs.json"));
        var noteWindow = new TaskNoteWindow(noteSession, prefsStore) { AutosaveEnabled = false };
        var annotations = noteWindow.AnnotationsComponent;

        Check(!annotations.IsRichMode && !annotations.RichNotesPreview.IsReadOnly,
              "TaskNoteAnnotations RichNotesPreview is inline-editable");

        var pastedInNotes = annotations.TryPasteDataObject(htmlData);
        Check(pastedInNotes &&
              annotations.IsRichMode &&
              annotations.RichNotesPreview.Visibility == Visibility.Visible &&
              !annotations.RichNotesPreview.IsReadOnly &&
              !string.IsNullOrWhiteSpace(noteSession.Document.NotesRtf) &&
              noteSession.Document.Notes.Contains("Título e destaque", StringComparison.Ordinal),
              "TaskNoteAnnotations activates inline editable rich mode on rich paste and persists NotesRtf in session");

        annotations.ConvertToPlainText();
        Check(!annotations.IsRichMode &&
              noteSession.Document.NotesRtf == null &&
              annotations.NotesEditor.Visibility == Visibility.Visible &&
              !annotations.NotesEditor.IsReadOnly &&
              annotations.NotesEditor.Text.Contains("Título e destaque", StringComparison.Ordinal),
              "TaskNoteAnnotations.ConvertToPlainText clears NotesRtf and restores editable plain NotesEditor");

        CloseTaskNoteAndWait(noteWindow);
    }
    private static void Test22_LinkedImageSaveFailuresCanBeRetried()
    {
        var dir = NewTestDir("t22");
        var store = new TaskNoteStore(dir);
        using var note = TaskNoteSession.CreateNew(store, "Imagem e checklist");
        var window = TaskNoteImageBridge.OpenInImageEditor(note);
        var image = window.Session;
        var path = note.Document.Images.Single().FilePath;
        var backup = path + ".original";

        void BlockWrite()
        {
            File.Move(path, backup);
            Directory.CreateDirectory(path);
        }

        void RestoreDestination()
        {
            Directory.Delete(path);
            File.Move(backup, path);
        }

        BlockWrite();
        TaskNoteChecklistItem fromNote;
        try
        {
            fromNote = note.AddChecklistItem("Passo criado na nota");
            Check(image.Document.Steps.Any(step => step.Id == fromNote.Id.ToString("N")) &&
                  image.LinkedSyncWarning != null && image.Dirty,
                "failed image write keeps projected note steps in memory and flags a pending sync");
        }
        finally
        {
            RestoreDestination();
        }

        image.NotifyChanged(window);
        Check(image.LinkedSyncWarning == null && !image.Dirty &&
              ImageFiles.Load(path).Steps.Any(step => step.Id == fromNote.Id.ToString("N")),
            "retry persists note steps even when the image projection itself is unchanged");

        var imageStepId = Guid.NewGuid();
        BlockWrite();
        try
        {
            image.Document.Steps.Add(new ImageStep
            {
                Id = imageStepId.ToString("N"), Code = "IMG-NEW", Name = "Passo criado na imagem",
                Description = "Alteração pendente", Color = "#22C55E"
            });
            image.Commit();
            image.NotifyChanged(window);
            Check(image.LinkedSyncWarning != null && note.Document.Checklist.All(item => item.Id != imageStepId),
                "image steps do not reach the checklist before their image is written");

            note.SetNotes("Alteração sem relação com o checklist");
            Check(image.Document.Steps.Any(step => step.Id == imageStepId.ToString("N")) &&
                  note.Document.Checklist.All(item => item.Id != imageStepId),
                "unrelated note events do not replace pending image edits");

            note.AddChecklistItem("Edição independente do checklist");
        }
        finally
        {
            RestoreDestination();
        }

        image.NotifyChanged(window);
        Check(image.LinkedSyncWarning?.Contains("checklist também mudou", StringComparison.Ordinal) == true &&
              note.Document.Checklist.All(item => item.Id != imageStepId) &&
              image.Document.Steps.Any(step => step.Id == imageStepId.ToString("N")),
            "independent checklist changes do not overwrite a pending image edit or publish it automatically");

        Check(note.Undo(), "undo can restore the checklist to the base of the pending image edit");
        Check(image.LinkedSyncWarning == null &&
              note.Document.Checklist.Any(item => item.Id == imageStepId) &&
              ImageFiles.Load(path).Steps.Any(step => step.Id == imageStepId.ToString("N")),
            "retry after restoring the checklist base saves the image and publishes its step");
        window.Close();
    }

    private static void Test23_ImageThumbnailsAreReusedAndRefreshed()
    {
        var dir = NewTestDir("t23");
        var store = new TaskNoteStore(dir);
        var preferencesStore = new TaskNotePreferencesStore(Path.Combine(dir, "prefs.json"));
        using var note = TaskNoteSession.CreateNew(store, "Miniaturas");
        var path = Path.Combine(dir, "projeto.maimage");
        var document = new ImageDocument();
        ImageFiles.Save(path, document);
        var image = TaskNoteImageBridge.LinkExistingImageFile(note, path);
        note.Save();

        var first = TaskNoteImageBridge.RenderThumbnail(image, 460, 300);
        Check(first != null && first.IsFrozen &&
              ReferenceEquals(first, TaskNoteImageBridge.RenderThumbnail(image, 460, 300)),
            "thumbnail cache reuses a frozen bitmap for the same image and size");

        var window = new TaskNoteWindow(note, preferencesStore) { AutosaveEnabled = false };
        var panel = window.ImagesComponent.ImagesHostPanel;
        var before = panel.Children[0];
        note.SetNotes("Edição de texto sem alterar imagens");
        Check(ReferenceEquals(before, panel.Children[0]),
            "unrelated note edits keep the existing image card");

        document.Width = 900;
        ImageFiles.Save(path, document);
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var updated = TaskNoteImageBridge.RenderThumbnail(image, 460, 300);
        Check(!ReferenceEquals(before, panel.Children[0]) && updated != null && !ReferenceEquals(first, updated),
            "a successful project save updates the card and invalidates the cached thumbnail without link edits");

        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(10));
        var refreshed = TaskNoteImageBridge.RenderThumbnail(image, 460, 300);
        Check(refreshed != null && !ReferenceEquals(updated, refreshed),
            "file metadata changes invalidate a previously cached thumbnail");
        CloseTaskNoteAndWait(window);
    }

    private static void Test24_ManualSaveRemainsResponsive()
    {
        var dir = NewTestDir("t24");
        var store = new TaskNoteStore(dir);
        var preferences = new TaskNotePreferencesStore(Path.Combine(dir, "prefs.json"));
        using var note = TaskNoteSession.CreateNew(store, "Salvar enquanto edita");
        var path = note.Save();
        note.SetNotes("Versão que será gravada");
        var window = new TaskNoteWindow(note, preferences) { AutosaveEnabled = false };

        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var writes = 0;
        store.WriteInterceptor = (_, _) =>
        {
            Interlocked.Increment(ref writes);
            started.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("The dispatcher did not release the manual save.");
        };

        var saving = window.SaveNowAsync();
        try
        {
            Check(started.Wait(TimeSpan.FromSeconds(5)) && !saving.IsCompleted,
                "manual save returns while the disk write is still in flight");
            Check(ReferenceEquals(saving, window.SaveNowAsync()),
                "repeated manual save requests share a single disk operation");
            window.Dispatcher.Invoke(() => note.SetNotes("Edição feita durante a gravação"), DispatcherPriority.ApplicationIdle);
        }
        finally
        {
            release.Set();
        }

        var frame = new DispatcherFrame();
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timeout.Tick += (_, _) => frame.Continue = false;
        _ = saving.ContinueWith(_ => window.Dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
        timeout.Start();
        if (!saving.IsCompleted)
            Dispatcher.PushFrame(frame);
        timeout.Stop();

        Check(saving.IsCompletedSuccessfully && saving.Result && readsSavedBeforeClose(),
            "manual save persists its snapshot once and preserves edits made while it was running");
        store.WriteInterceptor = null;
        CloseTaskNoteAndWait(window);
        Check(store.Load(path).Notes == "Edição feita durante a gravação",
            "the next save on close persists the remaining edit");

        bool readsSavedBeforeClose() =>
            writes == 1 && note.IsDirty && store.Load(path).Notes == "Versão que será gravada";
    }

    private static void WaitForDispatcherTask(Task task) => WaitForDispatcherTask(task, TimeSpan.FromSeconds(15));

    private static void WaitForDispatcherTask(Task task, TimeSpan limit)
    {
        if (!task.IsCompleted)
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var frame = new DispatcherFrame();
            var timeout = new DispatcherTimer { Interval = limit };
            timeout.Tick += (_, _) => frame.Continue = false;
            _ = task.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
            timeout.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timeout.Stop(); }
        }

        if (!task.IsCompleted)
            throw new TimeoutException("The task note manager did not finish refreshing.");

        task.GetAwaiter().GetResult();
    }

    private static void Test25_NoteManagerRefreshPublishesOnlyLatestScan()
    {
        var store = new TaskNoteStore(NewTestDir("t25"));
        var edited = TaskNoteDocument.Create("Antes");
        var other = TaskNoteDocument.Create("Nota selecionada durante a atualização");
        store.Save(edited);
        store.Save(other);

        var manager = new TaskNotesListWindow(store);
        WaitForDispatcherTask(manager.RefreshNotesAsync());
        manager.SelectNoteById(edited.Id);

        using var readOldVersion = new ManualResetEventSlim();
        using var releaseScan = new ManualResetEventSlim();
        int scans = 0;
        store.ListReadInterceptor = entry =>
        {
            if (entry.Document.Id != edited.Id || Interlocked.Increment(ref scans) != 1)
                return;

            readOldVersion.Set();
            if (!releaseScan.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("The dispatcher could not release the note scan.");
        };

        var first = manager.RefreshNotesAsync();
        try
        {
            // Let the refresh start, then hold the worker after it sees the old document.
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Check(readOldVersion.Wait(TimeSpan.FromSeconds(5)) && !first.IsCompleted,
                "manager returns to its dispatcher while the disk scan is in flight");
            manager.SelectNoteById(other.Id);
            store.Save(edited with { Title = "Depois" });
            var second = manager.RefreshNotesAsync();
            var third = manager.RefreshNotesAsync();
            Check(ReferenceEquals(first, second) && ReferenceEquals(second, third),
                "multiple refresh requests share a single scan worker");
        }
        finally
        {
            releaseScan.Set();
        }

        WaitForDispatcherTask(first);
        Check(scans == 2 && manager.DetailTitleText.Text == other.Title,
            "coalesced refresh scans once more and preserves selection changed during the load");
        manager.SelectNoteById(edited.Id);
        Check(manager.DetailTitleText.Text == "Depois", "older disk results cannot replace the latest refresh");
        store.ListReadInterceptor = null;
        manager.Close();
    }

    private static void Test26_ReloadWindowPreservesNewEdits()
    {
        var dir = NewTestDir("t26");
        var store = new TaskNoteStore(dir);
        var preferences = new TaskNotePreferencesStore(Path.Combine(dir, "prefs.json"));
        using var note = TaskNoteSession.CreateNew(store, "Recarregar enquanto edita");
        var path = note.Save();
        store.Save(path, note.Document with { Notes = "Versão externa" });
        note.SetNotes("Edição original");

        var window = new TaskNoteWindow(note, preferences) { AutosaveEnabled = false };
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        store.ReadInterceptor = _ =>
        {
            started.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("The dispatcher did not release the reload.");
        };

        var reloading = window.ReloadNoteAsync();
        try
        {
            Check(started.Wait(TimeSpan.FromSeconds(5)) && !reloading.IsCompleted,
                "reload returns to the window while the file read is in flight");
            Check(ReferenceEquals(reloading, window.ReloadNoteAsync()),
                "repeated reload requests share a single read");
            window.Dispatcher.Invoke(() => note.SetNotes("Edição durante a leitura"), DispatcherPriority.ApplicationIdle);
        }
        finally
        {
            release.Set();
        }

        WaitForDispatcherTask(reloading);
        Check(!reloading.Result && note.Document.Notes == "Edição durante a leitura" &&
              window.FooterStatusText.Text.Contains("edições foram preservadas", StringComparison.Ordinal),
            "a delayed reload preserves the latest edit and tells the user why it was discarded");

        store.ReadInterceptor = null;
        var retry = window.ReloadNoteAsync();
        WaitForDispatcherTask(retry);
        Check(retry.Result && note.Document.Notes == "Versão externa" && !note.IsDirty,
            "an explicit retry applies the current disk version");
        CloseTaskNoteAndWait(window);
    }

    private static void Test27_MarkdownExportKeepsWindowResponsive()
    {
        var dir = NewTestDir("t27");
        var store = new TaskNoteStore(dir);
        var preferences = new TaskNotePreferencesStore(Path.Combine(dir, "prefs.json"));
        using var note = TaskNoteSession.CreateNew(store, "Exportar enquanto edita");
        var source = note.Save();
        note.SetNotes("Texto confirmado para exportação");

        var window = new TaskNoteWindow(note, preferences) { AutosaveEnabled = false };
        var target = Path.Combine(dir, "nota.md");
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        store.WriteInterceptor = (_, _) =>
        {
            started.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("The dispatcher did not release the Markdown export.");
        };

        var export = window.ExportMarkdownAsync(target);
        try
        {
            Check(started.Wait(TimeSpan.FromSeconds(5)) && !export.IsCompleted,
                "Markdown export returns while the disk write is still in flight");
            window.Dispatcher.Invoke(() => note.SetNotes("Nova edição após confirmar"), DispatcherPriority.ApplicationIdle);
            WaitForDispatcherTask(window.ExportMarkdownAsync(Path.Combine(dir, "duplicada.md")));
            Check(!File.Exists(Path.Combine(dir, "duplicada.md")),
                "the window accepts only one Markdown export at a time");
        }
        finally
        {
            release.Set();
        }

        WaitForDispatcherTask(export);
        var markdown = File.ReadAllText(target);
        Check(export.Result && markdown.Contains("Texto confirmado para exportação", StringComparison.Ordinal) &&
              !markdown.Contains("Nova edição após confirmar", StringComparison.Ordinal) &&
              note.IsDirty && store.Load(source).Notes == "",
            "Markdown export uses the confirmed content and leaves the newer edit pending");
        store.WriteInterceptor = null;
        CloseTaskNoteAndWait(window);
    }

    private static void Test28_ClipboardHistoryIgnoresItsOwnPaste()
    {
        const string text = "Cópia sintética\r\nUnicode: 日本語";
        var fromHistory = ClipboardCacheService.CriarDadosParaColagemDoHistorico(text);
        Check(fromHistory.GetData(DataFormats.UnicodeText, autoConvert: false) is string pasted && pasted == text,
            "clipboard history publishes the complete Unicode text for the target application");
        Check(ClipboardCacheService.ObterTextoCapturavel(fromHistory) == null &&
              ClipboardCacheService.ObterTextoCapturavel(fromHistory) == null,
            "repeated clipboard notifications never recapture a paste from history");

        var copiedAgain = new DataObject(DataFormats.UnicodeText, text);
        Check(ClipboardCacheService.ObterTextoCapturavel(copiedAgain) == text,
            "a regular copy of identical text remains capturable");
        Check(ClipboardCacheService.ObterTextoCapturavel(new DataObject()) == null &&
              ClipboardCacheService.ObterTextoCapturavel(new DataObject(DataFormats.UnicodeText, " \r\n")) == null,
            "clipboard capture ignores missing and whitespace-only text");
        Check(ClipboardCacheService.ObterTextoCapturavel(new DataObject(DataFormats.Text, "ANSI only")) == null,
            "clipboard capture continues to require Unicode text");
    }

    private static void Test29_ClipboardCaptureQueue()
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        static void Pump(Dispatcher dispatcher) => dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var reads = 0;
        var output = new List<string>();
        using (var queue = new ClipboardCaptureQueue(dispatcher,
            cut => (++reads == 1 ? "primeiro" : "segundo", cut ? "Cortar" : "Copiar"),
            (text, origin) => output.Add($"{text} {origin}")))
        {
            queue.Signal(cut: false);
            queue.Signal(cut: true);
            Check(reads == 0, "clipboard notifications return before reading");
            Pump(dispatcher);
            Check(reads == 1 && output.SequenceEqual(new[] { "primeiro Cortar" }),
                "pending clipboard notifications combine and use the latest cut hint");

            queue.Signal(cut: false);
            queue.FinishPending();
            Pump(dispatcher);
            Check(reads == 2 && output.SequenceEqual(new[] { "primeiro Cortar", "segundo Copiar" }),
                "normal shutdown drains the pending clipboard read exactly once");

            queue.Signal(cut: true);
            queue.Dispose();
            Pump(dispatcher);
            Check(reads == 2, "stopping the clipboard queue cancels a pending read");
        }

        const int busy = unchecked((int)0x800401D0);
        var attempts = 0;
        using (var queue = new ClipboardCaptureQueue(dispatcher,
            _ => ++attempts == 1 ? throw new System.Runtime.InteropServices.COMException("synthetic", busy) : ("texto", "Copiar"),
            (text, _) => output.Add(text), TimeSpan.Zero))
        {
            queue.Signal(cut: false);
            Pump(dispatcher);
            Check(attempts == 2 && output[^1] == "texto", "clipboard capture retries a temporary contention");
        }

        attempts = 0;
        using (var queue = new ClipboardCaptureQueue(dispatcher,
            _ =>
            {
                attempts++;
                throw new System.Runtime.InteropServices.COMException("synthetic", busy);
            },
            (_, _) => throw new InvalidOperationException("An unavailable clipboard should not publish."),
            TimeSpan.Zero))
        {
            queue.Signal(cut: false);
            Pump(dispatcher);
            Check(attempts == 3, "clipboard capture caps retries while the clipboard remains occupied");
        }
    }

    private static void Test30_ClipboardPauseKeepsManualHistoryAvailable()
    {
        var folder = NewTestDir("clipboard-pause");
        using var clipboard = new ClipboardCacheService(folder);
        var stateChanges = 0;
        clipboard.EstadoCapturaAlterado += () => stateChanges++;

        clipboard.IniciarMonitoramento();
        Check(clipboard.CapturaAtiva && stateChanges == 1, "clipboard monitoring starts once");
        clipboard.DefinirCapturaPausada(true);
        clipboard.IniciarMonitoramento(); // Also called when opening either history window.
        var pausedNotifications = stateChanges;
        clipboard.DefinirCapturaPausada(true);
        Check(clipboard.CapturaPausada && !clipboard.CapturaAtiva && stateChanges == pausedNotifications,
            "opening a history window cannot restart paused capture");

        clipboard.AdicionarOuPromover("conteúdo sintético", origem: "Manual");
        clipboard.CriarOuAtualizarSave("Conjunto de teste", "", clipboard.ObterItens());
        Check(clipboard.ObterItens().Single().Texto == "conteúdo sintético" &&
              clipboard.ObterSaves().Single().Itens.Count == 1,
            "manual history updates and saves remain available while capture is paused");

        clipboard.DefinirCapturaPausada(false);
        clipboard.IniciarMonitoramento();
        Check(!clipboard.CapturaPausada && clipboard.CapturaAtiva && stateChanges == pausedNotifications + 1,
            "resuming capture installs the listener once");

        clipboard.DefinirCapturaPausada(true);
        using var reopened = new ClipboardCacheService(folder);
        reopened.IniciarMonitoramento();
        Check(reopened.CapturaPausada && !reopened.CapturaAtiva && reopened.ObterSaves().Count == 1,
            "restarting keeps the clipboard monitor paused and preserves saved packs");
    }

    private static void Test31_ClipboardPackTransfersKeepHistoryAvailable()
    {
        var folder = NewTestDir("clipboard-transfer");
        var source = Path.Combine(folder, "importar.json");
        File.WriteAllText(source, """{"Nome":"Conjunto de teste","Itens":[{"Texto":"Item sintético"}]}""");
        using var saving = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var clipboard = new ClipboardCacheService(folder, () =>
        {
            saving.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
                throw new IOException("A gravação sintética não foi liberada.");
        });

        var import = clipboard.ImportarSaveDeArquivoAsync(source);
        try
        {
            Check(saving.Wait(TimeSpan.FromSeconds(5)) && !import.IsCompleted,
                "clipboard import waits for persistence off the dispatcher");
            ClipboardCacheItem? captured = null;
            Dispatcher.CurrentDispatcher.Invoke(() =>
            {
                clipboard.AdicionarOuPromover("Captura durante a importação");
                captured = clipboard.ObterItens().Single();
            }, DispatcherPriority.ApplicationIdle);
            Check(captured?.Texto == "Captura durante a importação" && !import.IsCompleted,
                "clipboard history remains usable while imported packs are being written");
            Check(clipboard.ObterSaves().Count == 0,
                "the imported pack remains hidden until disk confirms it");
        }
        finally
        {
            release.Set();
        }

        WaitForDispatcherTask(import);
        var saved = import.Result;
        var persisted = ClipboardJsonStorage.Read<List<ClipboardSavePack>>(Path.Combine(folder, "clipboard-saves.json"));
        Check(persisted?.Single().Id == saved.Id, "clipboard import completes after writing the pack");

        var destination = Path.Combine(folder, "exportar.json");
        File.WriteAllText(destination, "versão anterior");
        var previousDestination = File.ReadAllBytes(destination);
        var token = new CancellationToken(canceled: true);
        var canceled = clipboard.ExportarSaveParaArquivoAsync(saved.Id, destination, token);
        try
        {
            WaitForDispatcherTask(canceled);
            throw new InvalidOperationException("A exportação deveria ter sido cancelada.");
        }
        catch (OperationCanceledException error)
        {
            Check(error.CancellationToken == token, "clipboard export observes the requested cancellation");
        }
        Check(File.ReadAllBytes(destination).SequenceEqual(previousDestination),
            "a canceled clipboard export preserves the destination");

        var export = clipboard.ExportarSaveParaArquivoAsync(saved.Id, destination);
        WaitForDispatcherTask(export);
        Check(export.Result && ClipboardJsonStorage.Read<ClipboardSavePack>(destination)?.Itens.Single().Texto == "Item sintético",
            "successful clipboard export keeps the imported content intact");
    }

    private static void Test32_ClipboardPackEditingKeepsHistoryIntact()
    {
        var folder = NewTestDir("clipboard-draft");
        var rejectWrite = false;
        using var clipboard = new ClipboardCacheService(folder, () =>
        {
            if (rejectWrite)
                throw new IOException("Falha sintética de gravação.");
        });
        clipboard.DefinirCapturaPausada(true);
        clipboard.AdicionarOuPromover("Histórico anterior");
        var save = clipboard.CriarOuAtualizarSave("Conjunto", "", [new ClipboardCacheItem { Texto = "Item original" }]);
        var window = new ClipboardCacheWindow(clipboard);

        void Click(string name) =>
            ((System.Windows.Controls.Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));

        void AddToDraft(string text)
        {
            ((System.Windows.Controls.TextBox)window.FindName("NovoItemTextBox")).Text = text;
            Click("AdicionarManualButton");
        }

        try
        {
            window.IniciarEdicaoSave(save);
            AddToDraft("Mudança cancelada");
            clipboard.AdicionarOuPromover("Nova captura");
            Click("CancelarEdicaoSaveBtn");
            Check(clipboard.ObterItens().Select(i => i.Texto).SequenceEqual(new[] { "Nova captura", "Histórico anterior" }) &&
                  clipboard.ObterSaves().Single().Itens.Single().Texto == "Item original",
                "canceling a clipboard pack draft preserves the current history and the saved pack");

            window.IniciarEdicaoSave(save);
            AddToDraft("Item novo");
            var savedPath = Path.Combine(folder, "clipboard-saves.json");
            var previous = File.ReadAllBytes(savedPath);
            rejectWrite = true;
            Click("SalvarPacoteButton");
            var cancelButton = (System.Windows.Controls.Button)window.FindName("CancelarEdicaoSaveBtn");
            var status = (System.Windows.Controls.TextBlock)window.FindName("StatusFooterText");
            Check(cancelButton.Visibility == Visibility.Visible &&
                  status.Text.Contains("Erro ao salvar", StringComparison.Ordinal) &&
                  clipboard.ObterSaves().Single().Itens.Single().Texto == "Item original" &&
                  File.ReadAllBytes(savedPath).SequenceEqual(previous),
                "rejected clipboard pack write leaves the draft open and preserves the last confirmed version");

            rejectWrite = false;
            Click("SalvarPacoteButton");
            var updated = clipboard.ObterSaves().Single();
            Check(updated.Id == save.Id &&
                  updated.Itens.Select(i => i.Texto).SequenceEqual(new[] { "Item novo", "Item original" }) &&
                  clipboard.ObterItens().Select(i => i.Texto).SequenceEqual(new[] { "Nova captura", "Histórico anterior" }),
                "saving a clipboard pack draft updates only that pack in draft order");

            previous = File.ReadAllBytes(savedPath);
            rejectWrite = true;
            var source = Path.Combine(folder, "importar.json");
            ClipboardJsonStorage.Write(source, updated);
            ExpectWriteFailure(() => WaitForDispatcherTask(clipboard.ImportarSaveDeArquivoAsync(source)));
            ExpectWriteFailure(() => clipboard.RemoverSave(updated.Id));
            Check(clipboard.ObterSaves().Single().Id == updated.Id && File.ReadAllBytes(savedPath).SequenceEqual(previous),
                "rejected clipboard imports and deletions leave the confirmed list and file intact");
        }
        finally
        {
            window.Close();
        }

        static void ExpectWriteFailure(Action operation)
        {
            try
            {
                operation();
            }
            catch (IOException)
            {
                return;
            }

            throw new InvalidOperationException("A gravação sintética deveria falhar.");
        }
    }
    private static void Test33_QuickClipboardRefreshesOnlyTheActiveSource()
    {
        using var clipboard = new ClipboardCacheService(NewTestDir("clipboard-quick"));
        clipboard.DefinirCapturaPausada(true);
        clipboard.AdicionarOuPromover("Histórico");
        var save = clipboard.CriarOuAtualizarSave("Conjunto", "", [new ClipboardCacheItem { Texto = "Item salvo" }]);
        var window = new ClipboardCacheModalWindow(clipboard);
        var sources = (System.Windows.Controls.ComboBox)window.FindName("FonteComboBox");
        var rows = (System.Windows.Controls.ItemsControl)window.FindName("ItensControl");
        void ProcessRefresh() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        try
        {
            var sourceList = sources.ItemsSource;
            clipboard.AdicionarOuPromover("Outra captura");
            ProcessRefresh();
            Check(ReferenceEquals(sourceList, sources.ItemsSource) && sources.SelectedIndex == 0 && rows.Items.Count == 2,
                "quick clipboard refreshes history without rebuilding the source list");

            sources.SelectedIndex = 1;
            var savedRows = rows.ItemsSource;
            clipboard.AdicionarOuPromover("Captura com conjunto aberto");
            ProcessRefresh();
            Check(ReferenceEquals(sourceList, sources.ItemsSource) && ReferenceEquals(savedRows, rows.ItemsSource) &&
                  sources.SelectedIndex == 1 && rows.Items.Count == 1,
                "history changes leave the visible saved pack untouched");

            clipboard.CriarOuAtualizarSave("Atualizado", "",
                [new ClipboardCacheItem { Texto = "Um" }, new ClipboardCacheItem { Texto = "Dois" }], save.Id);
            ProcessRefresh();
            Check(sources.SelectedIndex == 1 && rows.Items.Count == 2 && !ReferenceEquals(savedRows, rows.ItemsSource),
                "updating a saved pack refreshes its items and keeps the source selected");

            clipboard.RemoverSave(save.Id);
            ProcessRefresh();
            Check(sources.SelectedIndex == 0 && sources.Items.Count == 1 && rows.Items.Count == 3,
                "deleting the active saved pack restores the latest history");
        }
        finally
        {
            window.Close();
        }
    }
    private static void Test34_ClipboardHonorsWindowsPrivacyFormats()
    {
        const string text = "Conteúdo sintético";
        const string history = "CanIncludeInClipboardHistory";
        const string exclude = "ExcludeClipboardContentFromMonitorProcessing";

        static DataObject CreateData(string text, string format, byte[] bytes)
        {
            var data = new DataObject(DataFormats.UnicodeText, text);
            data.SetData(format, new MemoryStream(bytes, writable: false), autoConvert: false);
            return data;
        }

        var privateData = CreateData(text, exclude, [1]);
        privateData.SetData(history, new MemoryStream([1, 0, 0, 0]), autoConvert: false);
        Check(ClipboardCacheService.ObterTextoCapturavel(privateData) == null,
            "the Windows exclusion marker takes precedence over an explicit allow flag");

        Check(ClipboardCacheService.ObterTextoCapturavel(CreateData(text, history, [0, 0, 0, 0])) == null,
            "the Windows history opt-out prevents capture");
        Check(ClipboardCacheService.ObterTextoCapturavel(CreateData(text, history, [1, 0, 0, 0, 0, 0, 0, 0])) == text,
            "an explicit Windows allow flag permits capture with native clipboard padding");
        Check(ClipboardCacheService.ObterTextoCapturavel(CreateData(text, history, [1])) == null &&
              ClipboardCacheService.ObterTextoCapturavel(CreateData(text, history, [2, 0, 0, 0])) == null,
            "incomplete and unknown clipboard history flags prevent capture");
        Check(ClipboardCacheService.ObterTextoCapturavel(CreateData(text, "CanUploadToCloudClipboard", [0, 0, 0, 0])) == text,
            "a cloud-only opt-out does not change local clipboard capture");
    }
}

