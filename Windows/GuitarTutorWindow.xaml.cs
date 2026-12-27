using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;
using MaestriniDev.Services.PetAi;
using Microsoft.Win32;
using NAudio.Wave;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow : Window
{
    private readonly MusicAudioCaptureService _capture = new();
    private readonly LiveGuitarTunerSession _liveTuner = new();
    private readonly DispatcherTimer _speechTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(PiperPlaybackAudio.FrameMilliseconds)
    };

    private CancellationTokenSource? _operation;
    private CancellationTokenSource? _speechSynthesis;
    private PiperPlaybackSession? _piperPlayback;
    private IWavePlayer? _audioOutput;
    private WaveStream? _audioReader;
    private enum AudioPreview { Stem, Structure, BeatGuide, GuitarReference }
    private AudioPreview? _audioPreview;
    private BeatOverlaySampleProvider? _beatOverlay;
    private PetWindow? _speakingPet;
    private string? _audioPath;
    private string? _stemInputPath;
    private string? _lastStemsOutputDir;
    private MusicAnalysisResult? _lastAnalysis;
    private MusicTutorSessionPayload? _lastSession;
    private MusicTutorFeedback? _lastFeedback;
    private bool _recording;
    private bool _finalizing;
    private bool _closeRequested;
    private bool _isClosed;
    private bool _loadingMixerSession;
    private TaskCompletionSource<bool>? _deferredClose;

    public GuitarTutorWindow()
    {
        InitializeComponent();
        BatchTranscriptionFigureBox.ItemsSource = TranscriptionNoteEdit.FigureOptions;
        BatchTranscriptionFigureBox.SelectedIndex = 0;
        TranscriptionGrid.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
            new TextChangedEventHandler(PdfPreviewInputChanged), handledEventsToo: true);
        TranscriptionGrid.AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent,
            new RoutedEventHandler(PdfPreviewInputChanged), handledEventsToo: true);
        TranscriptionGrid.AddHandler(System.Windows.Controls.Primitives.ToggleButton.UncheckedEvent,
            new RoutedEventHandler(PdfPreviewInputChanged), handledEventsToo: true);
        _beatPreviewTimer.Tick += BeatPreviewTimer_Tick;
        _stemProgressTimer.Tick += StemProgressTimer_Tick;
        _stemSeekTimer.Tick += SeekStemTimer_Tick;
        InitializeRhythmCheckpoint();
        _capture.AudioLevelChanged += OnCaptureLevelChanged;
        _liveTuner.LevelChanged += OnCaptureLevelChanged;
        _liveTuner.ReadingUpdated += OnLiveReadingUpdated;
        _speechTimer.Tick += UpdateSpeechAnimation;

        VoiceRegion.ItemsSource = WslPiperVoice.Regions;
        VoiceRegion.SelectedIndex = 0;
        InitializeAiLab();
        RefreshVoices();
        RefreshMicrophones();
        UpdateButtons();
    }

    private static string RecordingDataPath(string fileName) =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaestriniDev", "MusicTutor", "Recordings", fileName);

    private void OnCaptureLevelChanged(double level)
    {
        if (_isClosed)
            return;

        Dispatcher.BeginInvoke(() =>
        {
            if (!_isClosed)
                InputLevelBar.Value = level;
        });
    }

    private bool IsIdle =>
        !_liveTuner.IsRunning && !_recording && !_finalizing && _operation is null && _speechSynthesis is null && !_closeRequested;

    private string? SelectedExpectedString()
    {
        if (TargetStringBox.SelectedItem is not ComboBoxItem item)
            return null;
        var tag = item.Tag?.ToString();
        return string.IsNullOrWhiteSpace(tag) ? null : tag;
    }

    private void TargetStringBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_liveTuner is not null && TargetStringBox is not null)
            _liveTuner.ExpectedString = SelectedExpectedString();
    }

    private void OnLiveReadingUpdated(TuningDeviationResult? reading)
    {
        if (_isClosed)
            return;

        Dispatcher.BeginInvoke(() =>
        {
            if (_isClosed || !_liveTuner.IsRunning)
                return;

            if (reading is null)
            {
                TunerActionText.Text = "Ação: Toque uma corda…";
                OctaveWarningText.Visibility = Visibility.Collapsed;
                return;
            }

            TunerStringText.Text = $"Corda: {reading.StringName} ({reading.TargetHz:F2} Hz)";
            TunerHzCentsText.Text = string.Create(CultureInfo.InvariantCulture,
                $"Detectado: {reading.DetectedHz:F2} Hz · Desvio: {reading.Cents:+0.0;-0.0;0.0} cents (conf. {reading.Confidence:P0})");
            CentsGaugeBar.Value = Math.Clamp(reading.Cents, -50.0, 50.0);
            TunerActionText.Text = $"Ação ({reading.Status}): {FormatMechanicalAction(reading.MechanicalAction)}";
            OctaveWarningText.Visibility = reading.PossibleOctaveError ? Visibility.Visible : Visibility.Collapsed;
        });
    }

    private void LiveTuner_Click(object sender, RoutedEventArgs e)
    {
        if (_liveTuner.IsRunning)
        {
            StopLiveTuner();
            StatusText.Text = "Afinador ao vivo parado.";
            return;
        }

        if (!IsIdle)
            return;

        try
        {
            if (Microphones.SelectedIndex < 0)
                throw new InvalidOperationException("Selecione um dispositivo de entrada.");

            StopSpeaking();
            StopAudioPlayback();
            _liveTuner.ExpectedString = SelectedExpectedString();
            var gate = LiveTunerGateBox.SelectedValue switch { "soft" => 0.004, "noise" => 0.018, _ => 0.008 };
            _liveTuner.Start(Microphones.SelectedIndex, gate);
            LiveTunerButton.Content = "Parar Afinador Ao Vivo";
            TunerActionText.Text = "Ação: Toque uma corda…";
            StatusText.Text = "Afinador ao vivo ativo (< 50 ms).";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Não foi possível iniciar o afinador ao vivo: {ex.Message}";
        }

        UpdateButtons();
    }

    private void StopLiveTuner()
    {
        if (!_liveTuner.IsRunning)
            return;

        _liveTuner.Stop();
        LiveTunerButton.Content = "Iniciar Afinador Ao Vivo";
        UpdateButtons();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshMicrophones();

    private void Microphones_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void RefreshMicrophones()
    {
        try
        {
            var devices = MusicAudioCaptureService.GetInputDevices();
            Microphones.ItemsSource = devices;
            Microphones.SelectedIndex = devices.Count > 0 ? 0 : -1;
            StatusText.Text = devices.Count == 0
                ? "Nenhum dispositivo de áudio encontrado. Você ainda pode abrir um WAV."
                : "Pronto para gravar violão em 44.1 kHz ou abrir um WAV.";
        }
        catch (Exception ex)
        {
            Microphones.ItemsSource = null;
            StatusText.Text = $"Não foi possível listar dispositivos: {ex.Message}";
        }

        UpdateButtons();
    }

    private void UpdateButtons()
    {
        if (StatusText is null)
            return;

        var idle = IsIdle;
        Microphones.IsEnabled = idle;
        RefreshButton.IsEnabled = idle;
        RecordButton.IsEnabled = idle && Microphones.SelectedIndex >= 0;
        StopButton.IsEnabled = _recording && !_finalizing;
        OpenButton.IsEnabled = idle;
        ModeBox.IsEnabled = idle;
        InputQuantizationBox.IsEnabled = idle;
        LiveTunerGateBox.IsEnabled = idle;
        TargetStringBox.IsEnabled = idle || _liveTuner.IsRunning;
        LiveTunerButton.IsEnabled = !_recording && !_finalizing && _operation is null && _speechSynthesis is null && !_closeRequested &&
            (_liveTuner.IsRunning || Microphones.SelectedIndex >= 0);
        AnalyzeButton.IsEnabled = idle && _audioPath is not null;
        RhythmPickAudioButton.IsEnabled = idle;
        RhythmAnalyzeButton.IsEnabled = idle && _audioPath is not null;
        ExportBeatGuideButton.IsEnabled = idle && HasExportableBeats;
        ExportAnalysisReportButton.IsEnabled = CanExportAnalysisReport;
        PlayBeatGuideButton.IsEnabled = idle && HasExportableBeats;
        StopBeatGuideButton.IsEnabled = !_closeRequested && _audioPreview == AudioPreview.BeatGuide;
        PauseBeatGuideButton.IsEnabled = StopBeatGuideButton.IsEnabled;
        MarkBeatPreviewStartButton.IsEnabled = CanMarkBeatPreview;
        MarkBeatPreviewEndButton.IsEnabled = CanMarkBeatPreview;
        PauseBeatGuideButton.Content = _audioPreview == AudioPreview.BeatGuide && _audioOutput?.PlaybackState == PlaybackState.Paused
            ? "Retomar prévia" : "Pausar prévia";
        BeatPreviewStart.IsEnabled = idle && HasExportableBeats && _audioPreview != AudioPreview.BeatGuide;
        BeatPreviewLoop.IsEnabled = BeatPreviewStart.IsEnabled;
        BeatPreviewCountIn.IsEnabled = BeatPreviewStart.IsEnabled;
        BeatPreviewSpeed.IsEnabled = BeatPreviewStart.IsEnabled;
        PracticePresetNames.IsEnabled = BeatPreviewStart.IsEnabled;
        SavePracticePresetButton.IsEnabled = BeatPreviewStart.IsEnabled;
        LoadPracticePresetButton.IsEnabled = BeatPreviewStart.IsEnabled;
        UpdatePracticeManagementButtons();
        BeatPreviewEnd.IsEnabled = BeatPreviewStart.IsEnabled && BeatPreviewLoop.IsChecked == true;
        BeatPreviewClickVolume.IsEnabled = !_closeRequested && HasExportableBeats
            && (idle || _audioPreview == AudioPreview.BeatGuide);
        LoudnessButton.IsEnabled = idle && _audioPath is not null;
        StructureButton.IsEnabled = idle && _audioPath is not null;
        RhythmCheckpointButton.IsEnabled = idle;
        RhythmCheckCheckpointButton.IsEnabled = idle;
        RhythmEnvironmentButton.IsEnabled = idle;
        RhythmSourceBox.IsEnabled = idle;
        HealthButton.IsEnabled = idle;
        CancelButton.IsEnabled = _operation is { IsCancellationRequested: false };
        UpdateTranscriptionButtons();
        AskTutorButton.IsEnabled = idle && _lastSession is not null;
        VoiceRegion.IsEnabled = idle;
        PiperModel.IsEnabled = idle;
        SpeakFeedbackButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(_lastFeedback?.ShortPandaSpeech);
        StopSpeakingButton.IsEnabled = !_closeRequested &&
            (_speechTimer.IsEnabled || _speechSynthesis is { IsCancellationRequested: false } ||
             _piperPlayback is { StopRequested: false });
        PickStemInputButton.IsEnabled = idle;
        StemModelBox.IsEnabled = idle;
        StemUrlBox.IsEnabled = idle;
        DownloadStemUrlButton.IsEnabled = idle;
        DownloadAndSeparateUrlButton.IsEnabled = idle;
        SeparateStemsButton.IsEnabled = idle && (_stemInputPath ?? _audioPath) is not null;
        UseSelectedStemButton.IsEnabled = idle && StemsListBox.SelectedItem is StemFileInfo;
        SplitGuitarStereoButton.IsEnabled = idle && FindGuitarStem() is not null;
        PlayStemButton.IsEnabled = idle && StemsListBox.SelectedItem is StemFileInfo;
        SuggestGuitarReferencesButton.IsEnabled = PlayGuitarAButton.IsEnabled = PlayGuitarBButton.IsEnabled
            = idle && FindGuitarStem() is not null;
        StemTimeSlider.IsEnabled = idle && StemTimeSlider.Maximum > 0;
        StopStemButton.IsEnabled = !_closeRequested && _audioPreview is AudioPreview.Stem or AudioPreview.GuitarReference;
        UpdateStructureButtons();
        UpdateAiLabButtons();
        UpdateKnowledgeButtons();
        OpenStemMixerSessionButton.IsEnabled = idle && !_loadingMixerSession;
        OpenStemMixerButton.IsEnabled = idle && StemsListBox.Items.Count > 0;
        _catalogStatus.UpdateStemsOutputDir(_lastStemsOutputDir);
        OpenStemsFolderButton.IsEnabled = idle && _catalogStatus.HasStemsOutputDir;
    }

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle)
            return;

        try
        {
            if (Microphones.SelectedIndex < 0)
                throw new InvalidOperationException("Selecione um dispositivo de entrada.");

            StopSpeaking();
            StopAudioPlayback();
            var path = RecordingDataPath($"violao-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.wav");
            _capture.StartRecording(path, Microphones.SelectedIndex);
            _recording = true;
            StatusText.Text = "Gravando violão (44.1 kHz mono)…";
            if (_capture.RecordingCompletion is { } completion)
                _ = ObserveRecordingCompletionAsync(completion);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Não foi possível iniciar a gravação: {ex.Message}";
        }

        UpdateButtons();
    }

    private async Task ObserveRecordingCompletionAsync(Task<string> completion)
    {
        try { await completion; }
        catch { /* FinishRecordingAsync reporta o erro original. */ }

        if (ReferenceEquals(completion, _capture.RecordingCompletion))
            await FinishRecordingAsync();
    }

    private async void Stop_Click(object sender, RoutedEventArgs e) => await FinishRecordingAsync();

    private async Task FinishRecordingAsync()
    {
        if (!_recording || _finalizing)
            return;

        _finalizing = true;
        UpdateButtons();
        try
        {
            await SelectKnownAudioAsync(await _capture.StopRecordingAsync());
            if (_capture.ReachedDurationLimit)
                StatusText.Text = "Gravação encerrada ao atingir 5 minutos. Clique em Analisar.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Erro ao finalizar gravação: {ex.Message}";
        }
        finally
        {
            _recording = false;
            _finalizing = false;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Áudio WAV (*.wav)|*.wav" };
        if (ShowFileDialog(dialog) == true)
            await SelectKnownAudioAsync(dialog.FileName);
    }

    private async void ConvertMedia_Click(object sender, RoutedEventArgs e)
    {
        var modal = new MediaConverterWindow(_audioPath, Services.Media.MediaConversionPreset.AudioToWav);
        AssignOwner(modal);
        modal.ShowDialog();
        if (!string.IsNullOrWhiteSpace(modal.LastConvertedPath)
            && modal.LastConvertedPath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
            && File.Exists(modal.LastConvertedPath)
            && IsIdle)
        {
            await SelectKnownAudioAsync(modal.LastConvertedPath);
        }
    }

    internal void SelectAudio(string path)
    {
        StopSpeaking();
        StopAudioPlayback();
        _audioPath = path;
        ClearRhythm();
        ShowKnowledgeSong(null);
        RagSourcesList.ItemsSource = null;
        SetAnalysis(null, null);
        AudioLabel.Text = $"Arquivo: {Path.GetFileName(path)}";
        RhythmAudioText.Text = $"Áudio para análise: {Path.GetFileName(path)}";
        StatusText.Text = "Áudio pronto. Clique em Analisar.";
    }

    private async void Health_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle)
            return;

        StopSpeaking();
        _lastFeedback = null;
        TutorFeedbackBox.Clear();
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        StatusText.Text = "Verificando motores SwiftF0, PESTO, Chordino, BTC, Basic Pitch e Piano no WSL…";

        try
        {
            var report = await WslMusicAnalysisService.RunHealthCheckAsync(cancellation.Token);
            var summary = string.Join(", ", report.Engines.Select(kv => $"{kv.Key}: {(kv.Value ? "OK" : "OFF")}"));
            StatusText.Text = report.Warnings.Count > 0
                ? $"Motores: {summary} | Avisos: {string.Join("; ", report.Warnings)}"
                : $"Todos os motores verificados: {summary}";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Verificação cancelada.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Falha no health-check: {ex.Message}";
        }
        finally
        {
            _operation = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || _audioPath is not { } wavPath)
            return;

        var modeTag = ((ComboBoxItem)ModeBox.SelectedItem).Tag?.ToString() ?? "full";
        using var pipeline = InferenceRun.BeginPipeline();
        var mode = modeTag switch
        {
            "tuner" => MusicAnalysisMode.Tuner,
            "chords" => MusicAnalysisMode.Chords,
            "transcribe" => MusicAnalysisMode.Transcribe,
            "piano" => MusicAnalysisMode.PianoTranscribe,
            _ => MusicAnalysisMode.Full
        };
        var expectedString = ((ComboBoxItem)TargetStringBox.SelectedItem).Tag?.ToString();
        if (string.IsNullOrWhiteSpace(expectedString))
            expectedString = null;

        var piano = mode == MusicAnalysisMode.PianoTranscribe;
        var beatSource = SelectedBeatSource();
        var audioRevision = _rhythmAudioRevision;
        var grid = piano ? ReadInputGrid() : null;
        var autoGrid = piano && SelectedQuantizationTag() == "auto";
        var timing = default(ScoreTimingOverride);
        Func<MusicAnalysisResult, MusicAnalysisResult>? quantize = null;
        var needsRhythm = mode is MusicAnalysisMode.Full or MusicAnalysisMode.Transcribe
            && ScoreRhythm is null && BeatCheckpointSettings.IsAvailable(_rhythmCheckpoint);
        MusicAiParameterProfile aiProfile;
        try
        {
            var areas = mode switch
            {
                MusicAnalysisMode.Tuner => AudioSettingsArea.Pitch,
                MusicAnalysisMode.Chords => AudioSettingsArea.Harmony,
                MusicAnalysisMode.PianoTranscribe => AudioSettingsArea.Piano | AudioSettingsArea.Rhythm,
                MusicAnalysisMode.Transcribe => AudioSettingsArea.BasicPitch,
                _ => AudioSettingsArea.Pitch | AudioSettingsArea.Harmony | AudioSettingsArea.BasicPitch
            };
            aiProfile = ReadCurrentAiProfile(areas | (needsRhythm ? AudioSettingsArea.Rhythm : 0));
            if (piano && (grid is not null || autoGrid))
                timing = ScoreTimingOverride.Parse(ScoreBpmBox.Text, ScoreMeterBox.Text);
            if (mode is MusicAnalysisMode.Full or MusicAnalysisMode.Transcribe)
                quantize = CaptureInputQuantizer();
        }
        catch (FormatException error)
        {
            StatusText.Text = error.Message;
            return;
        }

        if (piano && !EnsureRhythmCheckpoint())
        {
            StatusText.Text = "Selecione o checkpoint do Beat This! para analisar o ritmo antes da transcrição de piano.";
            return;
        }

        StopSpeaking();
        _lastFeedback = null;
        TutorFeedbackBox.Clear();
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        StatusText.Text = piano ? "Analisando ritmo antes da transcrição de piano…"
            : "Analisando áudio no WSL (100% CPU)…";

        try
        {
            var options = aiProfile.ToAnalysisOptions(mode);
            var engine = mode switch
            {
                MusicAnalysisMode.Tuner => PitchEngineBox.SelectedValue as string,
                MusicAnalysisMode.Chords => HarmonyEngineBox.SelectedValue as string,
                _ => null
            };
            if (!string.IsNullOrEmpty(engine))
                options = options with { Engines = [engine] };
            MusicAnalysisResult analysis;
            if (piano)
            {
                SetAnalysis(null, null);
                var result = await PianoRhythmWorkflow.RunAsync(wavPath, _rhythmCheckpoint!, beatSource,
                    (p, cp, bs, tok) => AnalyzeLocalRhythmAsync(p, cp, bs, aiProfile.ToRhythmParameters(), tok),
                    (path, token) => WslMusicAnalysisService.AnalyzeWavCachedAsync(path, CreateRhythmStore(), options: options, cancellationToken: token),
                    () => Dispatcher.Invoke(() =>
                    {
                        if (ReferenceEquals(audioRevision, _rhythmAudioRevision))
                            StatusText.Text = "Ritmo analisado. Transcrevendo piano no WSL…";
                    }),
                    timing, grid, autoGrid, cancellation.Token);
                if (!ReferenceEquals(audioRevision, _rhythmAudioRevision)) return;

                if (_audioPreview == AudioPreview.BeatGuide) StopAudioPlayback();
                ResetBeatPreviewRange();
                PublishRhythm(result.Rhythm, beatSource, result.Cached, result.RhythmWarning);
                analysis = result.Music;
            }
            else
            {
                if (needsRhythm)
                {
                    StatusText.Text = "Analisando ritmo com Beat This! antes da transcrição…";
                    var rhythmResult = await AnalyzeLocalRhythmAsync(wavPath, _rhythmCheckpoint!, beatSource, aiProfile.ToRhythmParameters(), cancellation.Token);
                    if (!ReferenceEquals(audioRevision, _rhythmAudioRevision)) return;

                    PublishRhythm(rhythmResult.Analysis, beatSource, rhythmResult.Cached, rhythmResult.Warning);
                    quantize = CaptureInputQuantizer();
                    StatusText.Text = "Ritmo analisado. Executando análise musical no WSL…";
                }

                analysis = await WslMusicAnalysisService.AnalyzeWavCachedAsync(wavPath, CreateRhythmStore(), options: options, cancellationToken: cancellation.Token);
                if (quantize is not null) analysis = quantize(analysis);
            }

            if (!ReferenceEquals(audioRevision, _rhythmAudioRevision)) return;
            var session = MusicSessionSummarizer.BuildPayload(
                analysis,
                expectedString: expectedString,
                minChordDurationSeconds: aiProfile.Harmony.MinChordDurationSeconds,
                minKeyConfidence: aiProfile.Harmony.MinKeyConfidence);

            SetAnalysis(analysis, session);
            var runKind = mode switch
            {
                MusicAnalysisMode.Tuner => AnalysisRunKind.Tuner,
                MusicAnalysisMode.Chords => AnalysisRunKind.Chords,
                MusicAnalysisMode.Transcribe => AnalysisRunKind.Transcribe,
                MusicAnalysisMode.PianoTranscribe => AnalysisRunKind.Piano,
                _ => AnalysisRunKind.Full
            };
            var indexWarning = await RecordAudioRunInKnowledgeAsync(wavPath, runKind, aiProfile, analysis, session.Harmony,
                mode is MusicAnalysisMode.PianoTranscribe or MusicAnalysisMode.Full or MusicAnalysisMode.Transcribe
                    ? ScoreRhythm : null, null, null, null, cancellation.Token);
            if (!ReferenceEquals(audioRevision, _rhythmAudioRevision)) return;
            if (mode is MusicAnalysisMode.Transcribe or MusicAnalysisMode.PianoTranscribe)
                MainTabs.SelectedItem = TranscriptionTab;
            StatusText.Text = (analysis.Status switch
            {
                "PartialSuccess" => $"Análise parcial. Alguns motores falharam ({analysis.Warnings.Count} aviso(s)). Veja os detalhes nas abas.",
                _ when analysis.Warnings.Count > 0 => $"Análise concluída com {analysis.Warnings.Count} aviso(s). Veja os detalhes nas abas.",
                _ => $"Análise concluída ({analysis.DurationSeconds:F1} s, {analysis.SampleRate} Hz)."
            }) + indexWarning;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Análise cancelada.";
        }
        catch (TimeoutException error)
        {
            StatusText.Text = error.Message;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Falha na análise: {ex.Message}";
        }
        finally
        {
            _operation = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    internal void SetAnalysis(MusicAnalysisResult? analysis, MusicTutorSessionPayload? session, bool preserveEditor = false)
    {
        _lastAnalysis = analysis;
        _lastSession = session;
        _lastFeedback = null;
        TutorFeedbackBox.Clear();

        RenderAnalysis(analysis, session);
        if (!preserveEditor)
        {
            ShowTranscriptionRows(analysis?.Transcription);
            SchedulePdfPreview();
            MusicXmlEditor.IsUndoEnabled = false;
            MusicXmlEditor.Clear();
            MusicXmlEditor.IsUndoEnabled = true;
        }
        UpdateButtons();
    }

    private void RenderAnalysis(MusicAnalysisResult? analysis, MusicTutorSessionPayload? session)
    {
        if (session?.Tuning.Count > 0)
        {
            var primary = session.Tuning[0];
            TunerStringText.Text = $"Corda: {primary.StringName} ({primary.TargetHz:F2} Hz)";
            TunerHzCentsText.Text = string.Create(CultureInfo.InvariantCulture,
                $"Detectado: {primary.DetectedHz:F2} Hz · Desvio: {primary.Cents:+0.0;-0.0;0.0} cents (conf. {primary.Confidence:P0})");
            CentsGaugeBar.Value = Math.Clamp(primary.Cents, -50.0, 50.0);
            TunerActionText.Text = $"Ação ({primary.Status}): {FormatMechanicalAction(primary.MechanicalAction)}";
            OctaveWarningText.Visibility = primary.PossibleOctaveError ? Visibility.Visible : Visibility.Collapsed;

            var sb = new StringBuilder();
            foreach (var entry in session.Tuning)
            {
                var latency = analysis?.Tuner?.Engines.TryGetValue(entry.Engine, out var raw) == true
                    ? $"{raw.LatencyMs:F1} ms"
                    : "-";
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"{entry.Engine,-8} | {entry.StringName} | {entry.DetectedHz,7:F2} Hz | {entry.Cents:+0.0;-0.0;0.0} cents | conf {entry.Confidence:F3} | {latency}"));
            }
            TunerDetailsBox.Text = sb.ToString().TrimEnd();
        }
        else
        {
            TunerStringText.Text = "Corda: —";
            TunerHzCentsText.Text = analysis is null ? "Detectado: —" : "Nenhum frame monofônico confiável detectado.";
            CentsGaugeBar.Value = 0;
            TunerActionText.Text = "Ação: —";
            OctaveWarningText.Visibility = Visibility.Collapsed;
            TunerDetailsBox.Text = string.Empty;
        }

        if (session?.Harmony is { } harmony)
        {
            HarmonyKeyText.Text = harmony.EstimatedKey is not null
                ? $"Tonalidade estimada: {harmony.EstimatedKey} ({harmony.KeyConfidence:P0}) · Motor principal: {harmony.PrimaryEngine}"
                : $"Tonalidade não definida · Motor principal: {harmony.PrimaryEngine}";

            HarmonySequenceBox.Text = harmony.Chords.Count > 0
                ? string.Join(Environment.NewLine, harmony.Chords.Select(c =>
                {
                    var roman = c.RomanNumeral is not null ? $"  ({c.RomanNumeral})" : "";
                    return string.Create(CultureInfo.InvariantCulture,
                        $"{c.StartSeconds,5:F2}s – {c.EndSeconds,5:F2}s  |  {c.Chord,-8}{roman}");
                }))
                : "Nenhum acorde estável identificado.";
        }
        else
        {
            HarmonyKeyText.Text = "Tonalidade estimada: —";
            HarmonySequenceBox.Text = string.Empty;
        }

        if (analysis?.Chords is { } rawChords)
        {
            var sb = new StringBuilder();
            foreach (var (engineName, engineData) in rawChords.Engines)
            {
                sb.AppendLine($"[{engineName}] ({engineData.LatencyMs:F1} ms)");
                sb.AppendLine(string.Join(" → ", engineData.Segments.Select(s =>
                    string.Create(CultureInfo.InvariantCulture, $"{s.Chord}({s.StartSeconds:F1}-{s.EndSeconds:F1}s)"))));
                sb.AppendLine();
            }
            ChordsComparisonBox.Text = sb.ToString().TrimEnd();
        }
        else
        {
            ChordsComparisonBox.Text = string.Empty;
        }

        if (session?.Transcription is { } trSummary && analysis?.Transcription is { } trRaw)
        {
            TranscriptionSummaryText.Text = string.Create(CultureInfo.InvariantCulture,
                $"Motor: {trSummary.BaseModel} · {trSummary.TotalNotes} notas · Polifonia média: {trSummary.AveragePolyphony:F2} · Predominantes: {string.Join(", ", trSummary.PredominantNotes)} ({trRaw.LatencyMs:F1} ms)");
        }
        else
        {
            TranscriptionSummaryText.Text = "Notas polifônicas: —";
        }
    }

    private static string FormatMechanicalAction(string action) => action switch
    {
        "apertar_tarraxa" => "Apertar tarraxa (subir afinação)",
        "afrouxar_tarraxa" => "Afrouxar tarraxa (baixar afinação)",
        _ => "Manter (afinada)"
    };

    private async void AskTutor_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || _lastSession is not { } session)
            return;

        StopSpeaking();
        _lastFeedback = null;
        TutorFeedbackBox.Clear();
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        StatusText.Text = "Consultando Tutor de Violão no Ollama…";

        try
        {
            var feedback = await MusicTutorChatService.AskAsync(session, cancellation.Token);
            _lastFeedback = feedback;

            var sb = new StringBuilder();
            sb.AppendLine("Resumo:");
            sb.AppendLine(feedback.Summary);
            sb.AppendLine();
            if (feedback.TuningTips.Length > 0)
            {
                sb.AppendLine("Ajustes de Afinação:");
                foreach (var tip in feedback.TuningTips)
                    sb.AppendLine($"- {tip}");
                sb.AppendLine();
            }
            sb.AppendLine("Análise Harmônica:");
            sb.AppendLine(feedback.HarmonicAnalysis);
            sb.AppendLine();
            sb.AppendLine("Exercício Sugerido:");
            sb.AppendLine(feedback.SuggestedExercise);
            sb.AppendLine();
            sb.AppendLine("Fala do Panda:");
            sb.AppendLine(feedback.ShortPandaSpeech);

            TutorFeedbackBox.Text = sb.ToString().TrimEnd();
            StatusText.Text = "Feedback do Tutor Panda recebido.";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Consulta ao tutor cancelada.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Falha ao consultar Ollama: {ex.Message}";
        }
        finally
        {
            _operation = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private void ExportTranscriptionJson_Click(object sender, RoutedEventArgs e)
    {
        if (ReadEditedTranscription() is not { } analysis) return;

        var baseName = _audioPath is not null ? Path.GetFileNameWithoutExtension(_audioPath) : "transcricao";
        var dialog = new SaveFileDialog
        {
            Filter = "Transcrição JSON (*.json)|*.json",
            FileName = $"{baseName}-transcricao.json",
            DefaultExt = ".json",
            OverwritePrompt = true
        };
        if (ShowFileDialog(dialog) != true) return;

        try
        {
            MusicTranscriptionJsonExporter.Export(dialog.FileName, analysis,
                analysis.Transcription?.Engine == TranscriptionResult.PianoEngine ? ScoreRhythm : null);
            StatusText.Text = $"JSON exportado em {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            StatusText.Text = $"Falha ao exportar JSON: {error.Message}";
        }
    }

    private void VoiceSelection_Changed(object sender, SelectionChangedEventArgs e) => RefreshVoices();

    private void RefreshVoices()
    {
        if (VoiceRegion is null || PiperModel is null)
            return;

        var previous = PiperModel.SelectedItem as string;
        try
        {
            var voices = VoiceRegion.SelectedItem is string region ? WslPiperVoice.ListModels(region) : [];
            PiperModel.ItemsSource = voices;
            PiperModel.SelectedItem = previous is not null && voices.Contains(previous)
                ? previous
                : voices.FirstOrDefault();
        }
        catch
        {
            PiperModel.ItemsSource = null;
        }
    }

    private async void SpeakFeedback_Click(object sender, RoutedEventArgs e)
    {
        if (_closeRequested || _speechSynthesis is not null || string.IsNullOrWhiteSpace(_lastFeedback?.ShortPandaSpeech))
            return;

        if (VoiceRegion.SelectedItem is not string region || PiperModel.SelectedItem is not string model)
        {
            StatusText.Text = "Selecione uma região com modelo Piper instalado.";
            return;
        }

        StopSpeaking();
        StopAudioPlayback();
        using var cancellation = new CancellationTokenSource();
        _speechSynthesis = cancellation;
        UpdateButtons();
        StatusText.Text = "Gerando fala do Panda no WSL…";
        PiperPlaybackAudio? prepared = null;

        try
        {
            var speechText = _lastFeedback.ShortPandaSpeech;
            var token = cancellation.Token;
            prepared = await Task.Run(async () =>
            {
                var audio = await WslPiperVoice.SynthesizeAsync(speechText, region, model, token);
                return PiperPlaybackAudio.Prepare(audio, token);
            }, token);

            token.ThrowIfCancellationRequested();
            if (_closeRequested)
                return;

            var output = new WaveOutEvent();
            var audio = prepared;
            prepared = null;
            var playback = _piperPlayback = PiperPlaybackSession.Start(output, audio);
            _ = ObservePiperPlaybackAsync(playback);
            if (playback.Completion.IsCompleted)
                return;

            BeginSpeechAnimation();
            StatusText.Text = $"Panda falando com {model}…";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Fala cancelada.";
        }
        catch (Exception ex)
        {
            _piperPlayback?.RequestStop();
            StatusText.Text = $"Não foi possível reproduzir a voz: {ex.Message}";
        }
        finally
        {
            prepared?.Dispose();
            _speechSynthesis = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private async Task ObservePiperPlaybackAsync(PiperPlaybackSession playback)
    {
        var error = await playback.Completion;
        if (_piperPlayback != playback)
            return;

        _piperPlayback = null;
        if (!_closeRequested)
        {
            EndSpeechAnimation();
            StatusText.Text = error is null ? "Leitura finalizada." : error.Message;
            UpdateButtons();
        }
        FinishDeferredClose();
    }

    private void StopSpeaking_Click(object sender, RoutedEventArgs e)
    {
        StopSpeaking();
        StatusText.Text = "Fala interrompida.";
        UpdateButtons();
    }

    private void PickStemInput_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Áudio (*.wav;*.mp3;*.flac;*.ogg;*.m4a)|*.wav;*.mp3;*.flac;*.ogg;*.m4a|Todos (*.*)|*.*"
        };
        if (ShowFileDialog(dialog) != true)
            return;

        _stemInputPath = dialog.FileName;
        StemInputLabel.Text = $"Música para separar: {Path.GetFileName(_stemInputPath)}";
        UpdateButtons();
    }

    private async void DownloadStemUrl_Click(object sender, RoutedEventArgs e) =>
        await DownloadUrlCoreAsync(autoSeparate: false);

    private async void DownloadAndSeparateUrl_Click(object sender, RoutedEventArgs e) =>
        await DownloadUrlCoreAsync(autoSeparate: true);

    private async Task DownloadUrlCoreAsync(bool autoSeparate)
    {
        if (!IsIdle)
            return;

        string validatedUrl;
        try
        {
            validatedUrl = WslAudioDownloadService.ValidateUrl(StemUrlBox.Text);
        }
        catch (ArgumentException error)
        {
            StatusText.Text = error.Message;
            return;
        }

        var downloadsRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaestriniDev", "MusicTutor", "Downloads");

        StopSpeaking();
        _lastFeedback = null;
        TutorFeedbackBox.Clear();
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        StatusText.Text = "Baixando áudio da URL (yt-dlp + ffmpeg no WSL)…";

        try
        {
            var downloaded = await WslAudioDownloadService.DownloadAsWavAsync(
                validatedUrl, downloadsRoot, cancellation.Token);
            _stemInputPath = downloaded.WindowsPath;
            StemInputLabel.Text = $"Música baixada: {downloaded.Title} ({Path.GetFileName(downloaded.WindowsPath)})";

            if (autoSeparate)
            {
                await SeparateStemsCoreAsync(downloaded.WindowsPath, cancellation.Token);
            }
            else
            {
                StatusText.Text = $"Áudio baixado em WAV ({downloaded.LatencyMs / 1000.0:F1} s). Clique em \"Separar Instrumentos\" para processar no Demucs.";
            }
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Download de áudio cancelado.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Falha ao baixar áudio da URL: {ex.Message}";
        }
        finally
        {
            _operation = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private async void SeparateStems_Click(object sender, RoutedEventArgs e)
    {
        var inputPath = _stemInputPath ?? _audioPath;
        if (!IsIdle || string.IsNullOrWhiteSpace(inputPath))
            return;

        StopSpeaking();
        _lastFeedback = null;
        TutorFeedbackBox.Clear();
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();

        try
        {
            await SeparateStemsCoreAsync(inputPath, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Separação de stems cancelada.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Falha ao separar stems: {ex.Message}";
        }
        finally
        {
            _operation = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private async Task SeparateStemsCoreAsync(string inputPath, CancellationToken cancellationToken)
    {
        var model = ((ComboBoxItem)StemModelBox.SelectedItem).Tag?.ToString() ?? "htdemucs_6s";
        var outputRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaestriniDev", "MusicTutor", "Stems");

        MusicAiParameterProfile aiProfile;
        try { aiProfile = ReadCurrentAiProfile(AudioSettingsArea.Demucs); }
        catch (FormatException error) { StatusText.Text = error.Message; return; }

        StatusText.Text = $"Separando instrumentos com Demucs ({model}) no WSL CPU…";

        var result = await WslStemSeparationService.SeparateCachedAsync(
            inputPath, outputRoot, CreateRhythmStore(), model, demucsParameters: aiProfile.Demucs, cancellationToken: cancellationToken);
        _lastStemsOutputDir = result.OutputDirectory;
        StemsListBox.ItemsSource = result.Stems;
        GuitarStereoStatus.Text = string.Empty;
        StemsListBox.SelectedItem =
            result.Stems.FirstOrDefault(s => s.Name.Equals("guitar", StringComparison.OrdinalIgnoreCase))
            ?? result.Stems.FirstOrDefault();

        var indexWarning = "";
        try
        {
            var song = await _knowledgeStore.RegisterStemLinksAsync(inputPath, result.Stems.Select(s => s.WindowsPath).ToArray(), cancellationToken);
            if (_audioPath == inputPath)
                ShowKnowledgeSong(song);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            RagSongStatusText.Text = $"Falha ao vincular stems à base RAG: {error.Message}";
            indexWarning = " " + RagSongStatusText.Text;
        }

        StatusText.Text = $"Separação concluída ({result.Stems.Count} stems em {result.LatencyMs / 1000.0:F1} s)." + indexWarning;
    }

    private async void UseSelectedStem_Click(object sender, RoutedEventArgs e)
    {
        if (StemsListBox.SelectedItem is not StemFileInfo stem || !File.Exists(stem.WindowsPath))
            return;

        await SelectKnownAudioAsync(stem.WindowsPath);
        StatusText.Text = $"Stem '{stem.Name}' carregado. Clique em Analisar para extrair acordes/notas.";
    }

    private void PlayStem_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || StemsListBox.SelectedItem is not StemFileInfo stem || !File.Exists(stem.WindowsPath))
            return;

        var start = StemTimeSlider.Value < StemTimeSlider.Maximum ? StemTimeSlider.Value : 0;
        StartAudioPlayback(stem.WindowsPath, $"stem '{stem.Name}'", stemStartSeconds: start);
    }

    private void StartAudioPlayback(string path, string label, StructuralSection? section = null,
        BeatEvent[]? beats = null, double beatStartSeconds = 0, double? beatEndSeconds = null, bool preparedWave = false, double beatPlaybackRate = 1,
        double stemStartSeconds = 0, bool guitarReference = false)
    {
        StopSpeaking();
        StopAudioPlayback();

        try
        {
            var reader = _audioReader = preparedWave ? new WaveFileReader(path) : new AudioFileReader(path);
            var samples = reader as ISampleProvider ?? reader.ToSampleProvider();
            var output = _audioOutput = new WaveOutEvent();
            _audioPreview = guitarReference ? AudioPreview.GuitarReference : section is not null ? AudioPreview.Structure
                : beats is not null ? AudioPreview.BeatGuide : AudioPreview.Stem;
            output.PlaybackStopped += (_, args) =>
            {
                if (_isClosed) return;
                Dispatcher.BeginInvoke(() =>
                {
                    if (!ReferenceEquals(_audioOutput, output)) return;

                    if (_audioPreview == AudioPreview.Stem && args.Exception is null)
                    {
                        if (_stemSeekTimer.IsEnabled && IsIdle)
                        {
                            SeekStemTimer_Tick(null, EventArgs.Empty);
                            return;
                        }

                        SetStemPosition(StemTimeSlider.Maximum);
                    }
                    DisposeAudioPlayback();
                    if (_operation is null && !_closeRequested)
                        StatusText.Text = args.Exception is null
                            ? $"Reprodução concluída: {label}."
                            : $"Falha na reprodução de {label}: {args.Exception.Message}";
                    UpdateButtons();
                });
            };

            if (section is not null)
            {
                var format = reader.WaveFormat;
                var (first, frames) = SectionSampleProvider.FramesFor(section, format.SampleRate,
                    reader.Length / format.BlockAlign);
                reader.Position = first * format.BlockAlign;
                output.Init(new SectionSampleProvider(samples, frames).ToWaveProvider());
            }
            else if (beats is not null)
            {
                var format = reader.WaveFormat;
                var totalFrames = reader.Length / format.BlockAlign;
                var (start, loopFrames) = beatEndSeconds is double end
                    ? LoopSampleProvider.GetRange(beatStartSeconds, end, format, totalFrames)
                    : (BeatOverlaySampleProvider.StartFrame(beatStartSeconds, format.SampleRate, totalFrames), 0L);
                var position = start * format.BlockAlign;
                reader.Position = position;
                var overlay = new BeatOverlaySampleProvider(samples, beats, start)
                {
                    ClickVolume = (float)(BeatPreviewClickVolume.Value / 100.0)
                };
                _beatOverlay = overlay;
                ISampleProvider preview = overlay;
                if (loopFrames > 0)
                {
                    preview = new LoopSampleProvider(overlay, loopFrames, () =>
                    {
                        reader.Position = position;
                        overlay.RestartAt(start);
                    });
                }
                var countInFramesPerPulse = 0;
                if (BeatPreviewCountIn.IsChecked == true)
                {
                    countInFramesPerPulse = BeatCountInSampleProvider.EstimatePulseFrames(beats,
                        start / (double)format.SampleRate, format.SampleRate, beatPlaybackRate);
                    // The count-in wraps the loop, so rewinding the loop never repeats the count-in.
                    preview = new BeatCountInSampleProvider(preview, countInFramesPerPulse, () => overlay.ClickVolume);
                }

                output.Init(preview.ToWaveProvider());
                var duration = ScoreRhythm?.DurationSeconds ?? totalFrames / (double)format.SampleRate * beatPlaybackRate;
                var previewFormat = preview.WaveFormat;
                _beatPreviewPosition = new BeatPreviewPosition(previewFormat.SampleRate, previewFormat.BlockAlign,
                    start, loopFrames, beatPlaybackRate, duration, countInFramesPerPulse);
            }
            else
            {
                reader.CurrentTime = TimeSpan.FromSeconds(stemStartSeconds);
                _stemPlaybackStart = reader.CurrentTime.TotalSeconds;
                output.Init(reader);
            }

            output.Play();
            if (_audioPreview == AudioPreview.Stem)
            {
                SetStemPosition(_stemPlaybackStart);
                _stemProgressTimer.Start();
            }
            if (_beatPreviewPosition is not null)
            {
                RefreshBeatPreviewPosition();
                _beatPreviewTimer.Start();
            }
            StatusText.Text = $"Reproduzindo {label}…";
            UpdateButtons();
        }
        catch (Exception ex)
        {
            DisposeAudioPlayback();
            StatusText.Text = $"Não foi possível reproduzir {label}: {ex.Message}";
            UpdateButtons();
        }
    }

    private void StopStem_Click(object sender, RoutedEventArgs e)
    {
        if (_audioPreview is not (AudioPreview.Stem or AudioPreview.GuitarReference)) return;
        StopAudioPlayback();
        StatusText.Text = "Reprodução do stem interrompida.";
        UpdateButtons();
    }

    private void StopAudioPlayback()
    {
        var output = _audioOutput;
        if (output is null)
            return;

        try { output.Stop(); }
        catch { /* Ignora erro ao parar reprodução. */ }
        DisposeAudioPlayback();
    }

    private void DisposeAudioPlayback()
    {
        var output = _audioOutput;
        var reader = _audioReader;
        _audioOutput = null;
        _audioReader = null;
        _audioPreview = null;
        _beatOverlay = null;
        _beatPreviewTimer.Stop();
        _stemProgressTimer.Stop();
        _stemSeekTimer.Stop();
        _beatPreviewPosition = null;
        BeatPreviewPositionText.Text = string.Empty;
        output?.Dispose();
        reader?.Dispose();
    }

    private void OpenStemMixer_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle) return;
        var stems = StemsListBox.Items.OfType<StemFileInfo>().Where(stem => File.Exists(stem.WindowsPath)).ToArray();
        if (stems.Length == 0)
        {
            StatusText.Text = "Nenhum WAV de stem está disponível para a mesa.";
            return;
        }

        ShowStemMixer(() =>
        {
            var window = new StemMixerWindow(stems);
            var source = _stemInputPath ?? _audioPath;
            var known = new MaestroSongContext(Path.GetFileNameWithoutExtension(source ?? "Música"));
            if (source == _audioPath)
            {
                var catalogEntry = _knowledgeStore.LoadCatalog().FirstOrDefault(song => song.SongId == _currentSongId);
                if (catalogEntry is not null) known = known with { Title = catalogEntry.Title };
                known = known with { AdditionalAnalysis = System.Text.Json.JsonSerializer.SerializeToElement(new
                {
                    tempo = ScoreRhythm?.Tempo, meter = ScoreRhythm?.Meter,
                    structure = _reportStructure?.GetSections(), loudness = _reportLoudness
                }) };
            }
            window.SetMaestroSource(source, source == _audioPath ? _lastAnalysis : null, known);
            return window;
        });
    }

    private async void OpenStemMixerSession_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || _loadingMixerSession) return;
        var dialog = new OpenFileDialog { Filter = StemMixerWindow.SessionFilter, CheckFileExists = true };
        if (ShowFileDialog(dialog) != true) return;

        _loadingMixerSession = true;
        UpdateButtons();
        try
        {
            var session = await StemMixerSession.LoadAsync(dialog.FileName, allowMissing: true);
            if (!IsIdle) return;
            var lastFolder = Path.GetDirectoryName(dialog.FileName);
            var recovered = await session.RelinkAsync((missing, failure) =>
            {
                if (!IsIdle) return null;
                var names = string.Join(", ", missing.Tracks.Select(track => track.Name));
                if (failure is not null)
                    ShowOwnedMessageBox(failure, "WAV incompatível com a sessão", MessageBoxButton.OK, MessageBoxImage.Warning);

                StatusText.Text = $"Localize o WAV de {names}. Caminho anterior: {missing.Path}";
                var select = new OpenFileDialog
                {
                    Title = $"Localizar WAV · {names}",
                    FileName = Path.GetFileName(missing.Path),
                    InitialDirectory = lastFolder,
                    Filter = "Áudio WAV (*.wav)|*.wav",
                    CheckFileExists = true
                };
                if (ShowFileDialog(select) != true) return null;
                lastFolder = Path.GetDirectoryName(select.FileName);
                return select.FileName;
            });

            if (!IsIdle) return;
            if (recovered is null)
            {
                StatusText.Text = "Recuperação da sessão cancelada.";
                return;
            }

            var recoveredName = ReferenceEquals(recovered, session) ? null
                : $"{Path.GetFileNameWithoutExtension(dialog.FileName)}-recuperada{StemMixerSession.Extension}";
            ShowStemMixer(() => new StemMixerWindow(recovered, recoveredName));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or System.Text.Json.JsonException)
        {
            if (!_isClosed) StatusText.Text = $"Não foi possível abrir a sessão. {error.Message}";
        }
        finally
        {
            _loadingMixerSession = false;
            if (!_isClosed) UpdateButtons();
        }
    }

    private async void ShowStemMixer(Func<StemMixerWindow> create)
    {
        StopSpeaking();
        StopAudioPlayback();
        UpdateButtons();
        StemMixerWindow? mixer = null;
        try
        {
            mixer = create();
            AssignOwner(mixer);
            await StemMixerWindow.OpenInWorkspaceAsync(mixer);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or ArgumentException)
        {
            mixer?.Close();
            StatusText.Text = $"Não foi possível abrir a mesa de stems. {error.Message}";
        }
    }

    private void OpenStemsFolder_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_lastStemsOutputDir) || !Directory.Exists(_lastStemsOutputDir))
            return;

        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_lastStemsOutputDir}\"") { UseShellExecute = true });
    }

    private void StopSpeaking()
    {
        EndSpeechAnimation();
        _speechSynthesis?.Cancel();
        _piperPlayback?.RequestStop();
    }

    private void BeginSpeechAnimation()
    {
        if (_closeRequested)
            return;

        _speakingPet = Application.Current.Windows.OfType<PetWindow>().FirstOrDefault();
        _speakingPet?.BeginSpeechAnimation();
        _speechTimer.Start();
    }

    private void UpdateSpeechAnimation(object? sender, EventArgs e)
    {
        if (_piperPlayback is { StopRequested: false } playback)
        {
            _speakingPet?.SetSpeechLevel(playback.GetLevel());
            return;
        }

        EndSpeechAnimation();
        UpdateButtons();
    }

    private void EndSpeechAnimation()
    {
        _speechTimer.Stop();
        _speakingPet?.EndSpeechAnimation();
        _speakingPet = null;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_operation is null)
            return;

        _operation.Cancel();
        StatusText.Text = "Cancelando operação…";
        UpdateButtons();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
            return;

        _closeRequested = true;
        if (CanClose)
            return;

        e.Cancel = true;
        if (_deferredClose is not null)
            return;

        _deferredClose = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.BeginInvoke(StopWorkForClose);
    }

    internal Task<bool> RequestCloseAsync()
    {
        if (!_isClosed && _deferredClose is null)
            Close();

        return _deferredClose?.Task ?? Task.FromResult(_isClosed);
    }

    private bool CanClose =>
        _operation is null && !_finalizing && !_recording && _speechSynthesis is null && _piperPlayback is null && !_loadingMixerSession;

    private void StopWorkForClose()
    {
        if (_isClosed)
            return;

        StopLiveTuner();
        StopAudioPlayback();
        _operation?.Cancel();
        StopSpeaking();
        if (_recording && !_finalizing)
            _ = FinishRecordingAsync();
        FinishDeferredClose();
    }

    protected override void OnClosed(EventArgs e)
    {
        _isClosed = true;
        _closeRequested = true;
        DetachStudioDescriptors();
        try
        {
            _capture.AudioLevelChanged -= OnCaptureLevelChanged;
            _liveTuner.LevelChanged -= OnCaptureLevelChanged;
            _liveTuner.ReadingUpdated -= OnLiveReadingUpdated;
            _beatPreviewTimer.Tick -= BeatPreviewTimer_Tick;
            _stemProgressTimer.Tick -= StemProgressTimer_Tick;
            _stemSeekTimer.Tick -= SeekStemTimer_Tick;
            _speechTimer.Tick -= UpdateSpeechAnimation;
            _operation?.Cancel();
            StopAudioPlayback();
            _liveTuner.Dispose();
            _capture.Dispose();
            StopSpeaking();
            CleanupPdfPreviews();
            base.OnClosed(e);
        }
        finally
        {
            _deferredClose?.TrySetResult(true);
        }
    }

    private void FinishDeferredClose()
    {
        if (_isClosed || _deferredClose is not { } deferredClose || !CanClose)
            return;

        Close();
        if (_isClosed)
            return;

        _closeRequested = false;
        _deferredClose = null;
        UpdateButtons();
        deferredClose.TrySetResult(false);
    }
}

