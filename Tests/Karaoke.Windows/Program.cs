using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using MaestriniDev.Windows;
using MaestriniDev.Services.MusicTutor;
using NAudio.Wave;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        if(Environment.GetEnvironmentVariable("PANDA_SIMPLIFY_PACKAGE") is {} simplifyPackage) return SimplifiedScoreValidation.Run(simplifyPackage,Environment.GetEnvironmentVariable("PANDA_SIMPLIFY_OUTPUT")!);
        if(Environment.GetEnvironmentVariable("PANDA_CURRENT_WORKSPACE") is {} currentWorkspace) return CurrentSessionValidation.Run(currentWorkspace,Environment.GetEnvironmentVariable("PANDA_CURRENT_OUTPUT")!);
        if(Environment.GetEnvironmentVariable("PANDA_REAL_VERIFY") is {} verifyPackage) return SavedRealValidation.Run(verifyPackage);
        if(Environment.GetEnvironmentVariable("PANDA_CONTRAST_CHECK")=="1") return ContrastValidation.Run();
        if(Environment.GetEnvironmentVariable("PANDA_REAL_PACKAGE") is {} realPackage) return RealModelValidation.Run(realPackage,Environment.GetEnvironmentVariable("PANDA_REAL_OUTPUT")!);
        var root = Path.Combine(Path.GetTempPath(), "panda-karaoke-window-test-" + Guid.NewGuid().ToString("N"));
        var extracted = new HashSet<string>();
        KaraokeWindow? window = null;
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        InteractionChecks.Run();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "source", "audio"));
            var storeField = typeof(StemMixerWindow).GetField("_workspaceStore", BindingFlags.Static | BindingFlags.NonPublic)!;
            var storeType = storeField.FieldType;
            storeField.SetValue(null, Activator.CreateInstance(storeType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new object[] { Path.Combine(root, "workspace") }, null));
            var source = Path.Combine(root, "source");
            using (var writer = new WaveFileWriter(Path.Combine(source, "audio", "001.wav"), new WaveFormat(44100, 16, 1)))
                writer.Write(new byte[88200], 0, 88200);
            File.WriteAllText(Path.Combine(source, "karaoke.pandamix"), JsonSerializer.Serialize(new
            {
                version = 1, tracks = new[] { new { name = "vocals", path = "audio/001.wav", enabled = true, muted = false,
                    solo = false, volumeDb = 0, pan = 0, trimStart = 0, trimEnd = 1, offset = 0, fadeIn = 0, fadeOut = 0 } },
                masterDb = -6, playhead = 0, wasapi = false, bufferMs = 200, driverLatency = "default"
            }));
            File.WriteAllText(Path.Combine(source, "audio", "lyrics.karaoke.json"), JsonSerializer.Serialize(new
            {
                schema_version = "1.0", language = "pt", model = "test", alignment_engine = "test", duration_seconds = 1,
                lines = new[] { new { start = 0, end = 1, text = "Teste", words = new[] { new { text = "Teste", start = 0, end = 1 } } } }, warnings = Array.Empty<string>()
            }));
            var playerLyrics = new KaraokeLyricsDocument("1.0", "pt", "test", "ctc", 1,
                [
                    new(0, 0.30, "Teste. Agora!", [new("Teste.", 0, 0.18, Syllables: [
                        new("Tes", 0, 0.09, 0, 3), new("te.", 0.09, 0.18, 3, 3)]), new("Agora!", 0.18, 0.30)]),
                    new(0.35, 0.60, "Mais", [new("Mais", 0.35, 0.60)]),
                    new(0.65, 0.95, "Texto", [new("Texto", 0.65, 0.95)])
                ], []);
            var playerLyricsPath = Path.Combine(source, "letra.player.karaoke.json");
            Run(KaraokeSynchronizer.SaveAsync(playerLyricsPath, playerLyrics));
            File.WriteAllText(Path.Combine(source, "maestro.context.json"), JsonSerializer.Serialize(new
            {
                song = new { title = "Música de teste", artist = "Artista de teste", harmony = new
                { tonalidade_estimada = "G major", confianca_tonalidade = 0.8, motor_principal = "test", sequencia_acordes = new[] { new { chord = "G", grau = "I", inicio = 0, fim = 1 } } } },
                references = Array.Empty<object>()
            }));
            File.WriteAllText(Path.Combine(source, "maestro.summary.json"), JsonSerializer.Serialize(new
            {
                version = 1, cacheKey = new string('a', 64), title = "Música de teste", artist = "Artista de teste", model = "test", modelDigest = "test-digest", createdAt = DateTimeOffset.UtcNow,
                audio = new { durationSeconds = 1, sampleRate = 44100, channels = 1, peakDbfs = -6, rmsDbfs = -12, nearSilencePercent = 0, rmsBySongDecileDbfs = Enumerable.Repeat(-12, 10).ToArray() },
                topics = new { styleAndAesthetics = "Texto do Maestro para o card.", historicalContext = "Contexto de teste.", trivia = "Curiosidade de teste. Segunda frase!", musicalEvaluation = "Avaliação de teste." },
                knownSong = new { title = "Música de teste", artist = "Artista de teste", harmony = new
                { tonalidade_estimada = "G major", confianca_tonalidade = 0.8, motor_principal = "older-summary", sequencia_acordes = new[] { new { chord = "G", grau = "I", inicio = 0, fim = 1 } } } }
            }));
            File.WriteAllText(Path.Combine(source, "karaoke.json"), JsonSerializer.Serialize(new
            { format = "panda-karaoke", version = 1, session = "karaoke.pandamix", lyrics = "letra.lrc", vocalsTrack = 0, synchronizationOffsetMs = 0,
                maestroSummary = "maestro.summary.json", maestroContext = "maestro.context.json", playbackLyrics = "letra.player.karaoke.json" }));
            var package = Path.Combine(root, "Música de teste.panda"); ZipFile.CreateFromDirectory(source, package);
            CheckPlayer(package, root);
            window = new KaraokeWindow();
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Check(((FrameworkElement)window.FindName("KaraokePanel")).Visibility == Visibility.Visible
                && !((Button)window.FindName("SavePackageButton")).IsEnabled, "Standalone karaoke starts without stems and opens the library");
            Check(window.Icon is not null && File.Exists(Path.Combine(AppContext.BaseDirectory, "assets", "Cantando.ico")),
                "Karaoke loads the packaged Windows icon converted from Cantando.png");
            Run(Invoke(window, "ImportKaraokePackageAsync", package));
            extracted.Add(ExtractionFolder(window));
            var save = (Button)window.FindName("SavePackageButton");
            Check(save.IsEnabled && window.Title.Contains("Música de teste.panda") && !window.Title.EndsWith('*'), "Imported package becomes the clean editable document");
            if (Environment.GetEnvironmentVariable("PANDA_LIVE_INSTRUMENT_CHECK") == "1")
            {
                var live = Invoke(window, "AnalyzeInstrumentAsync", 0, true, true, true, CancellationToken.None); Run(live);
                var result = (JsonElement)live.GetType().GetProperty("Result")!.GetValue(live)!;
                if (result.GetProperty("status").GetString() != "completed") Console.Error.WriteLine(result.GetRawText());
                Check(result.GetProperty("status").GetString() == "completed", "Live instrument pipeline completes all engines");
                var vocalJob = VocalPitchAnalyzer.LearnDetailedAsync(Path.Combine(source, "audio", "001.wav")); Run(vocalJob);
                Check(vocalJob.Result.Raw.Tuner is not null && vocalJob.Result.Reference is not null,
                    "Vocal analysis exposes both untouched engine output and the normalized pitch reference");
                var liveId = result.GetProperty("trackId").GetString()!;
                var rawVoiceId = (string)typeof(StemMixerWindow).GetMethod("RecordRawVoice", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, new object[] { liveId, vocalJob.Result })!;
                var liveState = (MusicReviewState)typeof(StemMixerWindow).GetField("_eventReview", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                Check(liveState.RawVoiceRuns.Count > 0 && liveState.VoiceReferenceIds.ContainsKey(rawVoiceId), "Raw vocal engine frames and their normalized reference are archived independently");
                var structure = Invoke(window, "AnalyzeSongPartsAsync", CancellationToken.None, false); Run(structure);
                Check(((JsonElement)structure.GetType().GetProperty("Result")!.GetValue(structure)!).GetProperty("engine").GetString() == "msaf-foote",
                    "Live song-parts analysis uses the same structural engine as the Tutor");
            }
            Check(((TextBlock)window.FindName("MaestroSummaryStyle")).Text == "Texto do Maestro para o card."
                && ((ListBox)window.FindName("KaraokeChordList")).Items[0].ToString()!.Contains("G (I)")
                && ((TextBlock)window.FindName("KaraokeHarmonyStatus")).Text.Contains("G major"),
                "Imported package fills the separate Maestro and analyzed-chord cards");
            Check(((GridSplitter)window.FindName("KaraokeDetailsSplitter")).ResizeDirection == GridResizeDirection.Columns
                && ((GridSplitter)window.FindName("KaraokeCardsSplitter")).ResizeDirection == GridResizeDirection.Rows,
                "Karaoke exposes column and card resize handles");
            var content = (FrameworkElement)window.Content;
            content.Measure(new Size(1288, 850)); content.Arrange(new Rect(0, 0, 1288, 850)); content.UpdateLayout();
            Check(((ListBox)window.FindName("KaraokeChordList")).ActualHeight > 20,
                "Chord list retains a visible viewport beside the lyrics at the default window size");
            var chords = (ListBox)window.FindName("KaraokeChordList");
            Call(window, "UpdateChordPlayback", 2d, 0.1d);
            Check(chords.SelectedIndex == 0, "Legacy source-based harmony uses the same source clock as the lyrics");
            Func<string, CancellationToken, Task<MusicAnalysisResult>> detector = (wav, token) =>
            {
                using var reader = new WaveFileReader(wav);
                return Task.FromResult(new MusicAnalysisResult("1", 44100, reader.TotalTime.TotalSeconds, null,
                    new(new Dictionary<string, ChordEngineResult> { ["test"] = new("test", 0,
                        [new("G", 0, 0.4), new("C", 0.4, reader.TotalTime.TotalSeconds)]) }), []));
            };
            Run(Invoke(window, "AnalyzeKaraokeChordsAsync", detector));
            Check(chords.Items.Count == 2 && ((Button)window.FindName("KaraokeAnalyzeChordsButton")).IsEnabled,
                "Analyze chords updates the card and restores controls");
            ((Slider)window.FindName("PositionSlider")).Value = 0.7;
            Check(chords.SelectedIndex == 1 && ((TextBlock)window.FindName("KaraokeCurrentChordText")).Text.EndsWith("C"),
                "Playback position highlights the current chord");
            ((Slider)window.FindName("PositionSlider")).Value = 0.1;
            Check(chords.SelectedIndex == 0, "Backward seek or loop moves chord highlighting back");
            chords.UpdateLayout();
            var clickedItem = (ListBoxItem)chords.ItemContainerGenerator.ContainerFromIndex(1);
            clickedItem.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseDownEvent });
            Check(Math.Abs(((Slider)window.FindName("PositionSlider")).Value - 0.4) < 0.0001,
                "A mouse click on the actual chord row reaches the seek handler");
            Call(window, "SeekToKaraokeChord", 1);
            Check(Math.Abs(((Slider)window.FindName("PositionSlider")).Value - 0.4) < 0.0001 && chords.SelectedIndex == 1,
                "Clicking a chord seeks the shared playhead and immediately highlights that chord");
            ((TextBox)window.FindName("LoopStartBox")).Text = "0";
            ((TextBox)window.FindName("LoopEndBox")).Text = "0.3";
            ((CheckBox)window.FindName("LoopEnabledBox")).IsChecked = true;
            Call(window, "SeekToKaraokeChord", 1);
            Check(((CheckBox)window.FindName("LoopEnabledBox")).IsChecked == false,
                "Jumping outside the active loop releases the loop instead of snapping back");
            ((TextBox)window.FindName("LoopEndBox")).Text = "";
            var mixer = typeof(StemMixerWindow).GetField("_mixer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            mixer.GetType().GetMethod("SetTiming", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(mixer, [0, 0d, 1d, 0.2d, 0d, 0d]);
            Call(window, "UpdateAppliedTiming", 0);
            Check(chords.SelectedIndex == -1 && ((TextBlock)window.FindName("KaraokeHarmonyStatus")).Text.Contains("analise novamente"),
                "Timing edits flag stale harmony and stop misleading highlighting");
            Run(Invoke(window, "AnalyzeKaraokeChordsAsync", detector));
            Call(window, "UpdateChordPlayback", 0.7d, 0.1d);
            Check(chords.SelectedIndex == 1, "New analysis follows the rendered mix timeline without applying vocal trims twice");
            Call(window, "SeekToKaraokeChord", 1);
            Check(Math.Abs(((Slider)window.FindName("PositionSlider")).Value - 0.4) < 0.0001,
                "Clicking a mix-timeline chord does not apply the vocal offset twice");
            ((Slider)window.FindName("PositionSlider")).Value = 0.1;
            Func<string, CancellationToken, Task<MusicAnalysisResult>> failed = (_, _) => throw new InvalidDataException("Falha simulada.");
            Run(Invoke(window, "AnalyzeKaraokeChordsAsync", failed));
            Check(chords.Items.Count == 2 && ((TextBlock)window.FindName("KaraokeStatusText")).Text.Contains("Falha simulada"),
                "Failed chord analysis preserves the previous harmonic data");
            ((Slider)window.FindName("KaraokeOffsetSlider")).Value = 110;
            ((TextBox)window.FindName("KaraokeEditorBox")).Text = "Rascunho de teste.";
            Check(window.Title.EndsWith('*') && ApplicationCommands.Save.CanExecute(null, window), "Edits mark the document and enable Ctrl+S");
            Run(Invoke(window, "SaveCurrentPackageAsync"));
            using (var zip = ZipFile.OpenRead(package))
            {
                using var manifest = JsonDocument.Parse(zip.GetEntry("karaoke.json")!.Open());
                using var draft = new StreamReader(zip.GetEntry("lyrics.draft.txt")!.Open());
                Check(manifest.RootElement.GetProperty("synchronizationOffsetMs").GetDouble() == 110 && draft.ReadToEnd() == "Rascunho de teste.",
                    "Save changes writes synchronization and draft into the original file without a save dialog");
                using var context = JsonDocument.Parse(zip.GetEntry("maestro.context.json")!.Open());
                Check(context.RootElement.GetProperty("song").GetProperty("harmonyTimeBase").GetString() == "timeline",
                    "Panda preserves the analyzed chord time base");
                using var playback = JsonDocument.Parse(zip.GetEntry(manifest.RootElement.GetProperty("playbackLyrics").GetString()!)!.Open());
                using var scoreLyrics = JsonDocument.Parse(zip.GetEntry("audio/001.wav.lyrics.karaoke.json")!.Open());
                Check(playback.RootElement.GetProperty("lines").GetArrayLength() == 3 &&
                    scoreLyrics.RootElement.GetProperty("lines").GetArrayLength() == 1,
                    "Saving Panda keeps the player's syllable JSON separate from the score lyric");
            }
            Check(!window.Title.EndsWith('*'), "Successful save clears the modification indicator");
            Run(Invoke(window, "ImportKaraokePackageAsync", package)); extracted.Add(ExtractionFolder(window));
            Check(((Slider)window.FindName("KaraokeOffsetSlider")).Value == 110
                && ((TextBox)window.FindName("KaraokeEditorBox")).Text == "Rascunho de teste.", "Reopening restores edits in the same karaoke window");
            ((Slider)window.FindName("PositionSlider")).Value = 0.1;
            Check(chords.Items.Count == 2 && chords.SelectedIndex == 0,
                "Reopening keeps the latest chord analysis instead of the older Maestro snapshot");
            var trackPath = Path.Combine(source, "audio", "001.wav");
            var tabs = (TabControl)typeof(StemMixerWindow).GetField("_sessionTabs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Run(Invoke(window, "OpenAudioSessionAsync", trackPath, CancellationToken.None));
            var clean = (KaraokeWindow)((TabItem)tabs.SelectedItem).Tag;
            Check(tabs.Items.Count == 2 && clean.IsVisible == false && ((ListBox)clean.FindName("KaraokeChordList")).Items.Count == 0
                && ((TextBox)clean.FindName("KaraokeEditorBox")).Text.Length == 0,
                "Opening a WAV creates a clean session tab without opening a second window");
            var rowsField = typeof(StemMixerWindow).GetField("_rows", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Check(((Array)rowsField.GetValue(clean)!).Length == 1 && ((Array)rowsField.GetValue(window)!).Length == 1,
                "Session tabs keep independent mixers and tracks");
            Check(((Button)clean.FindName("SavePackageButton")).IsEnabled, "An instrumental track enables Panda saving without lyrics or vocals");
            var instrumental = Path.Combine(root, "Instrumental.panda");
            Run(Invoke(clean, "WritePackageAsync", instrumental, true));
            using (var zip = ZipFile.OpenRead(instrumental))
            using (var manifest = JsonDocument.Parse(zip.GetEntry("karaoke.json")!.Open()))
                Check(manifest.RootElement.GetProperty("version").GetInt32() == 2 && manifest.RootElement.GetProperty("vocalsTrack").GetInt32() == -1,
                    "Instrumental Panda uses a manifest without a vocal dependency");
            Run(Invoke(clean, "ImportKaraokePackageAsync", instrumental)); extracted.Add(ExtractionFolder(clean));
            Check(((ListBox)clean.FindName("KaraokeChordList")).Items.Count == 0,
                "Instrumental Panda imports without fabricating lyrics or vocal analysis");
            ((Slider)clean.FindName("MasterVolume")).Value = -12;
            tabs.SelectedIndex = 0;
            Check(((Slider)window.FindName("KaraokeOffsetSlider")).Value == 110
                && ((TextBox)window.FindName("KaraokeEditorBox")).Text == "Rascunho de teste."
                && ((Slider)window.FindName("MasterVolume")).Value != -12,
                "Switching tabs preserves each session's synchronization, lyrics and master volume");
            Run(Invoke(window, "AppendWavTracksAsync", new[] { trackPath }, CancellationToken.None));
            Check(((Array)rowsField.GetValue(window)!).Length == 2
                && ((TextBox)window.FindName("KaraokeEditorBox")).Text == "Rascunho de teste."
                && ((Slider)window.FindName("KaraokeOffsetSlider")).Value == 110 && save.IsEnabled,
                "Importing a WAV appends a track while retaining the current editable package and lyrics");
            Run(Invoke(window, "SaveCurrentPackageAsync"));
            using (var zip = ZipFile.OpenRead(package))
            using (var state = JsonDocument.Parse(zip.GetEntry("karaoke.pandamix")!.Open()))
                Check(state.RootElement.GetProperty("tracks").GetArrayLength() == 2,
                    "Saving the existing Panda includes the imported track");
            Run(Invoke(window, "OpenAudioSessionAsync", package, CancellationToken.None));
            var reopenedTab = (KaraokeWindow)((TabItem)tabs.SelectedItem).Tag;
            extracted.Add(ExtractionFolder(reopenedTab));
            Check(tabs.Items.Count == 3 && ((TextBox)reopenedTab.FindName("KaraokeEditorBox")).Text == "Rascunho de teste.",
                "Opening a Panda in a new tab restores its lyric draft");
            ((Slider)reopenedTab.FindName("KaraokeOffsetSlider")).Value = 120;
            Check(ApplicationCommands.Save.CanExecute(null, window), "Ctrl+S on the workspace is enabled for the active session");
            ApplicationCommands.Save.Execute(null, window);
            var saving = (Task?)typeof(StemMixerWindow).GetField("_packageSaveTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reopenedTab);
            if (saving is not null) Run(saving);
            using (var zip = ZipFile.OpenRead(package))
            using (var manifest = JsonDocument.Parse(zip.GetEntry("karaoke.json")!.Open()))
                Check(manifest.RootElement.GetProperty("synchronizationOffsetMs").GetDouble() == 120
                    && ((Slider)window.FindName("KaraokeOffsetSlider")).Value == 110,
                    "Ctrl+S saves the active tab without applying its edits to another session");
            var downloadCalled = false; var separateCalled = false;
            Func<string, string, CancellationToken, Task<AudioUrlDownloadResult>> download = (url, folder, token) =>
            {
                downloadCalled = url == "https://example.invalid/audio.wav";
                return Task.FromResult(new AudioUrlDownloadResult("1", "Áudio de teste", "/test.wav", trackPath, 1, url, 0));
            };
            Func<string, string, CancellationToken, Task<StemSeparationResult>> separate = (input, output, token) =>
            {
                separateCalled = input == trackPath;
                return Task.FromResult(new StemSeparationResult("1", "test", 0, output,
                    [new StemFileInfo("piano", "/test.wav", trackPath)], []));
            };
            Run(Invoke(window, "DownloadAndSeparateSessionAsync", "https://example.invalid/audio.wav", CancellationToken.None, download, separate));
            Check(downloadCalled && separateCalled && tabs.Items.Count == 4,
                "The link pipeline passes the downloaded WAV to separation and opens a session (local test doubles)");
            var completedTab = (TabItem)tabs.SelectedItem;
            ((StackPanel)completedTab.Header).Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(tabs.Items.Count == 3, "Closing a session tab releases it without seeking through its disposed mixer");
            var queued = new[] { "https://example.invalid/1", "https://example.invalid/fail", "https://example.invalid/2" };
            var attempted = new List<string>();
            Func<string, string, CancellationToken, Task<AudioUrlDownloadResult>> queueDownload = (url, folder, token) =>
            {
                attempted.Add(url);
                if (url.EndsWith("/fail")) throw new IOException("Falha de teste");
                return Task.FromResult(new AudioUrlDownloadResult("1", "Música: teste", "/test.wav", trackPath, 1, url, 0));
            };
            var queueDestination = Path.Combine(root, "output");
            Directory.CreateDirectory(queueDestination);
            var encodeMp3 = Environment.GetEnvironmentVariable("PANDA_TEST_QUEUE_MP3") == "1";
            Run(Invoke(window, "ProcessDownloadQueueAsync", queued, queueDestination, false, encodeMp3, CancellationToken.None, queueDownload, separate));
            Check(attempted.SequenceEqual(queued) && tabs.Items.Count == 3 &&
                File.Exists(Path.Combine(queueDestination, "Música_ teste-panda.panda")) &&
                File.Exists(Path.Combine(queueDestination, "Música_ teste (2)-panda.panda")),
                "Download queue saves by title, avoids name collisions, and advances past an error");
            if (encodeMp3)
                Check(Directory.GetFiles(queueDestination, "*.mp3").All(path => new FileInfo(path).Length > 0)
                    && Directory.GetFiles(queueDestination, "*.mp3").Length == 2,
                    "Queue encodes both local WAV fixtures to MP3 using FFmpeg");
            string? requestedModel = null;
            Func<string, string, string, CancellationToken, Task<StemSeparationResult>> localSeparate = (input, output, model, token) =>
            {
                requestedModel = model;
                return Task.FromResult(new StemSeparationResult("1", model, 0, output, [new StemFileInfo("vocals", "/test.wav", trackPath)], []));
            };
            Run(Invoke(window, "SeparateWavSessionAsync", trackPath, "htdemucs_ft", CancellationToken.None, localSeparate));
            var localTab = (TabItem)tabs.SelectedItem;
            Check(requestedModel == "htdemucs_ft" && tabs.Items.Count == 4,
                "Separate WAV forwards the selected model and creates a new session");
            ((StackPanel)localTab.Header).Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var countBeforeCancel = tabs.Items.Count;
            Func<CancellationToken, Task> cancelIntake = _ => throw new OperationCanceledException();
            Run(Invoke(window, "RunWorkspaceAsync", cancelIntake));
            var workspaceStatus = (TextBlock)typeof(StemMixerWindow).GetField("_workspaceStatus", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Check(tabs.Items.Count == countBeforeCancel && workspaceStatus.Text.Contains("cancelada"),
                "Canceled intake restores the workspace without adding or replacing a session");
            tabs.SelectedIndex = 0;
            var legacy = Path.Combine(root, "Sem análise.panda"); File.Copy(package, legacy);
            using (var zip = ZipFile.Open(legacy, ZipArchiveMode.Update))
            {
                zip.GetEntry("karaoke.json")!.Delete();
                using var writer = new StreamWriter(zip.CreateEntry("karaoke.json").Open());
                writer.Write(JsonSerializer.Serialize(new { format = "panda-karaoke", version = 1, session = "karaoke.pandamix", lyrics = "letra.lrc", vocalsTrack = 0, synchronizationOffsetMs = 0 }));
            }
            Run(Invoke(window, "ImportKaraokePackageAsync", legacy)); extracted.Add(ExtractionFolder(window));
            var autoTrack = Id(window, 0);
            var detectedPreset = typeof(StemMixerWindow).GetMethod("TrackDisplaySettings", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, new object[] { autoTrack })!;
            Check((string?)detectedPreset.GetType().GetProperty("PresetId")!.GetValue(detectedPreset) == "builtin:vocals"
                && (bool)detectedPreset.GetType().GetProperty("PresetWasAutomatic")!.GetValue(detectedPreset)!, "A new vocals track receives its preset automatically from the instrument name");
            Check(((TextBlock)window.FindName("MaestroSummaryEmpty")).Visibility == Visibility.Visible
                && ((TextBlock)window.FindName("KaraokeHarmonyText")).Text == "Nenhum acorde analisado nesta música.",
                "Switching to a song without analysis clears the previous cards");
            var pitchEdit = new VocalPitchReference("1.0", "test", 1, 0.2,
                [new(0.1, 261.63, 60, 0.9), new(0.3, 329.63, 64, 0.9), new(0.5, 392, 67, 0.9)]);
            Call(window, "ApplyManualAnalysisEdits", new[] { new SummarizedChordSegment("D7", null, 0, 1) }, pitchEdit);
            string Id(KaraokeWindow target, int index)
            {
                var row = ((Array)rowsField.GetValue(target)!).GetValue(index)!;
                return (string)row.GetType().GetProperty("Track")!.GetValue(row)!.GetType().GetProperty("Id")!.GetValue(row.GetType().GetProperty("Track")!.GetValue(row))!;
            }
            var stableId = Id(window, 0);
            var ensureReview = typeof(StemMixerWindow).GetMethod("EnsureEventReview", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var originalReview = (TrackEventReview)ensureReview.Invoke(window, new object[] { stableId })!;
            Check(originalReview.Events.Count(e => e.Kind == "note") == 3, "A vocal word retains all of its detected pitch changes for paused inspection");
            var human = originalReview.Clone(); var editedNote = human.Events.Where(e => e.Kind == "note").ElementAt(1);
            var lyricDoc = (KaraokeLyricsDocument)typeof(StemMixerWindow).GetField("_karaokeDoc", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var revision = (string)typeof(StemMixerWindow).Assembly.GetType("MaestriniDev.Services.MusicTutor.MusicEventReview")!
                .GetMethod("LyricsRevision", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { lyricDoc })!;
            editedNote.Label = "F4"; editedNote.LyricScope = "syllable"; editedNote.LyricText = "te";
            editedNote.PhraseText = editedNote.WordText = "Teste"; editedNote.LineIndex = editedNote.WordIndex = 0;
            editedNote.CharacterStart = 3; editedNote.CharacterLength = 2; editedNote.LyricsRevision = revision; editedNote.Reviewed = true; human.Edited = true;
            Call(window, "CommitEventReview", human);
            var stateField = typeof(StemMixerWindow).GetField("_eventReview", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var musicalState = (MusicReviewState)stateField.GetValue(window)!;
            Check(musicalState.OriginalVoiceRuns.Any(r => r.Points.Any(p => p.Midi == 64))
                && ((VocalPitchReference)typeof(StemMixerWindow).GetField("_vocalPitchRef", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!).Points.Any(p => p.Midi == 65),
                "Applying a manual vocal correction preserves the original detected pitch");
            var exportMethod = typeof(StemMixerWindow).GetMethod("BuildReviewedJson", BindingFlags.Instance | BindingFlags.NonPublic)!;
            using (var exported = JsonDocument.Parse((string)exportMethod.Invoke(window, new object[] { true })!))
            {
                var approved = exported.RootElement.GetProperty("tracks").EnumerateArray().SelectMany(t => t.GetProperty("events").EnumerateArray()).ToArray();
                Check(approved.Length == 1 && approved[0].GetProperty("label").GetString() == "F4"
                    && approved[0].GetProperty("lyric").GetProperty("text").GetString() == "te", "Clean JSON exports only approved notes with their manual syllable anchors");
            }
            var docField = typeof(StemMixerWindow).GetField("_karaokeDoc", BindingFlags.Instance | BindingFlags.NonPublic)!;
            docField.SetValue(window, lyricDoc with { Lines = [lyricDoc.Lines[0] with { Text = "Outra revisão da letra" }] });
            using (var stale = JsonDocument.Parse((string)exportMethod.Invoke(window, new object[] { true })!))
                Check(stale.RootElement.GetProperty("tracks").EnumerateArray().All(t => t.GetProperty("events").GetArrayLength() == 0),
                    "Approved export excludes a syllable link after its lyric revision changes");
            docField.SetValue(window, lyricDoc);
            var rhythmReview = new TrackEventReview { TrackId = Id(window, 1), Edited = true, Events = new()
                { new() { Kind = "beat", Label = "Batida", Start = 0, End = 0.02, Reviewed = true },
                  new() { Kind = "beat", Label = "Batida", Start = 0.5, End = 0.52, Reviewed = true } } };
            Call(window, "CommitEventReview", rhythmReview);
            using (var timed = JsonDocument.Parse((string)exportMethod.Invoke(window, new object[] { true })!))
                Check(timed.RootElement.GetProperty("tracks").EnumerateArray().Single(t => t.GetProperty("trackId").GetString() == rhythmReview.TrackId).GetProperty("tempoBpm").GetDouble() == 120,
                    "Clean JSON derives tempo from the reviewed beat positions");
            window.Show(); window.UpdateLayout();
            Call(window, "SeekToKaraokeWord", 0d);
            var pitchPlot = (Canvas)window.FindName("KaraokePitchCanvas");
            Check(pitchPlot.Children.OfType<Border>().Select(b => (b.Child as TextBlock)?.Text).Contains("F4"),
                "Clicking a word while stopped renders editable note labels on its pitch graph");
            var originalRun = JsonSerializer.SerializeToElement(new { analysisId = "original", trackId = stableId, results = new { } });
            var secondRun = JsonSerializer.SerializeToElement(new { analysisId = "second", trackId = stableId, results = new { } });
            Call(window, "RecordInstrumentAnalysis", stableId, originalRun); Call(window, "RecordInstrumentAnalysis", stableId, secondRun);
            typeof(StemMixerWindow).GetField("_songParts", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window,
                JsonSerializer.SerializeToElement(new { schemaVersion = 1, engine = "msaf-foote", durationSeconds = 1, boundaries = Array.Empty<double>() }));
            Call(window, "ReplaceChordUniversally", "D7", "Em7");
            Run(Invoke(window, "UndoMusicAsync"));
            Check(((ListBox)window.FindName("KaraokeChordList")).Items[0].ToString()!.Contains("D7"), "Undo restores the previous universal chord spelling");
            Run(Invoke(window, "RedoMusicAsync"));
            Check(((ListBox)window.FindName("KaraokeChordList")).Items[0].ToString()!.Contains("Em7"), "Redo reapplies the universal chord replacement");
            new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            var arrangement = (Window)typeof(StemMixerWindow).GetMethod("CreateArrangementWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
            Check(((TabControl)arrangement.Content).Items.Count == 3, "Arrangement exposes separate chords, song-parts and lyrics-with-chords tabs"); arrangement.Close();
            var wave = new InstrumentWaveformView(); var waveStack = (Grid)wave.Content;
            var zoom = ((WrapPanel)waveStack.Children[0]).Children.OfType<Slider>().First();
            var plot = (System.Windows.Controls.Canvas)((ScrollViewer)waveStack.Children[1]).Content;
            zoom.Value = 2; var firstWidth = plot.Width; zoom.Value = 4;
            Check(plot.Width == firstWidth * 2, "Instrument waveform zoom changes the navigable waveform width");
            wave.AudioPath = trackPath;
            var ready = new TaskCompletionSource();
            typeof(InstrumentWaveformView).GetEvent("Ready", BindingFlags.Instance | BindingFlags.NonPublic)!.GetAddMethod(true)!.Invoke(wave, new object[] { new Action(() => ready.TrySetResult()) });
            var waveHost = new Window { Content = wave, Width = 700, Height = 260 }; waveHost.Show(); Run(ready.Task);
            var overlay = new[] { new MusicReviewEvent { Id = "note-overlay", Kind = "note", Label = "C4", Midi = 60, Start = 0, End = 0.2 },
                new MusicReviewEvent { Id = "chord-overlay", Kind = "chord", Label = "C", Start = 0, End = 1 }, new MusicReviewEvent { Id = "beat-overlay", Kind = "beat", Label = "Batida", Start = 0.2, End = 0.22 } };
            typeof(InstrumentWaveformView).GetMethod("SetEvents", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(wave, new object[] { overlay });
            Run(Task.Delay(250));
            typeof(InstrumentWaveformView).GetMethod("SetPosition", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(wave, new object[] { 0.1d });
            Check(plot.Children.OfType<Border>().Count(b => b.Background == System.Windows.Media.Brushes.Gold) == 2,
                "Waveform overlays highlight the active note and chord with the same playback position");
            string? editOverlay = null; double overlaySeek = -1;
            typeof(InstrumentWaveformView).GetEvent("Seek", BindingFlags.Instance | BindingFlags.NonPublic)!.GetAddMethod(true)!.Invoke(wave, new object[] { new Action<double>(t => overlaySeek = t) });
            typeof(InstrumentWaveformView).GetEvent("EditEvent", BindingFlags.Instance | BindingFlags.NonPublic)!.GetAddMethod(true)!.Invoke(wave, new object[] { new Action<string>(id => editOverlay = id) });
            var noteOverlay = plot.Children.OfType<Border>().First();
            noteOverlay.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            ((MenuItem)noteOverlay.ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(overlaySeek == 0 && editOverlay == "note-overlay", "Waveform events expose click-to-seek and contextual editing by stable event ID");
            var resizeType = typeof(StemMixerWindow).Assembly.GetType("MaestriniDev.Windows.ResizeDeferral")!;
            resizeType.GetMethod("Attach", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { waveHost });
            var attached = (DependencyProperty)resizeType.GetField("AttachedProperty", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var deferral = waveHost.GetValue(attached);
            resizeType.GetMethod("Begin", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(deferral, null);
            var frozenWidth = wave.Width;
            var drawCount = typeof(InstrumentWaveformView).GetProperty("DrawCount", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var beforeResize = (long)drawCount.GetValue(wave)!;
            Check(waveHost.Content is Image { Source: not null } && !ReferenceEquals(waveHost.Content, wave), "Native resize replaces the full visual tree with a static bitmap preview");
            waveHost.Width += 120; zoom.Value = 8; Run(Task.Delay(250));
            Check(wave.Width == frozenWidth && (long)drawCount.GetValue(wave)! == beforeResize,
                "Window resize freezes content layout and defers graph redraw until release");
            resizeType.GetMethod("End", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(deferral, null);
            Run(Task.Delay(300));
            Check(double.IsNaN(wave.Width) && (long)drawCount.GetValue(wave)! > beforeResize,
                "Releasing resize restores stretch layout and redraws the graph");
            waveHost.Close();
            var combinedScroll = (ScrollViewer)window.FindName("CombinedLyricsScroll");
            DependencyObject? combinedTab = combinedScroll; while (combinedTab is not null && combinedTab is not TabItem) combinedTab = LogicalTreeHelper.GetParent(combinedTab);
            ((TabItem)combinedTab!).IsSelected = true; window.UpdateLayout(); Call(window, "RebuildCombinedLyrics");
            var combinedPanel = (StackPanel)window.FindName("CombinedLyricsPanel");
            Check(combinedPanel.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Grid>()).Any(p => p.RowDefinitions.Count == 2 && p.Children.Count == 2 && p.Children[0] is WrapPanel && p.Children[1] is Button),
                "The main lyrics panel offers vertically stacked chord and word cells");
            var lyricPresentation = typeof(StemMixerWindow).Assembly.GetType("MaestriniDev.Windows.ChordLyricPresentation")!;
            var alignedRow = (WrapPanel)lyricPresentation.GetMethod("Row", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
            alignedRow.Width = 260;
            (Grid Cell, Button Lyric) MakeCell(string word, (string Label, double Time)[] labels) => ((Grid, Button))lyricPresentation.GetMethod("Cell", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null,
                new object[] { word, labels, new Action<double>(_ => { }), new Action(() => { }) })!;
            var emptyWord = MakeCell("sem acorde", Array.Empty<(string, double)>());
            var denseWord = MakeCell("com acorde", Enumerable.Range(0, 6).Select(i => ("C#m7(9)", (double)i)).ToArray());
            emptyWord.Cell.Width = denseWord.Cell.Width = 110; alignedRow.Children.Add(emptyWord.Cell); alignedRow.Children.Add(denseWord.Cell);
            var alignedHost = new Window { Content = alignedRow, Width = 310, Height = 420 }; alignedHost.Show(); alignedHost.UpdateLayout(); Run(Task.Delay(40));
            Check(denseWord.Lyric.TranslatePoint(new Point(), denseWord.Cell).Y > 34
                && Math.Abs(denseWord.Lyric.TranslatePoint(new Point(), denseWord.Cell).Y - emptyWord.Lyric.TranslatePoint(new Point(), emptyWord.Cell).Y) < 0.5,
                "Words without chords keep the same baseline even when adjacent chord badges wrap to several rows");
            var chordBadge = ((WrapPanel)denseWord.Cell.Children[0]).Children.OfType<Button>().First();
            Check(chordBadge.Foreground != denseWord.Lyric.Foreground && chordBadge.Background != denseWord.Lyric.Background && chordBadge.FontSize != denseWord.Lyric.FontSize,
                "Chord badges and lyrics have distinct colors, backgrounds and type sizes"); alignedHost.Close();
            var auxiliary = new Window { Content = new Grid(), Width = 350, Height = 200 }; auxiliary.Show(); auxiliary.UpdateLayout();
            Check(auxiliary.GetValue(attached) is not null, "Resize optimization automatically attaches to auxiliary modal windows");
            var auxiliaryContent = auxiliary.Content; var auxiliaryDeferral = auxiliary.GetValue(attached);
            resizeType.GetMethod("Begin", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(auxiliaryDeferral, null);
            Check(auxiliary.Content is Image, "Auxiliary windows also detach their heavy content while resizing");
            resizeType.GetMethod("End", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(auxiliaryDeferral, null);
            Check(ReferenceEquals(auxiliary.Content, auxiliaryContent), "Ending an auxiliary resize restores the exact original content"); auxiliary.Close();
            var beforeRemoval = typeof(StemMixerWindow).GetMethod("CapturePackageSession", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
            var removal = (KaraokeWindow)Activator.CreateInstance(typeof(KaraokeWindow), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { beforeRemoval }, null)!; removal.Show(); Run(Task.Delay(150));
            var beforeCount = ((Array)rowsField.GetValue(removal)!).Length;
            var deletedId = Id(removal, 0); var survivor = Id(removal, 1);
            Run(Invoke(removal, "DeleteTrackAsync", deletedId));
            var afterRemoval = typeof(StemMixerWindow).GetMethod("CapturePackageSession", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(removal, null)!;
            Check(((Array)rowsField.GetValue(removal)!).Length == beforeCount - 1 && Id(removal, 0) == survivor && File.Exists(trackPath), "Deleting a track preserves surviving stable IDs and never deletes source audio");
            Check(typeof(StemMixerWindow).GetField("_karaokeDoc", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(removal) is not null, "Deleting a vocal track retains the song lyrics");
            Run(Invoke(removal, "UndoMusicAsync"));
            Check(((Array)rowsField.GetValue(removal)!).Length == beforeCount && Id(removal, 0) == deletedId, "Undo restores the deleted track with its original stable ID and position");
            Run(Invoke(removal, "RedoMusicAsync"));
            Check(((Array)rowsField.GetValue(removal)!).Length == beforeCount - 1 && Id(removal, 0) == survivor, "Redo removes the same track without disturbing the surviving ID");
            removal.Close();
            var reviewWindowType = typeof(StemMixerWindow).Assembly.GetType("MaestriniDev.Windows.MusicEventReviewWindow")!;
            var freshWordSession = typeof(StemMixerWindow).GetMethod("CreateWavSession", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { new[] { trackPath } })!;
            var wordController = (KaraokeWindow)Activator.CreateInstance(typeof(KaraokeWindow), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { freshWordSession }, null)!;
            wordController.Show(); Run(Task.Delay(120)); typeof(StemMixerWindow).GetField("_vocalsTrackIndex", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(wordController, 0);
            var wordDocument = new KaraokeLyricsDocument("1", "pt", "test", "test", 1, new[] { new KaraokeLine(0, 0.8, "cantar", new[] { new KaraokeWord("cantar", 0, 0.8) }) }, Array.Empty<string>());
            Call(wordController, "ApplyKaraokeDocument", wordDocument, "Teste de palavras", false);
            var lyricsEditor = (TextBox)wordController.FindName("KaraokeEditorBox");
            lyricsEditor.Text = "Rascunho local";
            Call(wordController, "ApplySyllableDocument", wordDocument, wordDocument with { LatencyMs = 2 });
            Check(lyricsEditor.Text == "Rascunho local", "Syllable analysis preserves the pending lyrics draft");
            var undoField = typeof(StemMixerWindow).GetField("_musicUndo", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var history = (System.Collections.IList)undoField.GetValue(wordController)!;
            var undoCount = history.Count;
            Run(Invoke(wordController, "ImportKaraokePackageAsync", Path.Combine(root, "missing.panda")));
            Check(undoCount > 0 && history.Count == undoCount && lyricsEditor.Text == "Rascunho local",
                "Failed package import preserves undo history and the current draft");
            var standalone = typeof(StemMixerWindow).GetMethod("CaptureStandaloneSession", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(wordController, null)!;
            var savedKaraoke = standalone.GetType().GetProperty("SavedKaraoke")!.GetValue(standalone)!;
            Check((string?)savedKaraoke.GetType().GetProperty("Draft")!.GetValue(savedKaraoke) == "Rascunho local",
                "Saving a standalone session captures the active lyric draft");
            Call(wordController, "ApplyKaraokeDocument", wordDocument, "Teste de palavras", false);
            var wordTrackId = Id(wordController, 0); Call(wordController, "OpenEventReview", wordTrackId, 0d, null!);
            var wordEditor = application.Windows.Cast<Window>().Single(w => w.GetType() == reviewWindowType && w.Owner == wordController);
            object? WordEdit(string method, params object?[] args) => reviewWindowType.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(wordEditor, args);
            var wordGrid = (DataGrid)reviewWindowType.GetField("_grid", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(wordEditor)!;
            var wordGraph = (InstrumentWaveformView)reviewWindowType.GetField("_graph", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(wordEditor)!;
            ((CheckBox)typeof(InstrumentWaveformView).GetField("_snapRhythm",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(wordGraph)!).IsChecked=false;
            ((CheckBox)typeof(InstrumentWaveformView).GetField("_snapLyrics",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(wordGraph)!).IsChecked=false;
            var seedWord = ((TrackEventReview)WordEdit("GetDraft")!).Events.Single(e => e.Kind == "word");
            Check(seedWord.Label == "cantar" && seedWord.Start == 0 && seedWord.End == 0.8, "Review graph and table receive word events in the track audio clock");
            WordEdit("SelectEvent", seedWord.Id, null); WordEdit("SplitSelected", 0.4d);
            var splitWords = ((TrackEventReview)WordEdit("GetDraft")!).Events.Where(e => e.Kind == "word").ToArray();
            Check(splitWords.Length == 2 && splitWords[0].Label == "can" && splitWords[1].Label == "tar", "Splitting a word updates its text segments and the chronological table");
            Run(Task.Delay(200));
            var wordPlot = (Canvas)typeof(InstrumentWaveformView).GetField("_plot", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(wordGraph)!;
            wordEditor.UpdateLayout();
            for(var graphWait=0;graphWait<100&&!wordPlot.Children.OfType<Border>().Any(b=>b.ToolTip is string tip&&tip.StartsWith("tar ·"));graphWait++)Run(Task.Delay(50));
            var dragWord = wordPlot.Children.OfType<Border>().Single(b => b.ToolTip is string tooltip && tooltip.StartsWith("tar ·"));
            var wordHandle = ((Grid)dragWord.Child).Children.OfType<Thumb>().Single(); var wordDelta = wordPlot.Width * 0.05;
            wordHandle.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            wordHandle.RaiseEvent(new DragDeltaEventArgs(wordDelta, 0) { RoutedEvent = Thumb.DragDeltaEvent });
            wordHandle.RaiseEvent(new DragCompletedEventArgs(wordDelta, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            Check(Math.Abs(((TrackEventReview)WordEdit("GetDraft")!).Events.Single(e => e.Id == splitWords[1].Id).End - 0.85) < 0.0001, "Dragging a word preserves its duration while changing its table timestamps");
            WordEdit("MarkReviewed", true);
            Check(((TrackEventReview)WordEdit("GetDraft")!).Events.All(e => e.Reviewed), "Review-all marks all visible word events in one action");
            WordEdit("UndoEdit"); Check(((TrackEventReview)WordEdit("GetDraft")!).Events.Any(e => !e.Reviewed), "Batch review can be undone"); WordEdit("RedoEdit");
            var appliedWords = (TrackEventReview)WordEdit("GetDraft")!; Call(wordController, "CommitEventReview", appliedWords);
            var actualWords = (KaraokeLyricsDocument)docField.GetValue(wordController)!;
            Check(actualWords.Lines[0].Text == "cantar" && actualWords.Lines[0].Words.Count == 2 && actualWords.Lines[0].Words[1].JoinWithPrevious
                && Math.Abs(actualWords.Lines[0].Words[1].Start - 0.45) < 0.0001 && ((MusicReviewState)stateField.GetValue(wordController)!).OriginalLyrics!.Lines[0].Words.Count == 1,
                "Applying edited words updates synchronized lyrics and preserves the original document");
            WordEdit("AcceptApplied", ((MusicReviewState)stateField.GetValue(wordController)!).Tracks[wordTrackId]); WordEdit("UpdateLyricsContext", actualWords);
            var transportPlaying = false; double playedFrom = -1; var pauseCount = 0;
            WordEdit("ConfigureTransport", new Func<double, string, Task>((time, _) => { playedFrom = time; transportPlaying = true; return Task.CompletedTask; }),
                new Func<Task>(() => { pauseCount++; transportPlaying = false; return Task.CompletedTask; }), new Func<string, (double?, bool)>(_ => (0.45, transportPlaying)));
            var listenWord = ((TrackEventReview)WordEdit("GetDraft")!).Events.Where(e => e.Kind == "word").Last(); WordEdit("SelectEvent", listenWord.Id, null);
            Run((Task)WordEdit("PlayReviewAsync", true)!); Run((Task)WordEdit("PlayReviewAsync", false)!);
            Check(Math.Abs(playedFrom - 0.45) < 0.0001 && pauseCount == 1, "Editor play and pause use the selected event timestamp and shared transport (test double)");
            var scoreReview = ((MusicReviewState)stateField.GetValue(wordController)!).Tracks[wordTrackId].Clone();
            scoreReview.Events.Add(new MusicReviewEvent { Id = "score-C4", Kind = "note", Label = "C4", Start = 0, End = 0.4, Reviewed = true, LyricText="can", LyricScope="syllable", CharacterStart=0, CharacterLength=3, LineIndex=0, WordIndex=0, LyricsRevision=scoreReview.SourceLyricsRevision });
            scoreReview.Events.Add(new MusicReviewEvent { Id = "score-E4", Kind = "note", Label = "E4", Start = 0.45, End = 0.85, Reviewed = true });
            scoreReview.Events.Add(new MusicReviewEvent { Id = "score-pending", Kind = "note", Label = "G4", Start = 0.9, End = 0.95, Reviewed = false });
            Call(wordController, "CommitEventReview", scoreReview); WordEdit("AcceptApplied", ((MusicReviewState)stateField.GetValue(wordController)!).Tracks[wordTrackId]);
            Call(wordController, "CommitEventReview", new TrackEventReview { TrackId = "master", TimeBase = "timeline", Events = new()
            { new() { Id = "score-Am", Kind = "chord", Label = "Am", Start = 0, End = 0.4, Reviewed = true }, new() { Id = "score-D7", Kind = "chord", Label = "D7", Start = 0.45, End = 0.85, Reviewed = true } } });
            var sheetSource = typeof(StemMixerWindow).GetMethod("CaptureLeadSheetSource", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(wordController, new object[] { wordTrackId, "master" })!;
            var sourceEvents = ((System.Collections.IEnumerable)sheetSource.GetType().GetProperty("Events")!.GetValue(sheetSource)!).Cast<MusicReviewEvent>().ToArray();
            Check(sourceEvents.Count(e => e.Kind == "note") == 2 && sourceEvents.Count(e => e.Kind == "word") == 2 && sourceEvents.Count(e => e.Kind == "chord") == 2 && sourceEvents.All(e => e.Reviewed),
                "Lead-sheet capture combines reviewed voice notes, revised syllables and master chords while excluding pending events");
            var fullPlan=(System.Collections.IEnumerable)typeof(StemMixerWindow).GetMethod("BuildFullAnalysisSteps",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(wordController,new object[]{true,true,true,true,true,true,(int)typeof(StemMixerWindow).GetField("_packageLoadGeneration",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(wordController)!})!;
            var planNames=fullPlan.Cast<object>().Select(step=>(string)step.GetType().GetProperty("Name")!.GetValue(step)!).ToArray();
            Check(planNames.First()=="Letra e sincronia" && planNames.Any(n=>n.StartsWith("Ritmo e acordes")) && planNames.Any(n=>n=="Partes da música") && planNames.Last().StartsWith("Maestro"),"Full song analysis schedules lyrics, voice, chords, track rhythm, structure and Maestro in dependency order");
            var scoreWindow = (Window)typeof(StemMixerWindow).GetMethod("CreateReviewedLeadSheetWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(wordController, null)!;
            var scoreTabs = (TabControl)scoreWindow.GetType().GetField("_tabs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scoreWindow)!;
            Check(scoreTabs.Items.Count == 2, "Score preview offers separate Real Book and time-spaced lyric/chord tabs");
            var scoreOutput = Path.Combine(root, "reports"); Directory.CreateDirectory(scoreOutput);
            var scoreOutputPath = Path.Combine(scoreOutput, "voice-score.pdf"); var chordOutputPath = Path.Combine(scoreOutput, "lyrics-chords.pdf");
            scoreWindow.GetType().GetMethod("ExportForValidation", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(scoreWindow, new object[] { scoreOutputPath, chordOutputPath });
            Check(File.ReadAllText(scoreOutputPath).StartsWith("%PDF-1.4") && File.ReadAllText(chordOutputPath).StartsWith("%PDF-1.4"),
                "Score preview exports both actual PDF variants from the reviewed session data");
            scoreWindow.Show(); scoreWindow.UpdateLayout(); Run(Task.Delay(100));
            var scoreBusy = scoreWindow.GetType().GetField("_busy", BindingFlags.Instance | BindingFlags.NonPublic)!;
            for (var previewWait = 0; previewWait < 300 && (bool)scoreBusy.GetValue(scoreWindow)!; previewWait++) Run(Task.Delay(50));
            var scoreViews = (Array)scoreWindow.GetType().GetField("_views", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scoreWindow)!;
            var scoreBrowser = scoreViews.GetValue(0);
            if (scoreBrowser is FrameworkElement browserElement && scoreBrowser.GetType().GetProperty("CoreWebView2")!.GetValue(scoreBrowser) is not null)
            {
                Check(browserElement.ActualWidth > 500 && browserElement.ActualHeight > 200, "The native PDF preview receives a usable stretched viewport");
                var core=scoreBrowser.GetType().GetProperty("CoreWebView2")!.GetValue(scoreBrowser)!;
                string Script(string js) { var task=(Task<string>)core.GetType().GetMethod("ExecuteScriptAsync")!.Invoke(core,new object[]{js})!; Run(task); return task.Result; }
                for(var scoreReady=0;scoreReady<100 && Script("document.querySelectorAll('.hit').length")=="0";scoreReady++)Run(Task.Delay(30));
                scoreWindow.GetType().GetField("_position",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(scoreWindow,(Func<double>)(()=>0.1));
                Run(Task.Delay(180));
                Check(Script("document.querySelectorAll('.note.active').length")=="1" && Script("document.querySelectorAll('.chord.active').length")=="1" && Script("document.querySelectorAll('.lyric.active').length")=="1", "Interactive score highlights the current vocal note, syllable and chord");
                scoreWindow.GetType().GetField("_position",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(scoreWindow,(Func<double>)(()=>0.95));Run(Task.Delay(120));
                Check(Script("document.querySelectorAll('.note.active').length")=="0", "Vocal highlight clears in a rest");
                scoreWindow.GetType().GetField("_position",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(scoreWindow,(Func<double>)(()=>0.1));Run(Task.Delay(120));
                Check(Script("document.querySelectorAll('.note.active').length")=="1", "Interactive score follows a backwards seek");
                wordEditor.GetType().GetMethod("SetVisibleKinds",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(wordEditor,new object[]{false,true,true});
                Script("document.querySelectorAll('.note')[1].dispatchEvent(new MouseEvent('click',{bubbles:true}))");Run(Task.Delay(140));
                Check(wordEditor.GetType().GetField("_grid",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(wordEditor) is DataGrid scoreGrid && scoreGrid.SelectedItem is MusicReviewEvent {Id:"score-E4"}, "Clicking a score note selects its stable source event in the review table");
                var previewScoreBytes = (byte[])scoreWindow.GetType().GetField("_score", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scoreWindow)!;
                Check(previewScoreBytes.SequenceEqual(File.ReadAllBytes(scoreOutputPath)), "The initialized PDF preview shows the exact same score bytes exported to PDF");
                void WaitScore()
                {
                    Run(Task.Delay(120));
                    for(var scoreEditWait=0;scoreEditWait<150 && ((bool)scoreBusy.GetValue(scoreWindow)! || Script("document.readyState").Contains("loading"));scoreEditWait++)Run(Task.Delay(35));
                    Run(Task.Delay(180));
                }
                void ScoreEdit(string selector,string value)
                {
                    Script($"document.querySelector({JsonSerializer.Serialize(selector)}).dispatchEvent(new MouseEvent('dblclick',{{bubbles:true}}))");
                    Check(Script("!!document.querySelector('#score-edit')")=="true", "Double-click opens an inline score editor");
                    Script($"document.querySelector('#score-edit').value={JsonSerializer.Serialize(value)};document.querySelector('#score-edit').dispatchEvent(new KeyboardEvent('keydown',{{key:'Enter',bubbles:true}}))");WaitScore();
                }
                TrackEventReview ScoreDraft()=>(TrackEventReview)wordEditor.GetType().GetMethod("GetDraft",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(wordEditor,null)!;
                ScoreEdit(".note","D4");
                Check(ScoreDraft().Events.Single(e=>e.Id=="score-C4").Label=="D4", "Editing a preview note updates the review table with its stable ID");
                ScoreEdit(".lyric","canx");
                Check(((KaraokeLyricsDocument)docField.GetValue(wordController)!).Lines[0].Words[0].Text=="canx", "Editing a preview syllable updates karaoke lyrics and waveform events");
                var scoreUndo=(Button)scoreWindow.GetType().GetField("_undoScore",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(scoreWindow)!;
                var scoreRedo=(Button)scoreWindow.GetType().GetField("_redoScore",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(scoreWindow)!;
                scoreUndo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScore();
                Check(((KaraokeLyricsDocument)docField.GetValue(wordController)!).Lines[0].Words[0].Text=="can", "Score undo restores the original syllable");
                scoreRedo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScore();
                Check(((KaraokeLyricsDocument)docField.GetValue(wordController)!).Lines[0].Words[0].Text=="canx", "Score redo restores the corrected syllable");
                ScoreEdit(".chord","F");
                Check(((MusicReviewState)stateField.GetValue(wordController)!).Tracks["master"].Events.First(e=>e.Kind=="chord").Label=="F", "Editing a preview chord updates the applied harmony");
                ScoreEdit(".note","INVALID_NOTE");
                Check(ScoreDraft().Events.Single(e=>e.Id=="score-C4").Label=="D4", "Invalid inline pitch leaves the previous reviewed event unchanged");
                void DragScore(string selector,double delta,string edge="move")
                {
                    Script($$"""
                    (()=>{const hit=document.querySelector({{JsonSerializer.Serialize(selector)}});const item=scoreDragConfig.items[Number(hit.dataset.key)];const svg=hit.closest('svg');const points=item.lane.points;
                    function xAt(t){for(let i=1;i<points.length;i++)if(points[i].time>points[i-1].time&&t<=points[i].time)return points[i-1].x+(points[i].x-points[i-1].x)*(t-points[i-1].time)/(points[i].time-points[i-1].time);return points.at(-1).x;}
                    const box=hit.getBBox();function screen(x,y){const p=svg.createSVGPoint();p.x=x;p.y=y;return p.matrixTransform(svg.getScreenCTM());}
                    const a=screen(xAt(item.start),box.y+box.height/2);const b=screen(xAt(item.start+{{delta.ToString(System.Globalization.CultureInfo.InvariantCulture)}}),box.y+box.height/2);
                    const target={{JsonSerializer.Serialize(edge)}}==='move'?hit:svg.querySelector('.timing-handle[data-key="'+item.key+'"][data-edge="'+{{JsonSerializer.Serialize(edge)}}+'"]');
                    target.dispatchEvent(new PointerEvent('pointerdown',{bubbles:true,button:0,pointerId:42,clientX:a.x,clientY:a.y}));document.dispatchEvent(new PointerEvent('pointermove',{bubbles:true,pointerId:42,clientX:b.x,clientY:b.y}));document.dispatchEvent(new PointerEvent('pointerup',{bubbles:true,pointerId:42,clientX:b.x,clientY:b.y}));})();
                    """);WaitScore();
                }
                DragScore(".note",0.125);
                Check(Math.Abs(ScoreDraft().Events.Single(e=>e.Id=="score-C4").Start-0.125)<0.000001,"Dragging a real preview note snaps its start and commits the new timing to the review table");
                scoreUndo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScore();
                Check(ScoreDraft().Events.Single(e=>e.Id=="score-C4").Start==0,"Score timing drag is undoable");
                scoreRedo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScore();
                Check(Math.Abs(ScoreDraft().Events.Single(e=>e.Id=="score-C4").Start-0.125)<0.000001,"Score timing drag can be redone");
                DragScore(".note",0.125,"end");
                Check(Math.Abs(ScoreDraft().Events.Single(e=>e.Id=="score-C4").End-0.625)<0.000001,"Dragging the note end handle changes duration on the BPM grid");
                scoreUndo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScore();
                DragScore(".lyric",0.125);
                Check(ScoreDraft().Events.Single(e=>e.Id=="score-C4").LyricStart is double draggedLyric&&Math.Abs(draggedLyric-0.25)<0.000001&&Math.Abs(ScoreDraft().Events.Single(e=>e.Id=="score-C4").Start-0.125)<0.000001,"Dragging a syllable stores its own timing without moving the vocal pitch event");
                var manualMarkers=(IEnumerable<(string Text,double Start,double End)>)typeof(StemMixerWindow).GetMethod("ReviewSyllables",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(wordController,new object[]{wordTrackId,"source"})!;
                Check(manualMarkers.Any(s=>s.Text=="canx"&&Math.Abs(s.Start-0.25)<0.000001),"Waveform syllable overlays follow the independent timing edited in the score");
                var timingPackage=Path.Combine(root,"score-drag.panda");Run(Invoke(wordController,"WritePackageAsync",timingPackage,true));
                Check(File.Exists(timingPackage), ((TextBlock)wordController.FindName("KaraokeStatusText")).Text);
                using(var timingZip=ZipFile.OpenRead(timingPackage)){using var stream=timingZip.GetEntry("karaoke.pandamix")!.Open();using var json=JsonDocument.Parse(stream);var persisted=json.RootElement.GetProperty("review").GetProperty("tracks").GetProperty(wordTrackId).GetProperty("events").EnumerateArray().Single(e=>e.GetProperty("id").GetString()=="score-C4");Check(Math.Abs(persisted.GetProperty("lyricStart").GetDouble()-0.25)<0.000001,"Panda stores the independently dragged syllable timing alongside the original pitch event");}
                scoreUndo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScore();scoreUndo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScore();
                Check(int.Parse(Script("document.querySelectorAll('.beat-guide').length"))>0,"Beat guide lines are visible again in the score preview");
                void PickScore(string selector,bool ctrl=false,bool shift=false)
                {
                    Script($$"""
                    (()=>{const h=document.querySelector({{JsonSerializer.Serialize(selector)}});const r=h.getBoundingClientRect();const args={bubbles:true,button:0,pointerId:71,clientX:r.x+r.width/2,clientY:r.y+r.height/2,ctrlKey:{{ctrl.ToString().ToLowerInvariant()}},shiftKey:{{shift.ToString().ToLowerInvariant()}}};h.dispatchEvent(new PointerEvent('pointerdown',args));document.dispatchEvent(new PointerEvent('pointerup',args));})();
                    """);Run(Task.Delay(60));
                }
                Script("document.querySelector('svg').dispatchEvent(new MouseEvent('click',{bubbles:true}))");PickScore(".note");PickScore(".lyric",true);var secondNoteSelector=JsonSerializer.Deserialize<string>(Script("'#'+document.querySelectorAll('.note')[1].id"))!;PickScore(secondNoteSelector,false,true);
                Check(int.Parse(Script("window.scoreSelectedKeys().length"))>=3,"Shift selects the intervening notes and syllables by musical time");
                Script("document.querySelector('svg').dispatchEvent(new MouseEvent('click',{bubbles:true}))");PickScore(".note");PickScore(".lyric",true);PickScore(secondNoteSelector,true);
                Check(int.Parse(Script("window.scoreSelectedKeys().length"))==3,"Ctrl selects a mixed group of two notes and one syllable");

                var beforeGroup=ScoreDraft().Events.ToDictionary(e=>e.Id,e=>e.Clone());
                DragScore(".note",0.125);
                var afterGroup=ScoreDraft().Events.ToDictionary(e=>e.Id,e=>e.Clone());
                Check(Math.Abs(afterGroup["score-C4"].Start-beforeGroup["score-C4"].Start-0.125)<0.000001&&Math.Abs(afterGroup["score-E4"].Start-beforeGroup["score-E4"].Start-0.125)<0.000001&&Math.Abs((afterGroup["score-E4"].Start-afterGroup["score-C4"].Start)-(beforeGroup["score-E4"].Start-beforeGroup["score-C4"].Start))<0.000001,"Group drag applies one BPM-snapped translation while preserving exact note spacing");
                Check(Math.Abs((afterGroup["score-C4"].End-afterGroup["score-C4"].Start)-(beforeGroup["score-C4"].End-beforeGroup["score-C4"].Start))<0.000001&&afterGroup["score-C4"].LyricStart is double groupLyric&&Math.Abs(groupLyric-0.125)<0.000001,"Mixed group dragging preserves durations and moves independent syllable timing once");
                scoreUndo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScore();
                Check(ScoreDraft().Events.Single(e=>e.Id=="score-C4").Start==beforeGroup["score-C4"].Start&&ScoreDraft().Events.Single(e=>e.Id=="score-E4").Start==beforeGroup["score-E4"].Start,"A single Undo restores every event moved by the group gesture");
                scoreRedo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScore();
                Check(Math.Abs(ScoreDraft().Events.Single(e=>e.Id=="score-E4").Start-afterGroup["score-E4"].Start)<0.000001&&int.Parse(Script("window.scoreSelectedKeys().length"))==3,"Redo restores the complete group and keeps its selection after preview regeneration");
                var groupPackage=Path.Combine(root,"score-group.panda");Run(Invoke(wordController,"WritePackageAsync",groupPackage,true));
                using(var zip=ZipFile.OpenRead(groupPackage)){using var stream=zip.GetEntry("karaoke.pandamix")!.Open();using var json=JsonDocument.Parse(stream);var events=json.RootElement.GetProperty("review").GetProperty("tracks").GetProperty(wordTrackId).GetProperty("events").EnumerateArray().ToArray();Check(Math.Abs(events.Single(e=>e.GetProperty("id").GetString()=="score-E4").GetProperty("start").GetDouble()-afterGroup["score-E4"].Start)<0.000001&&Math.Abs(events.Single(e=>e.GetProperty("id").GetString()=="score-C4").GetProperty("lyricStart").GetDouble()-0.125)<0.000001,"Panda persists the mixed group timing changes together");}
                scoreUndo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitScore();



            }
            else Console.WriteLine("SKIP: Native PDF preview runtime unavailable; both PDF exports were verified");
            scoreWindow.Close();
            WordEdit("SetVisibleKinds", false, true, true);
            Check((bool)WordEdit("ReviewAllAndApply",true)!,"Review ALL applies hidden note types to the main session in one action");
            var approvedState=(MusicReviewState)stateField.GetValue(wordController)!;
            Check(approvedState.Tracks[wordTrackId].Events.Where(e=>e.Kind=="note").All(e=>e.Reviewed)&&!approvedState.Tracks[wordTrackId].Stale,"Batch approval persists reviewed flags and clears the stale analysis gate");
            wordGrid.UpdateLayout();wordGrid.ScrollIntoView(wordGrid.Items.OfType<MusicReviewEvent>().First());wordGrid.UpdateLayout();
            var reviewedColumn=wordGrid.Columns.OfType<DataGridCheckBoxColumn>().Single();
            var oneClickItem=wordGrid.Items.OfType<MusicReviewEvent>().First();
            if(reviewedColumn.GetCellContent(oneClickItem) is CheckBox liveCheck)
            {
                liveCheck.SetCurrentValue(ToggleButton.IsCheckedProperty,false);liveCheck.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));Run(Task.Delay(50));
                Check(!((TrackEventReview)WordEdit("GetDraft")!).Events.Single(e=>e.Id==oneClickItem.Id).Reviewed,"The review checkbox updates its event with one click without entering cell-edit mode");
                liveCheck.SetCurrentValue(ToggleButton.IsCheckedProperty,true);liveCheck.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));Run(Task.Delay(50));
            }
            var beforeSwitch=(TrackEventReview)WordEdit("GetDraft")!;
            ((Delegate)reviewWindowType.GetField("TrackRequested",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(wordEditor)!).DynamicInvoke("master");
            var switchEditors=(System.Collections.IDictionary)typeof(StemMixerWindow).GetField("_eventEditors",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(wordController)!;
            var harmonyEditor=(Window)switchEditors["master"]!;
            Check(!wordEditor.IsVisible&&harmonyEditor.IsVisible,"Switching instruments reuses one visible review window");
            ((Delegate)reviewWindowType.GetField("TrackRequested",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(harmonyEditor)!).DynamicInvoke(wordTrackId);
            Check(wordEditor.IsVisible&&!harmonyEditor.IsVisible&&((TrackEventReview)WordEdit("GetDraft")!).Events.Count==beforeSwitch.Events.Count,"Returning to an instrument restores its cached draft and editor");
            var invalidScoreDraft=beforeSwitch.Clone();invalidScoreDraft.Events.Add(new(){Id="notation-overlap",Kind="note",Label="G4",Start=0.2,End=0.3,Reviewed=true});WordEdit("Load",invalidScoreDraft,false);
            var independentPreview=(Window)typeof(StemMixerWindow).GetMethod("CreateReviewedLeadSheetWindow",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(wordController,null)!;
            ((CheckBox)independentPreview.GetType().GetField("_detailed",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(independentPreview)!).IsChecked=false;
            independentPreview.Show();Run(Task.Delay(150));
            for(var independentWait=0;independentWait<180&&(bool)independentPreview.GetType().GetField("_busy",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(independentPreview)!;independentWait++)Run(Task.Delay(40));
            Check(independentPreview.GetType().GetField("_score",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(independentPreview) is null&&independentPreview.GetType().GetField("_lyrics",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(independentPreview) is byte[]{Length:>500},"Lyric PDF still renders when the reviewed vocal staff cannot be generated");
            independentPreview.Close();WordEdit("AcceptApplied",beforeSwitch);
            var beforeSyllableNotes=((TrackEventReview)WordEdit("GetDraft")!).Events.Where(e=>e.Kind=="note").Select(e=>new{e.Id,e.Start,e.End,e.Label,e.Reviewed}).ToArray();
            var syllableOriginal=(KaraokeLyricsDocument)docField.GetValue(wordController)!;
            var syllableAugmented=syllableOriginal with{Lines=syllableOriginal.Lines.Select(l=>l with{Words=l.Words.Select(w=>w with{Syllables=new[]{new KaraokeSyllable(w.Text,w.Start,w.End,0,w.Text.Length,0.9)}}).ToArray()}).ToArray()};
            Call(wordController,"ApplySyllableDocument",syllableOriginal,syllableAugmented);
            Check(JsonSerializer.Serialize(beforeSyllableNotes)==JsonSerializer.Serialize(((TrackEventReview)WordEdit("GetDraft")!).Events.Where(e=>e.Kind=="note").Select(e=>new{e.Id,e.Start,e.End,e.Label,e.Reviewed})),"Adding syllable timing preserves manually reviewed notes in both session and open editor");
            var wordPdf = Path.Combine(root, "reports", "palavras-editor-validacao.pdf"); Directory.CreateDirectory(Path.GetDirectoryName(wordPdf)!); WordEdit("ExportReviewPdf", wordPdf);
            Check(File.Exists(wordPdf) && new FileInfo(wordPdf).Length > 1000, "PDF export includes the edited word timeline and loaded audio waveform");
            var wordPackage = Path.Combine(root, "edited-words.panda"); Run(Invoke(wordController, "WritePackageAsync", wordPackage, true));
            wordEditor.Close(); Run(Invoke(wordController, "ImportKaraokePackageAsync", wordPackage)); extracted.Add(ExtractionFolder(wordController));
            Check(((KaraokeLyricsDocument)docField.GetValue(wordController)!).Lines.SelectMany(l=>l.Words).All(w=>w.Syllables is {Count:>0})&&((MusicReviewState)stateField.GetValue(wordController)!).LyricsAnalyses.Count>0,"Panda restores timed syllables plus the raw alignment result and original lyrics");
            var reopenedWords = (KaraokeLyricsDocument)docField.GetValue(wordController)!;
            Check(reopenedWords.Lines[0].Words.Count == 2 && reopenedWords.Lines[0].Words[1].JoinWithPrevious
                && ((MusicReviewState)stateField.GetValue(wordController)!).OriginalLyrics!.Lines[0].Text == "cantar", "Panda round trip restores edited word boundaries, syllable joining and original lyrics");
            var scoreRoundTrip=(MusicReviewState)stateField.GetValue(wordController)!;
            Check(scoreRoundTrip.Tracks.Values.SelectMany(t=>t.Events).Any(e=>e.Id=="score-C4"&&e.Label=="D4") && scoreRoundTrip.Tracks["master"].Events.Any(e=>e.Kind=="chord"&&e.Label=="F"), "Panda round trip preserves inline score pitch and chord corrections");
            Check(reopenedWords.Lines[0].Words[0].Text=="canx", "Panda round trip retains the corrected syllable text from the score");
            var persistedScoreLayout = typeof(StemMixerWindow).GetField("_viewLayout", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(wordController)!;
            Check(persistedScoreLayout.GetType().GetProperty("LeadSheet")!.GetValue(persistedScoreLayout) is not null, "Panda restores the lead-sheet tempo, meter, source selections and layout preferences");
            Run(Invoke(wordController, "RequestCloseAsync"));

            var sameTime = new TrackEventReview { TrackId = stableId, Events = new()
                { new() { Id = "lower", Start = 0, End = 0.2, Kind = "note", Label = "C4", Midi = 60 },
                  new() { Id = "upper", Start = 0, End = 0.2, Kind = "note", Label = "E4", Midi = 64 } } };
            var reviewWindow = (Window)Activator.CreateInstance(reviewWindowType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new object?[] { "Teste", sameTime, lyricDoc, "{}", 0.1d, new Func<double, double?>(t => t),
                    new Func<string, Window, CancellationToken, Task<TrackEventReview?>>((_, _, _) => Task.FromResult<TrackEventReview?>(null)),
                    Array.Empty<TrackEventReview>(), "upper", null, null }, null)!;
            var reviewGrid = (DataGrid)reviewWindowType.GetField("_grid", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reviewWindow)!;
            Check(((MusicReviewEvent)reviewGrid.SelectedItem).Id == "upper",
                "Editing a polyphonic waveform selects the clicked event ID instead of another note at the same time");
            reviewWindow.Show(); reviewWindow.UpdateLayout();
            var editGraph = (InstrumentWaveformView)reviewWindowType.GetField("_graph", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reviewWindow)!;
            reviewWindowType.GetMethod("SelectGraphEvent", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(reviewWindow, new object[] { "lower", false });
            Check(((MusicReviewEvent)reviewGrid.SelectedItem).Id == "lower", "Graph selection selects and scrolls to the corresponding table row");
            reviewGrid.SelectedItem = reviewGrid.Items.Cast<object>().OfType<MusicReviewEvent>().Single(e => e.Id == "upper");
            var selectedIdsField = typeof(InstrumentWaveformView).GetField("_selectedIds", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Check(((HashSet<string>)selectedIdsField.GetValue(editGraph)!).SetEquals(new[] { "upper" }), "Table selection immediately highlights the corresponding graph event");
            reviewWindowType.GetMethod("SelectGraphEvent", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(reviewWindow, new object[] { "lower", true });
            Check(reviewGrid.SelectedItems.Count == 2, "Extended graph selection preserves both selected table rows");
            reviewWindowType.GetMethod("MergeSelected", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(reviewWindow, new object[] { "D4" });
            var joinedDraft = (TrackEventReview)reviewWindowType.GetMethod("GetDraft", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(reviewWindow, null)!;
            Check(joinedDraft.Events.Count == 1 && joinedDraft.Events[0].Label == "D4" && joinedDraft.Events[0].MergedFrom.Length == 2 && sameTime.Events.Count == 2,
                "Editor joins selected notes into a new draft event while keeping original input intact");
            object? Edit(string method, params object?[] args) => reviewWindowType.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(reviewWindow, args);
            Edit("UndoEdit");
            Check(((TrackEventReview)Edit("GetDraft")!).Events.Count == 2, "Editor Undo restores both notes after joining");
            Edit("RedoEdit");
            var restoredJoin = (TrackEventReview)Edit("GetDraft")!;
            Check(restoredJoin.Events.Count == 1 && restoredJoin.Events[0].Label == "D4", "Editor Redo reapplies the joined note");
            ((System.Collections.IList)reviewGrid.ItemsSource).Add(new MusicReviewEvent { Id = "later", Kind = "note", Label = "A4", Midi = 69, Start = 0.6, End = 0.8 }); Run(Task.Delay(30));
            Edit("SelectEvent", restoredJoin.Events[0].Id, null); Edit("SplitSelected", 0.1d);
            var sortedStarts = reviewGrid.Items.OfType<MusicReviewEvent>().Select(e => e.Start).ToArray();
            Check(sortedStarts.SequenceEqual(sortedStarts.Order()) && sortedStarts.SequenceEqual(new[] { 0d, 0.1d, 0.6d }), "Splitting inserts the new event at its chronological position ahead of later notes");
            Edit("UndoEdit"); Check(((TrackEventReview)Edit("GetDraft")!).Events.Count == 2, "A split can also be undone"); Edit("RedoEdit");
            var firstNote = ((TrackEventReview)Edit("GetDraft")!).Events[0];
            Edit("SelectEvent", firstNote.Id, null);
            reviewGrid.CurrentCell = new DataGridCellInfo(reviewGrid.SelectedItem, reviewGrid.Columns[1]);
            Check((string?)typeof(InstrumentWaveformView).GetField("_boundaryEdge", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editGraph) == "start", "Selecting the start-time cell activates the matching waveform boundary");
            ((CheckBox)typeof(InstrumentWaveformView).GetField("_snapRhythm",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(editGraph)!).IsChecked=false;
            ((CheckBox)typeof(InstrumentWaveformView).GetField("_snapLyrics",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(editGraph)!).IsChecked=false;
            typeof(InstrumentWaveformView).GetMethod("CommitBoundary", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editGraph, new object[] { firstNote.Id, "start", 0.02d });
            Check(((TrackEventReview)Edit("GetDraft")!).Events[0].Start == 0.02, "Picking a waveform boundary updates the selected event and table time");
            Edit("UndoEdit"); Check(((TrackEventReview)Edit("GetDraft")!).Events[0].Start == 0, "A waveform time adjustment is undoable"); Edit("RedoEdit");
            Run(Task.Delay(200));
            var editPlot = (Canvas)typeof(InstrumentWaveformView).GetField("_plot", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editGraph)!;
            var endHandle = editPlot.Children.OfType<Thumb>().Single(t => t.Tag as string == "end");
            endHandle.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            endHandle.RaiseEvent(new DragDeltaEventArgs(20, 0) { RoutedEvent = Thumb.DragDeltaEvent });
            endHandle.RaiseEvent(new DragCompletedEventArgs(20, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            Check(((TrackEventReview)Edit("GetDraft")!).Events[0].End > 0.1, "Dragging the end marker commits its new time to the event");
            var chordForEdit = new MusicReviewEvent { Id = "edit-chord", Kind = "chord", Label = "C", Start = 0.9, End = 1.2 };
            ((System.Collections.IList)reviewGrid.ItemsSource).Add(chordForEdit); Run(Task.Delay(30));
            reviewGrid.SelectedItem = chordForEdit; reviewGrid.CurrentCell = new DataGridCellInfo(chordForEdit, reviewGrid.Columns[3]); reviewGrid.Focus();
            Check(reviewGrid.BeginEdit(), "Chord label enters an actual editable table cell");
            var chordBox = (TextBox)reviewGrid.Columns[3].GetCellContent(chordForEdit)!; chordBox.Text = "Dm"; chordBox.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
            reviewGrid.CommitEdit(DataGridEditingUnit.Cell, true); reviewGrid.CommitEdit(DataGridEditingUnit.Row, true); Run(Task.Delay(40));
            Edit("UndoEdit"); Check(((TrackEventReview)Edit("GetDraft")!).Events.Single(e => e.Id == "edit-chord").Label == "C", "Undo restores the chord label edited through the real table cell");
            Edit("RedoEdit"); Check(((TrackEventReview)Edit("GetDraft")!).Events.Single(e => e.Id == "edit-chord").Label == "Dm", "Redo reapplies a manual chord cell edit");
            Edit("SelectEvent", firstNote.Id, null);
            var beforeDeletion = ((TrackEventReview)Edit("GetDraft")!).Events.Count;
            var deleteHandler = (Action<string>)typeof(InstrumentWaveformView).GetField("DeleteEvent", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editGraph)!;
            deleteHandler(firstNote.Id);
            Check(((TrackEventReview)Edit("GetDraft")!).Events.Count == beforeDeletion - 1, "Deleting a graph-selected note removes the same event from the table");
            Edit("UndoEdit"); Check(((TrackEventReview)Edit("GetDraft")!).Events.Any(e => e.Id == firstNote.Id), "Graph deletion is undoable");
            var reportPath = Path.Combine(root, "reports", "revisao-editor-validacao.pdf"); Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            Edit("ExportReviewPdf", reportPath); Check(File.ReadAllText(reportPath).StartsWith("%PDF-1.4"), "The review editor exports a paginated PDF report");
            var viewBeforeFilters = JsonSerializer.Serialize(((TrackEventReview)Edit("GetDraft")!).Events);
            Edit("SetVisibleKinds", false, true, false);
            Check(reviewGrid.Items.OfType<MusicReviewEvent>().All(e => e.Kind == "chord") && reviewGrid.Items.OfType<MusicReviewEvent>().Any(),
                "The instrument table can show only chords while keeping notes hidden");
            Check(JsonSerializer.Serialize(((TrackEventReview)Edit("GetDraft")!).Events) == viewBeforeFilters,
                "Visibility filters never delete events or change the review JSON");
            Edit("MarkReviewed", true);
            Check(((TrackEventReview)Edit("GetDraft")!).Events.Where(e => e.Kind == "chord").All(e => e.Reviewed)
                && ((TrackEventReview)Edit("GetDraft")!).Events.Any(e => e.Kind == "note" && !e.Reviewed), "Review-all respects visibility filters and leaves hidden notes unapproved"); Edit("UndoEdit");
            Edit("SelectGraphEvent", firstNote.Id, false);
            Check(reviewGrid.SelectedItems.OfType<MusicReviewEvent>().All(e => e.Kind != "note"), "Selecting a hidden graph event respects the table type filter");
            ((System.Collections.IList)reviewGrid.ItemsSource).Add(new MusicReviewEvent { Id = "second-chord", Kind = "chord", Label = "Dm", Start = 0.4, End = 0.5 });
            ((System.Collections.IList)reviewGrid.ItemsSource).Add(new MusicReviewEvent { Id = "third-chord", Kind = "chord", Label = "Am", Start = 0.6, End = 0.7 });
            ((System.Collections.IList)reviewGrid.ItemsSource).Add(new MusicReviewEvent { Id = "table-beat", Kind = "beat", Label = "Batida", Start = 0.3, End = 0.32 }); Run(Task.Delay(40));
            Edit("SetVisibleKinds", false, true, true);
            var sortType = typeof(StemMixerWindow).Assembly.GetType("MaestriniDev.Services.MusicTutor.EventTableSort")!;
            Array Rules(params (string Property, bool Descending)[] rules)
            {
                var result = Array.CreateInstance(sortType, rules.Length);
                for (var i = 0; i < rules.Length; i++) { var rule = Activator.CreateInstance(sortType)!; sortType.GetProperty("Property")!.SetValue(rule, rules[i].Property); sortType.GetProperty("Descending")!.SetValue(rule, rules[i].Descending); result.SetValue(rule, i); }
                return result;
            }
            Edit("SetTableSort", Rules(("Kind", false), ("Label", true), ("Start", true)));
            var actualOrder = reviewGrid.Items.OfType<MusicReviewEvent>().ToArray();
            Check(actualOrder.Select(e => e.Id).SequenceEqual(actualOrder.OrderBy(e => e.Kind).ThenByDescending(e => e.Label).ThenByDescending(e => e.Start).Select(e => e.Id))
                && actualOrder.First().Id == "table-beat" && Array.FindIndex(actualOrder, e => e.Id == "edit-chord") < Array.FindIndex(actualOrder, e => e.Id == "second-chord"),
                "Multiple sorting criteria honor type, label and descending time in the configured priority order");
            Edit("SetColumnVisible", "Confidence", false); Edit("SetColumnVisible", "WordText", false);
            Check(reviewGrid.Columns.Single(c => c.SortMemberPath == "Confidence").Visibility == Visibility.Collapsed && reviewGrid.Columns.Single(c => c.SortMemberPath == "WordText").Visibility == Visibility.Collapsed,
                "Column selection independently hides confidence and word details");
            Edit("SetVisibleKinds", false, false, false);
            Check(!reviewGrid.Items.OfType<MusicReviewEvent>().Any() && ((TrackEventReview)Edit("GetDraft")!).Events.Count > 0,
                "All event groups can be hidden without losing the underlying analysis");
            reviewWindow.Close();
            Call(window, "OpenEventReview", stableId, 0d, null!);
            var modeless = application.Windows.Cast<Window>().Single(w => w.GetType() == reviewWindowType);
            Check(modeless.IsVisible && window.IsEnabled, "Event editor remains open while the main mixer stays enabled");
            var editorGrid = (DataGrid)reviewWindowType.GetField("_grid", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(modeless)!;
            var draftEvents = (System.Collections.IList)editorGrid.ItemsSource;
            draftEvents.Add(new MusicReviewEvent { Id = "pending-draft", Kind = "note", Label = "G4", Midi = 67, Start = 0.6, End = 0.8 });
            Call(window, "CaptureEditorDrafts");
            Check(((MusicReviewState)stateField.GetValue(window)!).Drafts[stableId].Events.Any(e => e.Id == "pending-draft"),
                "An open modeless editor contributes its unapplied draft to session persistence");
            var sourceRowForFilters = ((Array)rowsField.GetValue(window)!).GetValue(0)!;
            sourceRowForFilters.GetType().GetProperty("CardExpanded")!.SetValue(sourceRowForFilters, true);
            sourceRowForFilters.GetType().GetProperty("WaveformExpanded")!.SetValue(sourceRowForFilters, true);
            ((ListBox)window.FindName("TracksList")).ScrollIntoView(sourceRowForFilters); window.UpdateLayout(); Run(Task.Delay(200));
            var linkedWave = ((System.Collections.IEnumerable)typeof(StemMixerWindow).GetField("_inlineWaveforms", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!).Cast<InstrumentWaveformView>().Single(v => ReferenceEquals(v.Tag, sourceRowForFilters));
            bool Layer(InstrumentWaveformView graph, string field) => ((CheckBox)typeof(InstrumentWaveformView).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(graph)!).IsChecked == true;
            var preferenceGraph = (InstrumentWaveformView)reviewWindowType.GetField("_graph", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(modeless)!;
            var originalFilteredData = JsonSerializer.Serialize(((TrackEventReview)reviewWindowType.GetMethod("GetDraft", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(modeless, null)!).Events);
            reviewWindowType.GetMethod("ApplyPreset", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(modeless, new object[] { "builtin:guitar" });
            Check(!Layer(preferenceGraph, "_showNotes") && Layer(preferenceGraph, "_showChords") && Layer(preferenceGraph, "_showBeats")
                && !Layer(linkedWave, "_showNotes") && Layer(linkedWave, "_showChords") && Layer(linkedWave, "_showBeats"),
                "The guitar preset synchronizes chords and beats across the table, editor graph and instrument waveform");
            Check(editorGrid.Items.OfType<MusicReviewEvent>().All(e => e.Kind != "note") && Layer(linkedWave, "_showWave"),
                "Hiding note overlays also filters the table while preserving the audio waveform");
            var waveNotesBox = (CheckBox)typeof(InstrumentWaveformView).GetField("_showNotes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(linkedWave)!;
            waveNotesBox.IsChecked = true; waveNotesBox.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(Layer(preferenceGraph, "_showNotes") && ((CheckBox)reviewWindowType.GetField("_notesFilter", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(modeless)!).IsChecked == true
                && editorGrid.Items.OfType<MusicReviewEvent>().Any(e => e.Kind == "note"), "Waveform visibility controls update the open editor table and graph in reverse");
            var graphChordsBox = (CheckBox)typeof(InstrumentWaveformView).GetField("_showChords", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(preferenceGraph)!;
            graphChordsBox.IsChecked = false; graphChordsBox.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(!Layer(linkedWave, "_showChords") && !((CheckBox)reviewWindowType.GetField("_chordsFilter", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(modeless)!).IsChecked!.Value,
                "Editor graph layer controls synchronize the table and external instrument waveform");
            var otherDisplay = typeof(StemMixerWindow).GetMethod("TrackDisplaySettings", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, new object[] { Id(window, 1) })!;
            Check((bool)otherDisplay.GetType().GetProperty("Notes")!.GetValue(otherDisplay)! && (bool)otherDisplay.GetType().GetProperty("Chords")!.GetValue(otherDisplay)!, "Per-track visibility changes leave other instruments untouched");
            reviewWindowType.GetMethod("ApplyPreset", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(modeless, new object[] { "builtin:drums" });
            Check(!Layer(linkedWave, "_showNotes") && !Layer(linkedWave, "_showChords") && Layer(linkedWave, "_showBeats"), "The drum preset shows only beat overlays on the linked waveform");
            reviewWindowType.GetMethod("ApplyPreset", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(modeless, new object[] { "builtin:guitar" });
            var savedPresetId = (string)reviewWindowType.GetMethod("SavePreset", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(modeless, new object[] { "Meu violão leve" })!;
            Check(JsonSerializer.Serialize(((TrackEventReview)reviewWindowType.GetMethod("GetDraft", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(modeless, null)!).Events) == originalFilteredData,
                "Preset changes and synchronized filtering preserve every original review event");
            var persistedGraph = (InstrumentWaveformView)reviewWindowType.GetField("_graph", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(modeless)!;
            ((Slider)typeof(InstrumentWaveformView).GetField("_zoom", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(persistedGraph)!).Value = 7;
            var graphSection = ((System.Collections.IEnumerable)reviewWindowType.GetField("_layoutSections", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(modeless)!).Cast<Expander>().First();
            ((Grid)graphSection.Content).Height = 360; graphSection.IsExpanded = false;
            reviewWindowType.GetMethod("ApplyPreset", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(modeless, new object[] { savedPresetId });
            reviewWindowType.GetMethod("SetColumnVisible", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(modeless, new object[] { "Confidence", false });
            reviewWindowType.GetMethod("SetTableSort", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(modeless, new object[] { Rules(("Label", false), ("Start", true)) });
            modeless.Close();
            var firstRow = ((Array)rowsField.GetValue(window)!).GetValue(0)!;
            firstRow.GetType().GetProperty("CardExpanded")!.SetValue(firstRow, false);
            ((Expander)window.FindName("MaestroSection")).IsExpanded = false;
            ((ColumnDefinition)window.FindName("KaraokeLyricsColumn")).Width = new GridLength(3, GridUnitType.Star);
            ((ColumnDefinition)window.FindName("KaraokeDetailsColumn")).Width = new GridLength(2, GridUnitType.Star);
            Run(Invoke(window, "SaveCurrentPackageAsync"));
            using (var zip = ZipFile.OpenRead(legacy))
            {
                using var context = JsonDocument.Parse(zip.GetEntry("maestro.context.json")!.Open());
                using var pitchJson = JsonDocument.Parse(zip.Entries.Single(e => e.FullName.EndsWith("vocals.pitch.json")).Open());
                Check(context.RootElement.GetProperty("song").GetProperty("harmonyManuallyEdited").GetBoolean()
                    && pitchJson.RootElement.GetProperty("manually_edited").GetBoolean(),
                    "Panda export preserves manual chord and vocal-note corrections");
                using var sessionJson = JsonDocument.Parse(zip.GetEntry("karaoke.pandamix")!.Open());
                Check(sessionJson.RootElement.GetProperty("tracks")[0].GetProperty("trackId").GetString() == stableId
                    && sessionJson.RootElement.GetProperty("instrumentHistory").GetProperty(stableId).GetArrayLength() == 2
                    && sessionJson.RootElement.GetProperty("chordReplacements").GetProperty("D7").GetString() == "Em7"
                    && sessionJson.RootElement.GetProperty("songParts").GetProperty("engine").GetString() == "msaf-foote",
                    "Panda preserves stable track IDs, analysis history, universal replacements and song parts");
                Check(sessionJson.RootElement.GetProperty("review").GetProperty("drafts").GetProperty(stableId).GetProperty("events").EnumerateArray().Any(e => e.GetProperty("id").GetString() == "pending-draft"), "Panda stores unapplied editor drafts separately from applied revisions");
            }
            Run(Invoke(window, "ImportKaraokePackageAsync", legacy)); extracted.Add(ExtractionFolder(window));
            Check(Id(window, 0) == stableId, "Importing a Panda keeps track identity independent of its extraction path");
            var importedRow = ((Array)rowsField.GetValue(window)!).GetValue(0)!;
            Check(!(bool)importedRow.GetType().GetProperty("CardExpanded")!.GetValue(importedRow)! && !((Expander)window.FindName("MaestroSection")).IsExpanded
                && ((ColumnDefinition)window.FindName("KaraokeLyricsColumn")).Width.Value == 3, "Panda import restores collapsed cards and the resized reading columns");
            Call(window, "OpenEventReview", stableId, 0d, null!);
            var reopenedEditor = application.Windows.Cast<Window>().Single(w => w.GetType() == reviewWindowType && w.IsEnabled);
            var reopenedGraph = (InstrumentWaveformView)reviewWindowType.GetField("_graph", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reopenedEditor)!;
            var reopenedSection = ((System.Collections.IEnumerable)reviewWindowType.GetField("_layoutSections", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reopenedEditor)!).Cast<Expander>().First();
            Check(((Slider)typeof(InstrumentWaveformView).GetField("_zoom", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reopenedGraph)!).Value == 7
                && !reopenedSection.IsExpanded && ((Grid)reopenedSection.Content).Height == 360, "Panda import restores editor zoom, section height and collapsed state by stable track ID");
            var restoredTable = (DataGrid)reviewWindowType.GetField("_grid", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reopenedEditor)!;
            Check(!restoredTable.Items.OfType<MusicReviewEvent>().Any(e => e.Kind == "note")
                && restoredTable.Columns.Single(c => c.SortMemberPath == "Confidence").Visibility == Visibility.Collapsed
                && restoredTable.Items.SortDescriptions[0].PropertyName == "Label" && restoredTable.Items.SortDescriptions[1].PropertyName == "Start"
                && restoredTable.Items.SortDescriptions[1].Direction == System.ComponentModel.ListSortDirection.Descending,
                "Panda import restores per-track table filters, hidden columns and ordered sorting rules");
            var presetCombo = (ComboBox)reviewWindowType.GetField("_presetBox", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reopenedEditor)!;
            Check((string?)presetCombo.SelectedValue == savedPresetId && presetCombo.Items.Cast<object>().Any(p => (string?)p.GetType().GetProperty("Name")!.GetValue(p) == "Meu violão leve")
                && !Layer(reopenedGraph, "_showNotes") && Layer(reopenedGraph, "_showChords") && Layer(reopenedGraph, "_showBeats"),
                "Panda import restores the custom preset library, active per-track preset and synchronized graph filters");
            var chosenPreset = typeof(StemMixerWindow).GetMethod("TrackDisplaySettings", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, new object[] { stableId })!;
            Check((string?)chosenPreset.GetType().GetProperty("PresetId")!.GetValue(chosenPreset) == savedPresetId && !(bool)chosenPreset.GetType().GetProperty("PresetWasAutomatic")!.GetValue(chosenPreset)!,
                "The saved manual preset overrides automatic instrument-name detection when reopening Panda");
            importedRow.GetType().GetProperty("CardExpanded")!.SetValue(importedRow, true);
            ((ListBox)window.FindName("TracksList")).ScrollIntoView(importedRow); window.UpdateLayout(); Run(Task.Delay(180));
            var restoredInlineWave = ((System.Collections.IEnumerable)typeof(StemMixerWindow).GetField("_inlineWaveforms", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!).Cast<InstrumentWaveformView>().Single(v => ReferenceEquals(v.Tag, importedRow));
            Check(!Layer(restoredInlineWave, "_showNotes") && Layer(restoredInlineWave, "_showChords") && Layer(restoredInlineWave, "_showBeats"),
                "A lazily recreated instrument waveform uses the saved shared preset after Panda import");
            importedRow.GetType().GetProperty("CardExpanded")!.SetValue(importedRow, false);
            reopenedEditor.Close();
            ((Slider)window.FindName("KaraokeOffsetSlider")).Value = 130;
            ((Slider)window.FindName("PositionSlider")).Value = 0.3;
            ((TextBox)window.FindName("KaraokeEditorBox")).Text = "Rascunho não salvo no pacote.";
            var settings = new KaraokeDetectionSettings("btc", 0.4, false, "pesto", 0.75, 0.02, 60, 1500);
            typeof(StemMixerWindow).GetField("_detectionSettings", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, settings);
            var modelBox = (ComboBox)typeof(StemMixerWindow).GetField("_separationModel", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            modelBox.SelectedItem = "htdemucs_ft";
            Run(Invoke(window, "SaveWorkspaceAsync"));
            Check(File.Exists(Path.Combine(root, "workspace", "workspace.json")), "Workspace writes a persistent tab snapshot independently of Panda export");
            Run(Invoke(window, "SaveWorkspaceAsync"));
            Check(Directory.GetFiles(Path.Combine(root, "workspace", "audio"), "*.wav", SearchOption.AllDirectories).Length == 1,
                "Workspace deduplicates identical audio across tracks and tabs");
            var tabCount = tabs.Items.Count;
            Run(Invoke(window, "RequestCloseAsync"));
            Check((bool)typeof(StemMixerWindow).GetField("_closed", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(clean)!,
                "Closing the workspace also closes and disposes its session controllers");
            window = null;
            File.Delete(trackPath);
            File.WriteAllText(Path.Combine(root, "workspace", "workspace.json"), """{"version":2,"tabs":[]}""");
            Run((Task)typeof(StemMixerWindow).GetMethod("RestoreWorkspaceOnStartupAsync", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!);
            window = application.Windows.OfType<KaraokeWindow>().Single(w => w.IsVisible);
            tabs = (TabControl)typeof(StemMixerWindow).GetField("_sessionTabs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Check(tabs.Items.Count == tabCount && tabs.SelectedIndex == 0,
                "A fresh workspace restores tabs, ordering and selection using the previous snapshot if the latest is corrupt");
            Check(((TextBox)window.FindName("KaraokeEditorBox")).Text == "Rascunho não salvo no pacote."
                && ((Slider)window.FindName("KaraokeOffsetSlider")).Value == 130
                && Math.Abs(((Slider)window.FindName("PositionSlider")).Value - 0.3) < 0.001,
                "Recovery preserves unsaved lyrics, synchronization and playhead");
            Check(((ListBox)window.FindName("KaraokeChordList")).Items[0].ToString()!.Contains("Em7")
                && ((VocalPitchReference)typeof(StemMixerWindow).GetField("_vocalPitchRef", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!).ManuallyEdited,
                "Recovery preserves manually corrected chords and voice notes");
            Check(Id(window, 0) == stableId && ((Dictionary<string, List<JsonElement>>)typeof(StemMixerWindow)
                .GetField("_instrumentHistory", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!)[stableId].Count == 2,
                "Workspace recovery preserves stable track identity and the full analysis history");
            var recoveredRow = ((Array)rowsField.GetValue(window)!).GetValue(0)!;
            Check(!(bool)recoveredRow.GetType().GetProperty("CardExpanded")!.GetValue(recoveredRow)! && !((Expander)window.FindName("MaestroSection")).IsExpanded,
                "Workspace recovery retains collapsed track and analysis cards");
            var recoveredLayout = typeof(StemMixerWindow).GetField("_viewLayout", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var recoveredPresets = (System.Collections.IDictionary)recoveredLayout.GetType().GetProperty("Presets")!.GetValue(recoveredLayout)!;
            var recoveredTables = (System.Collections.IDictionary)recoveredLayout.GetType().GetProperty("Tables")!.GetValue(recoveredLayout)!;
            Check(recoveredPresets.Contains(savedPresetId) && (string?)recoveredTables["editor:" + stableId]!.GetType().GetProperty("PresetId")!.GetValue(recoveredTables["editor:" + stableId]) == savedPresetId,
                "Workspace recovery preserves the custom instrument preset library and active track assignment");
            var recoveredReview = (MusicReviewState)stateField.GetValue(window)!;
            Check(recoveredReview.Drafts[stableId].Events.Any(e => e.Id == "pending-draft"), "Workspace recovery retains the unapplied editor draft");
            Check(recoveredReview.Tracks[stableId].Events.Any(e => e.Label == "F4" && e.LyricText == "te" && e.Reviewed)
                && recoveredReview.OriginalVoiceRuns.Any(r => r.Points.Any(p => p.Midi == 64)),
                "Panda round trip and workspace recovery retain original voice data, reviewed pitches and syllable links");
            Check((KaraokeDetectionSettings)typeof(StemMixerWindow).GetField("_detectionSettings", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)! == settings
                && ((ComboBox)typeof(StemMixerWindow).GetField("_separationModel", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!).SelectedItem as string == "htdemucs_ft",
                "Recovery restores analysis precision settings and the separation model");
            Check(((Array)rowsField.GetValue((KaraokeWindow)((TabItem)tabs.Items[1]).Tag)!).Length == 1,
                "Restored audio remains usable after the original WAV was removed");
            Run(Invoke(window, "RequestCloseAsync")); window = null;
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            var sessionHost = typeof(StemMixerWindow).GetField("_sessionHost", BindingFlags.Instance | BindingFlags.NonPublic)!;
            foreach (var controller in application.Windows.OfType<KaraokeWindow>().Where(w => sessionHost.GetValue(w) is null).ToArray())
                Run(Invoke(controller, "RequestCloseAsync"));
            foreach (var folder in extracted)
            {
                var allowed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Panda", "Karaoke", "Pacotes") + Path.DirectorySeparatorChar;
                if (folder.StartsWith(allowed, StringComparison.OrdinalIgnoreCase) && Guid.TryParse(Path.GetFileName(folder), out _) && Directory.Exists(folder)) Directory.Delete(folder, true);
            }
            if (Directory.Exists(root) && Path.GetFullPath(root).StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)) Directory.Delete(root, true);
            application.Shutdown();
        }
    }

    private static void CheckPlayer(string package, string root)
    {
        var player = new KaraokePlayerWindow();
        object? InvokePlayer(string name, params object[] args) => typeof(KaraokePlayerWindow)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(player, args);
        try
        {
            player.Show();
            Run((Task)InvokePlayer("OpenPackageAsync", package)!);
            T Element<T>(string name) where T : FrameworkElement => (T)player.FindName(name);
            var rows = Element<StackPanel>("LyricRows");
            var active = (WrapPanel)((ContentControl)rows.Children[0]).Content;
            var runs = ((StackPanel)active.Children[0]).Children.OfType<TextBlock>().Single().Inlines.OfType<System.Windows.Documents.Run>();
            Check(Element<TextBlock>("SongTitle").Text == "Música de teste"
                && Element<TextBlock>("TriviaText").Text == "Curiosidade de teste.\nSegunda frase!"
                && rows.Children.Count == 4 && runs.Select(run => run.Text).SequenceEqual(new[] { "Tes", "te." }),
                "Player breaks lyrics and trivia at sentence boundaries while keeping timed syllables");
            Element<CheckBox>("ChordsToggle").IsChecked = true;
            player.UpdateLayout();
            Check(Element<TextBlock>("PlayerChordNow").Text == "G", "Player's chord view uses the package harmony at the audio position");
            var previousRow = (ContentControl)rows.Children[0];
            var laterRow = (ContentControl)rows.Children[2];
            var previousContent = (WrapPanel)previousRow.Content;
            var laterContent = (WrapPanel)laterRow.Content;
            var previousHeight = previousRow.ActualHeight;
            double FontSize(WrapPanel panel) => ((StackPanel)panel.Children[0]).Children.OfType<TextBlock>().Last().FontSize;
            Check(FontSize(previousContent) == FontSize(laterContent), "Active and inactive lyrics use the same type scale");
            Element<Slider>("Position").Value = 0.4;
            Run(Task.Delay(300));
            Check(ReferenceEquals(previousContent, previousRow.Content)
                && ReferenceEquals(laterContent, laterRow.Content)
                && Math.Abs(previousHeight - previousRow.ActualHeight) < 0.01
                && previousRow.Opacity < laterRow.Opacity
                && Math.Abs(Element<ProgressBar>("PhraseProgress").Value - 0.2) < 0.001,
                "Seeking keeps both phrase layouts and fades the new phrase in without resizing");
            Element<Slider>("Position").Value = 0;
            var menu = Element<MenuItem>("PlayerMenu");
            menu.IsSubmenuOpen = true;
            Run(Task.Delay(50));
            var popup = (Popup)menu.Template.FindName("PART_Popup", menu);
            Check(popup.IsOpen && ContrastValidation.Scan(player).Count == 0 &&
                ContrastValidation.Scan(popup.Child).Count == 0,
                "Player and its open menu use readable text and background pairs");
            menu.IsSubmenuOpen = false;
            var invalid = Path.Combine(root, "Inválido.panda");
            File.WriteAllText(invalid, "incomplete");
            var next = Path.Combine(root, "Próxima.panda");
            File.Copy(package, next);
            Run((Task)InvokePlayer("OpenPackageAsync", invalid)!);
            Check(Element<TextBlock>("SongTitle").Text == "Música de teste" && Element<Button>("PlayButton").IsEnabled,
                "An invalid package preserves the current playable song");
            if (WaveOut.DeviceCount > 0)
            {
                InvokePlayer("EnqueuePackages", (object)new[] { invalid, next });
                var play = Element<Button>("PlayButton");
                play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline && !Element<TextBlock>("Status").Text.Contains("Inválido"))
                    Run(Task.Delay(25));
                Check(Element<TextBlock>("Status").Text.Contains("Inválido")
                    && Element<ListBox>("QueueList").Items.Count == 0 && Equals(play.Content, "Pausar"),
                    "Natural completion skips the invalid queue entry and plays the next package");
            }
        }
        finally { Run((Task)InvokePlayer("RequestCloseAsync")!); }
    }

    private static Task Invoke(KaraokeWindow window, string method, params object[] args) => (Task)typeof(StemMixerWindow)
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args)!;
    private static void Call(KaraokeWindow window, string method, params object[] args) => typeof(StemMixerWindow)
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);
    private static string ExtractionFolder(KaraokeWindow window)
    {
        var rows = (Array)typeof(StemMixerWindow).GetField("_rows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        var row = rows.GetValue(0)!; var track = row.GetType().GetProperty("Track")!.GetValue(row)!;
        var path = (string)track.GetType().GetProperty("Path")!.GetValue(track)!;
        return Path.GetDirectoryName(Path.GetDirectoryName(path))!;
    }
    private static void Run(Task task)
    {
        while (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
        }
        task.GetAwaiter().GetResult();
    }
    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + description);
        Console.WriteLine("PASS: " + description);
    }
}


