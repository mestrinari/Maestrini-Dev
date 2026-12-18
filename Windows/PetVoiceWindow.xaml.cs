using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MaestriniDev.Services;
using MaestriniDev.Services.PetAi;
using MaestriniDev.Windows.TaskNotes;
using Microsoft.Win32;
using NAudio.Wave;

namespace MaestriniDev.Windows;

public partial class PetVoiceWindow : Window
{
    private const string TranscriptChangedStatus = "O texto ou a seleção mudou. Envie o trecho atualizado.";
    private WhisperModelOption? _defaultModel;

    private readonly PetAudioInput _audioInput = new();
    private readonly Func<string, CancellationToken, Task<PetReply>> _askOllama;
    private readonly Func<string, PetAiPipelineConfig, CancellationToken, Task<ProofreadResult>> _proofread;
    private readonly Action<Guid, string, TaskNoteStore> _openTask;
    private readonly PetAudioTranscription _transcription = new();
    private readonly PetVoiceTurn _turn = new();
    private readonly Func<IWavePlayer> _openLocalAudioDevice;
    private readonly PetVoiceCatalog _voiceCatalog;
    private bool _playingNativeSpeech;
    private readonly WslFishS2Session _fishS2 = new();
    private readonly FishVulkanSession _fishVulkan = new();
    private readonly DispatcherTimer _hardwareTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private CancellationTokenSource _monitorCts = new();
    private CancellationTokenSource? _vulkanWarmupCts;
    private DateTime _lastHardwareSampleAt = DateTime.MinValue;
    private InferenceEventCategory _logCategory = InferenceEventCategory.Voice;
    private TimeSpan _lastCpu = Process.GetCurrentProcess().TotalProcessorTime;
    private DateTime _lastHardwareCheck = DateTime.UtcNow;
    private string _gpuMonitor = "GPU · aguardando medição";
    private bool _gpuMonitorPending;
    private DateTime _lastGpuPoll = DateTime.MinValue;
    private string _wslMonitor = "WSL · aguardando medição";
    private bool _wslMonitorPending;
    private DateTime _lastWslPoll = DateTime.MinValue;
    private readonly Dictionary<int, (TimeSpan Cpu, DateTime Time)> _workerCpu = new();
    private ulong _lastSystemIdle;
    private ulong _lastSystemTotal;
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile;
        public ulong TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }
    private readonly DispatcherTimer _speechTimer = new() { Interval = TimeSpan.FromMilliseconds(PiperPlaybackAudio.FrameMilliseconds) };
    private PetWindow? _speakingPet;
    private int _windowsSpeechFrame;
    private bool _hasTranscriptForCurrentAudio;
    private string? _modelPath;
    private string? _recordingSlotKey;
    private bool _syncingDraftFields;
    private PetAiPipelineConfig _pipelineConfig = new();
    private bool _updatingAutoProofread;
    private readonly LiveDraftSession _liveDraft = new();
    private readonly ObservableCollection<DraftFieldItem> _draftFields = new();
    private (Guid Id, string Path, string Title, TaskNoteStore Store)? _taskToOpen;
    private (int Start, int Length) _transcriptSelection;
    private bool _recording;
    private bool _finalizing;
    private bool _studioFlowRunning;
    private bool _flowStopRequested;
    private bool _closeRequested;
    private bool _isClosed;
    private TaskCompletionSource<bool>? _deferredClose;

    public PetVoiceWindow() : this(PetChatService.AskAsync)
    {
    }

    internal PetVoiceWindow(Func<string, CancellationToken, Task<PetReply>> askOllama,
        Action<Guid, string, TaskNoteStore>? openTask = null,
        Func<string, PetAiPipelineConfig, CancellationToken, Task<ProofreadResult>>? proofread = null,
        IVoiceSynthesisAdapter? piperSynthesis = null, Func<IWavePlayer>? openLocalAudioDevice = null,
        IVoiceSynthesisAdapter? windowsSynthesis = null, Func<FishAudioConfig, IVoiceSynthesisAdapter>? fishApiSynthesis = null)
    {
        _askOllama = askOllama;
        _proofread = proofread ?? TranscriptProofreaderService.ProofreadAsync;
        _voiceCatalog = new PetVoiceCatalog(windowsSynthesis ?? new WindowsVoiceSynthesisAdapter(),
            piperSynthesis ?? new PiperVoiceSynthesisAdapter(), new FishLocalSynthesisAdapter(_fishS2, _fishVulkan),
            fishApiSynthesis ?? (config => new FishApiSynthesisAdapter(config)));
        _openLocalAudioDevice = openLocalAudioDevice ?? (() => new WaveOutEvent());
        _openTask = openTask ?? ((id, path, store) => TaskNoteWindow.OpenSavedFromFile(id, path, store));
        InitializeComponent();
        foreach (var profile in FishVulkanHardware.Profiles)
            VulkanFullHardware.Items.Add(new ComboBoxItem { Tag = profile.Id, Content = profile.Label });
        VulkanFullHardware.SelectedValue = FishVulkanHardware.Default;
        StatusTextDescriptor.AddValueChanged(Status, LogVoiceStatus);
        _hardwareTimer.Tick += HardwareMonitor_Tick;
        _hardwareTimer.Start();
        _speechTimer.Tick += UpdateSpeechAnimation;
        string? catalogWarning = null;
        try
        {
            var registry = InferenceModelRegistry.Load();
            var large = WhisperTranscriptionService.ToOption(registry.Resolve("whisper.net", "large-v3"));
            _defaultModel = WhisperLocalModel.IsAvailable(Path.Combine(WhisperLocalModel.DefaultDirectory, large.FileName))
                ? large
                : WhisperTranscriptionService.ToOption(registry.Resolve("whisper.net", "base"));
            _modelPath = Path.Combine(WhisperLocalModel.DefaultDirectory, _defaultModel.FileName);
            var models = registry.ForRuntime("faster-whisper").ToArray();
            UbuntuModel.ItemsSource = models;
            UbuntuModel.SelectedItem = models.FirstOrDefault(model => model.Id == "small") ?? models.FirstOrDefault();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            catalogWarning = error.Message;
        }
        ModelLabel.Text = WhisperLocalModel.IsAvailable(_modelPath)
            ? $"Modelo: {Path.GetFileName(_modelPath)}"
            : "Selecione um modelo Whisper GGML local (.bin).";
        AudioLabel.Text = "Grave pelo microfone ou abra um arquivo WAV.";
        foreach (var definition in _voiceCatalog.Engines)
            VoiceEngine.Items.Add(new ComboBoxItem { Tag = definition.Id, Content = definition.Label });
        VoiceRegion.ItemsSource = WslPiperVoice.Regions;
        VoiceRegion.SelectedItem = "Brasil";
        VoiceEngine.SelectedValue = PetVoiceEngine.PiperWsl;
        if (PiperModel.Items.Count == 0)
            VoiceEngine.SelectedValue = PetVoiceEngine.WindowsSpeech;
        var configurationWarning = ReloadPipelineConfig();
        if (configurationWarning is not null)
            _pipelineConfig.Proofreader.AutoRunAfterTranscription = false;
        ApplySavedDefaultVoice();
        UpdateAutoProofreadCheck();
        InitializeDraftFields();
        RefreshLiveDraftUi();
        RefreshMicrophones();
        if (configurationWarning is not null || catalogWarning is not null)
            Status.Text = string.Join(" ", new[] { configurationWarning, catalogWarning }.OfType<string>());
    }

    private string? ReloadPipelineConfig()
    {
        try
        {
            SetPipelineConfig(PetAiPipelineConfigStore.Load());
            return null;
        }
        catch (PetAiConfigurationException error)
        {
            return error.Message;
        }
    }

    private void SetPipelineConfig(PetAiPipelineConfig config)
    {
        _pipelineConfig = config;
        foreach (var option in VoiceEngine.Items.OfType<ComboBoxItem>())
            if (option.Tag is PetVoiceEngine id && _voiceCatalog.Find(id) is { HasRemoteConfiguration: true } definition)
                option.Content = definition.DisplayLabel(config.FishAudio);
        if (SelectedVoiceDefinition is { HasRemoteConfiguration: true } selected)
            VoiceAvailability.Text = selected.Availability(config.FishAudio, hasVoices: false);
    }

    private void UpdateAutoProofreadCheck()
    {
        _updatingAutoProofread = true;
        try
        {
            AutoProofreadCheck.IsChecked = _pipelineConfig.Proofreader.Enabled && _pipelineConfig.Proofreader.AutoRunAfterTranscription;
        }
        finally { _updatingAutoProofread = false; }
    }


    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshMicrophones();

    private void Microphones_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void Engine_Changed(object sender, RoutedEventArgs e) => UpdateButtons();

    private void Transcript_Changed(object sender, TextChangedEventArgs e)
    {
        _turn.TextChanged();
        TryCancelPendingQuery(TranscriptChangedStatus);
        UpdateButtons();
    }

    private void Transcript_SelectionChanged(object sender, RoutedEventArgs e)
    {
        var transcript = (TextBox)sender;
        var selection = transcript.SelectionLength > 0
            ? (transcript.SelectionStart, transcript.SelectionLength)
            : default;
        if (selection == _transcriptSelection)
            return;

        _transcriptSelection = selection;
        _turn.SelectionChanged();
        TryCancelPendingQuery(TranscriptChangedStatus);
        UpdateButtons();
    }

    private bool TryCancelPendingQuery(string? status)
    {
        if (!_turn.CancelPendingReply())
            return false;

        if (status is not null)
            Status.Text = status;
        return true;
    }

    private void RefreshMicrophones()
    {
        try
        {
            var devices = AudioRecorderService.GetInputDevices();
            Microphones.ItemsSource = devices;
            Microphones.SelectedIndex = devices.Count > 0 ? 0 : -1;
            Status.Text = devices.Count == 0 ? "Nenhum microfone detectado. Você ainda pode abrir um WAV." : "";
        }
        catch (Exception ex)
        {
            Microphones.ItemsSource = null;
            Status.Text = $"Não foi possível listar os microfones. {ex.Message}";
        }

        UpdateButtons();
    }

    private void UpdateButtons()
    {
        if (Reply is null)
            return;

        var idle = CanStartRecording;
        Microphones.IsEnabled = idle;
        RefreshButton.IsEnabled = idle;
        RecordButton.IsEnabled = idle && Microphones.SelectedIndex >= 0;
        StopButton.IsEnabled = _recording && !_finalizing;
        OpenButton.IsEnabled = idle;
        var useUbuntu = UseUbuntu.IsChecked == true;
        UseUbuntu.IsEnabled = idle;
        UbuntuModel.IsEnabled = idle && useUbuntu;
        ModelButton.IsEnabled = idle && !useUbuntu;
        TranscribeButton.IsEnabled = idle && _audioInput.SelectedPath is not null &&
            (useUbuntu ? UbuntuModel.SelectedItem is AsrModelDefinition : WhisperLocalModel.IsAvailable(_modelPath));
        if (ProofreadButton != null)
            ProofreadButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(Transcript.Text);
        if (RestoreRawButton != null)
        {
            RestoreRawButton.Visibility = !string.IsNullOrEmpty(_turn.RawTranscript) &&
                                          !string.Equals(Transcript.Text, _turn.RawTranscript, StringComparison.Ordinal)
                ? Visibility.Visible
                : Visibility.Collapsed;
            RestoreRawButton.IsEnabled = idle;
        }
        if (ConfigAiButton != null)
            ConfigAiButton.IsEnabled = idle;
        CancelButton.IsEnabled = _turn.Operation is { IsCancellationRequested: false };
        AskButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(Transcript.Text);
        RetryOpenTaskButton.Visibility = _taskToOpen is null ? Visibility.Collapsed : Visibility.Visible;
        RetryOpenTaskButton.IsEnabled = idle && _taskToOpen is not null;
        SpeakButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(Reply.Text);
        if (FormatReplyForFishButton != null)
            FormatReplyForFishButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(Reply.Text);
        if (AiDirectFishButton != null)
            AiDirectFishButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(Reply.Text);
        ReadTranscriptButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(Transcript.Text);
        if (SaveFishReferenceButton is not null)
            SaveFishReferenceButton.IsEnabled = idle && _hasTranscriptForCurrentAudio &&
                !string.IsNullOrWhiteSpace(Transcript.Text) && !string.IsNullOrWhiteSpace(FishReferenceName.Text);
        if (SaveFishAudioButton is not null)
            SaveFishAudioButton.IsEnabled = _turn.LastFishOutput is not null;
        if (ReplayFishButton is not null)
            ReplayFishButton.IsEnabled = idle && _turn.LastFishOutput is not null;
        if (SaveFishPromptButton is not null)
            SaveFishPromptButton.IsEnabled = !string.IsNullOrWhiteSpace(_turn.LastFishOutput?.Prompt ?? Reply.Text);
        StopSpeakingButton.IsEnabled = !_closeRequested &&
            (_speechTimer.IsEnabled || _turn.Speech is { IsCancellationRequested: false } ||
             _turn.Playback is { StopRequested: false });
        if (UndoDraftButton != null) UndoDraftButton.IsEnabled = idle && _liveDraft.CanUndo;
        if (RedoDraftButton != null) RedoDraftButton.IsEnabled = idle && _liveDraft.CanRedo;
        if (AddSlotButton != null)
        {
            AddSlotButton.Visibility = _liveDraft.Mode is LiveDraftMode.Task or LiveDraftMode.FreeText
                ? Visibility.Visible
                : Visibility.Collapsed;
            AddSlotButton.IsEnabled = idle;
        }
        if (CopyDraftButton != null) CopyDraftButton.IsEnabled = _liveDraft.IsActive || _draftFields.Any(f => !string.IsNullOrWhiteSpace(f.Value));
        if (OpenDraftEditorButton != null) OpenDraftEditorButton.IsEnabled = _liveDraft.IsActive || _draftFields.Any(f => !string.IsNullOrWhiteSpace(f.Value));
        if (OpenDraftTaskButton != null) OpenDraftTaskButton.IsEnabled = idle && (_liveDraft.IsActive || _draftFields.Any(f => !string.IsNullOrWhiteSpace(f.Value)));
        if (ClearDraftButton != null) ClearDraftButton.IsEnabled = idle && _liveDraft.IsActive;
        if (StopFlowButton != null)
            StopFlowButton.Visibility = IsAnyAiRunning ? Visibility.Visible : Visibility.Collapsed;
        RaiseStudioStateChanged();
    }

    internal bool IsAnyAiRunning =>
        _studioFlowRunning ||
        _turn.Operation is not null ||
        _turn.Speech is not null ||
        _turn.Playback is { StopRequested: false } ||
        _speechTimer.IsEnabled;

    private void StopFlow_Click(object sender, RoutedEventArgs e) => StopAiFlow();

    internal void StopAiFlow()
    {
        _flowStopRequested = true;
        var stoppedAnything = false;

        if (_recording && !_finalizing)
        {
            _ = AbortRecordingAsync();
            stoppedAnything = true;
        }

        if (TryCancelPendingQuery(status: null))
            stoppedAnything = true;

        if (_turn.Operation is { IsCancellationRequested: false } operation)
        {
            operation.Cancel();
            stoppedAnything = true;
        }

        if (_speechTimer.IsEnabled || _turn.Speech is not null || _turn.Playback is { StopRequested: false })
        {
            try
            {
                StopSpeaking();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Falha ao interromper voz no fluxo: {ex.Message}");
            }
            stoppedAnything = true;
        }

        if (stoppedAnything || _studioFlowRunning)
            Status.Text = "Fluxo de IA interrompido. Próximas etapas canceladas.";

        UpdateButtons();
    }

    internal bool CanStartRecording =>
        !_recording && !_finalizing && _turn.Operation is null && _turn.Speech is null && !_closeRequested;

    private void Record_Click(object sender, RoutedEventArgs e) => StartRecording();

    internal void StartRecording()
    {
        if (!CanStartRecording)
            return;

        if (!_studioFlowRunning)
            _flowStopRequested = false;

        try
        {
            if (Microphones.SelectedIndex < 0)
                throw new InvalidOperationException("Nenhum microfone disponível.");

            if (!_studioFlowRunning)
                _flowStopRequested = false;
            StopSpeaking();
            _audioInput.StartRecording(Microphones.SelectedIndex);
            _recording = true;
            Status.Text = "Gravando…";
            if (_audioInput.RecordingCompletion is { } completion)
                _ = ObserveRecordingCompletionAsync(completion);
        }
        catch (Exception ex)
        {
            Status.Text = $"Não foi possível iniciar a gravação. {ex.Message}";
        }

        UpdateButtons();
    }

    internal bool IsRecording => _recording;
    internal bool IsRecordingPaused => _recording && _audioInput.IsPaused;
    internal event EventHandler? RecordingFinished;

    private async Task ObserveRecordingCompletionAsync(Task<string> completion)
    {
        try { await completion; }
        catch (Exception) { /* FinishRecordingAsync reports the original error. */ }

        if (!completion.IsCanceled && ReferenceEquals(completion, _audioInput.RecordingCompletion))
            await FinishRecordingAsync();
    }

    internal bool TogglePauseRecording()
    {
        if (!_recording || _finalizing)
            return false;

        if (_audioInput.IsPaused)
        {
            if (!_audioInput.ResumeRecording())
                return false;

            if (!string.IsNullOrWhiteSpace(_recordingSlotKey))
            {
                var targetLabel = _draftFields.FirstOrDefault(f => f.Key == _recordingSlotKey)?.Label ?? _recordingSlotKey;
                Status.Text = $"Gravando resposta direta para '{targetLabel}'… Clique em Parar quando terminar.";
            }
            else
            {
                Status.Text = "Gravando…";
            }
        }
        else
        {
            if (!_audioInput.PauseRecording())
                return false;

            Status.Text = "Gravação pausada (não salva). Retome quando quiser continuar.";
        }

        UpdateButtons();
        RaiseStudioStateChanged();
        return true;
    }

    internal async Task AbortRecordingAsync()
    {
        if (!_recording || _finalizing)
            return;

        _finalizing = true;
        UpdateButtons();
        RaiseStudioStateChanged();
        try
        {
            await _audioInput.AbortRecordingAsync();
            Status.Text = "Gravação cancelada e descartada.";
        }
        catch (Exception ex)
        {
            Status.Text = $"Não foi possível cancelar a gravação. {ex.Message}";
        }
        finally
        {
            _recording = false;
            _finalizing = false;
            _recordingSlotKey = null;
            foreach (var item in _draftFields)
                item.IsRecording = false;
            UpdateButtons();
            RecordingFinished?.Invoke(this, EventArgs.Empty);
            RaiseStudioStateChanged();
        }

        if (_closeRequested)
            FinishDeferredClose();
    }

    private async void Stop_Click(object sender, RoutedEventArgs e) => await FinishRecordingAsync();

    internal async Task FinishRecordingAsync(bool transcribe = false, bool forceProofread = false)
    {
        if (!_recording || _finalizing)
            return;

        var selected = false;
        _finalizing = true;
        UpdateButtons();
        try
        {
            SelectAudio(await _audioInput.StopRecordingAsync());
            selected = true;
            if (_audioInput.ReachedDurationLimit)
                Status.Text = "Gravação finalizada ao atingir 15 minutos. O WAV está pronto para transcrição.";
        }
        catch (Exception ex)
        {
            Status.Text = $"Não foi possível finalizar a gravação. {ex.Message}";
        }
        finally
        {
            _recording = false;
            _finalizing = false;
            if (!transcribe)
            {
                _recordingSlotKey = null;
                foreach (var item in _draftFields)
                    item.IsRecording = false;
            }
            UpdateButtons();
            RecordingFinished?.Invoke(this, EventArgs.Empty);
            RaiseStudioStateChanged();
        }

        if (_closeRequested)
            FinishDeferredClose();
        else if (!_flowStopRequested && selected && transcribe)
        {
            if (UseUbuntu.IsChecked != true && !WhisperLocalModel.IsAvailable(_modelPath))
                UseUbuntu.IsChecked = true;
            await TranscribeAsync(forceProofread);
        }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Áudio WAV (*.wav)|*.wav" };
        if (ShowFileDialog(dialog) != true) return;
        try { SelectAudio(dialog.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { Status.Text = $"Não foi possível importar o WAV. {ex.Message}"; }
    }

    private void ConvertMedia_Click(object sender, RoutedEventArgs e)
    {
        var modal = new MediaConverterWindow(_audioInput.SelectedPath, Services.Media.MediaConversionPreset.WavToMp3Max);
        AssignOwner(modal);
        modal.ShowDialog();
        if (!string.IsNullOrWhiteSpace(modal.LastConvertedPath)
            && modal.LastConvertedPath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
            && File.Exists(modal.LastConvertedPath)
            && CanStartRecording)
        {
            try { SelectAudio(modal.LastConvertedPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            { Status.Text = $"Não foi possível importar o WAV convertido. {ex.Message}"; }
        }
    }

    private void SelectAudio(string path)
    {
        _audioInput.Import(path);
        _turn.SelectAudio();
        _hasTranscriptForCurrentAudio = false;
        AudioLabel.Text = $"Áudio: {Path.GetFileName(path)}";
        Status.Text = "Áudio selecionado. Clique em Transcrever para gerar o texto.";
        UpdateButtons();
    }

    private void Model_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Modelo Whisper GGML (*.bin)|*.bin",
            InitialDirectory = Directory.Exists(WhisperLocalModel.DefaultDirectory) ? WhisperLocalModel.DefaultDirectory : ""
        };
        if (ShowFileDialog(dialog) != true)
            return;

        try
        {
            var model = WhisperLocalModel.Read(dialog.FileName);
            _modelPath = model.FullPath;
            ModelLabel.Text = $"Modelo: {Path.GetFileName(_modelPath)}";
            Status.Text = "Modelo Whisper selecionado.";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Status.Text = error.Message;
        }

        UpdateButtons();
    }

    private void UpdateXray(
        string? rawText,
        string? revisedText,
        string triggerLabel,
        IReadOnlyList<MaestriniDev.Services.PetAi.Knowledge.PetKnowledgeHit>? ragHits,
        IReadOnlyList<DraftPatchOp>? patches)
    {
        if (PipelineXrayBox == null)
            return;

        var ragSummary = ragHits is { Count: > 0 }
            ? string.Join("\n  ", ragHits.Select(h => $"[{h.Chunk.Collection}] {h.Chunk.SourceName} ({h.Score:0.000})"))
            : "(nenhum chunk usado)";

        var patchSummary = patches is { Count: > 0 }
            ? string.Join("\n  ", patches.Select(p => $"{p.Op} {p.Field} = {p.Value}"))
            : "(nenhum patch)";

        PipelineXrayBox.Text =
            $"Bruto   : {rawText}\n" +
            $"Revisado: {revisedText}\n" +
            $"Gatilho : {triggerLabel}\n" +
            $"RAG     :\n  {ragSummary}\n" +
            $"Patches :\n  {patchSummary}";
    }

    private void InitializeDraftFields()
    {
        _draftFields.Clear();
        foreach (var slot in _liveDraft.ActiveSlots)
        {
            var initial = _liveDraft.Fields.TryGetValue(slot.Key, out var val) ? val : slot.DefaultValue;
            var item = new DraftFieldItem(slot.Key, slot.Label, slot.Required, slot.QuestionPrompt, initial);
            item.PropertyChanged += (_, e) =>
            {
                if (_syncingDraftFields || e.PropertyName != nameof(DraftFieldItem.Value))
                    return;

                _liveDraft.SetFieldDirect(item.Key, item.Value);
                RenderConsolidatedDraft();
                UpdateDraftStatusOnly();
            };
            _draftFields.Add(item);
        }

        if (DraftFieldsList != null)
            DraftFieldsList.ItemsSource = _draftFields;
    }

    private void SyncDraftFieldsFromSession()
    {
        _syncingDraftFields = true;
        try
        {
            var activeSlots = _liveDraft.ActiveSlots;
            var structureChanged = _draftFields.Count != activeSlots.Count ||
                                   !_draftFields.Select(f => f.Key).SequenceEqual(activeSlots.Select(s => s.Key));
            if (structureChanged)
            {
                InitializeDraftFields();
                return;
            }

            foreach (var item in _draftFields)
            {
                item.Value = _liveDraft.Fields.TryGetValue(item.Key, out var val)
                    ? val
                    : string.Empty;
            }
        }
        finally
        {
            _syncingDraftFields = false;
        }
    }

    private string RenderConsolidatedDraft()
    {
        var template = _liveDraft.ActiveRule?.OutputTemplate;
        if (string.IsNullOrWhiteSpace(template))
        {
            var modeTag = _liveDraft.Mode switch
            {
                LiveDraftMode.Task => "Task",
                LiveDraftMode.FreeText => "FreeText",
                _ => "Ticket"
            };
            template = _pipelineConfig.FormatRules
                .FirstOrDefault(r => string.Equals(r.TargetMode, modeTag, StringComparison.OrdinalIgnoreCase))
                ?.OutputTemplate;
        }
        var text = _liveDraft.RenderWithTemplate(template);
        if (LiveDraftBox != null)
            LiveDraftBox.Text = text;
        return text;
    }

    private void UpdateDraftStatusOnly()
    {
        if (LiveDraftStatus == null)
            return;

        if (!_liveDraft.IsActive)
        {
            LiveDraftStatus.Text = "Responda cada campo abaixo falando ou digitando, sem apagar os outros.";
        }
        else
        {
            var missing = _liveDraft.GetMissingRequiredSlots();
            LiveDraftStatus.Text = missing.Count == 0
                ? (_liveDraft.IsFinalized ? "Finalizado — pronto para copiar/abrir." : "Todos obrigatórios preenchidos! Clique em 'Juntar Tudo' ou edite qualquer campo.")
                : $"Ativo — faltam {missing.Count} campo(s): {string.Join(", ", missing.Select(m => m.Label))}";
        }

        UpdateButtons();
    }

    private async void SlotRecordToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string slotKey })
            return;

        if (_recording)
        {
            if (string.Equals(_recordingSlotKey, slotKey, StringComparison.Ordinal))
            {
                await FinishRecordingAsync(transcribe: true);
            }
            else
            {
                Status.Text = "Já há uma gravação em andamento em outro campo. Pare a gravação atual primeiro.";
            }
            return;
        }

        if (!CanStartRecording)
            return;

        if (!_studioFlowRunning)
            _flowStopRequested = false;

        if (Microphones.SelectedIndex < 0)
        {
            Status.Text = "Selecione um microfone para gravar a resposta deste campo.";
            return;
        }

        try
        {
            if (!_studioFlowRunning)
                _flowStopRequested = false;
            StopSpeaking();
            _audioInput.StartRecording(Microphones.SelectedIndex, slotKey);
            _recording = true;
            _recordingSlotKey = slotKey;

            foreach (var item in _draftFields)
                item.IsRecording = string.Equals(item.Key, slotKey, StringComparison.Ordinal);

            var targetLabel = _draftFields.FirstOrDefault(f => f.Key == slotKey)?.Label ?? slotKey;
            Status.Text = $"Gravando resposta direta para '{targetLabel}'… Clique em Parar quando terminar.";
            if (_audioInput.RecordingCompletion is { } completion)
                _ = ObserveRecordingCompletionAsync(completion);
        }
        catch (Exception ex)
        {
            _recordingSlotKey = null;
            foreach (var item in _draftFields)
                item.IsRecording = false;
            Status.Text = $"Não foi possível gravar o campo: {ex.Message}";
        }

        UpdateButtons();
    }

    private void AssembleDraft_Click(object sender, RoutedEventArgs e)
    {
        if (!_liveDraft.IsActive)
            _liveDraft.StartTicketTemplate();

        foreach (var item in _draftFields)
        {
            if (!string.IsNullOrWhiteSpace(item.Value))
                _liveDraft.SetFieldDirect(item.Key, item.Value);
        }

        var consolidated = RenderConsolidatedDraft();
        Reply.Text = consolidated;
        UpdateDraftStatusOnly();
        Status.Text = "Todos os campos foram consolidados no resultado final (Juntar Tudo).";
    }

    private void RefreshLiveDraftUi()
    {
        if (LiveDraftBox == null || LiveDraftStatus == null)
            return;

        SyncDraftFieldsFromSession();
        RenderConsolidatedDraft();
        UpdateDraftStatusOnly();
    }

    private void StartTicket_Click(object sender, RoutedEventArgs e)
    {
        _liveDraft.StartTicketTemplate();
        RefreshLiveDraftUi();
        var missing = _liveDraft.GetMissingRequiredSlots();
        if (missing.Count > 0)
            Reply.Text = $"Modo Chamado iniciado! {missing[0].QuestionPrompt}";
        Status.Text = "Modo Chamado iniciado no Campo Vivo.";
    }

    private void StartTask_Click(object sender, RoutedEventArgs e)
    {
        _liveDraft.StartTaskTemplate();
        RefreshLiveDraftUi();
        var missing = _liveDraft.GetMissingRequiredSlots();
        if (missing.Count > 0)
            Reply.Text = $"Modo Lista de Tarefas iniciado! {missing[0].QuestionPrompt}";
        Status.Text = "Modo Lista de Tarefas iniciado no Campo Vivo.";
    }

    private void StartText_Click(object sender, RoutedEventArgs e)
    {
        _liveDraft.StartTextTemplate();
        RefreshLiveDraftUi();
        Reply.Text = "Modo Texto (parágrafos) iniciado! Dite ou grave um parágrafo por bloco e clique em '+ Campo' se precisar de mais.";
        Status.Text = "Modo Texto em parágrafos iniciado no Campo Vivo.";
    }

    private void AddDynamicSlot_Click(object sender, RoutedEventArgs e)
    {
        var added = _liveDraft.AddDynamicSlot();
        RefreshLiveDraftUi();
        if (added != null)
            Status.Text = $"Campo '{added.Label}' adicionado.";
    }

    private async void OpenDraftAsTask_Click(object sender, RoutedEventArgs e)
    {
        if (!CanStartRecording)
            return;

        if (!_studioFlowRunning)
            _flowStopRequested = false;

        foreach (var item in _draftFields)
        {
            if (!string.IsNullOrWhiteSpace(item.Value))
                _liveDraft.SetFieldDirect(item.Key, item.Value);
        }

        using var pipeline = _turn.EnterPipeline();
        using var operation = _turn.BeginOperation();
        UpdateButtons();
        try
        {
            var (title, steps) = _liveDraft.BuildTaskProposalData();
            var proposal = PetTaskProposal.Create(
                new PetReply("create_task", string.Empty, title, steps),
                RenderConsolidatedDraft(),
                TranscriptRequestRevision);

            Reply.Text = await ConfirmAndCreateTaskAsync(proposal, operation.Token);
            if (!_closeRequested)
                Status.Text = "Fluxo de Lista de Tarefas concluído.";
        }
        catch (OperationCanceledException)
        {
            if (!_closeRequested)
                Status.Text = "Criação da tarefa cancelada.";
        }
        catch (Exception ex)
        {
            if (!_closeRequested)
                Status.Text = $"Não foi possível criar a tarefa. {ex.Message}";
        }
        finally
        {
            _turn.EndOperation(operation);
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private void UndoDraft_Click(object sender, RoutedEventArgs e)
    {
        if (_liveDraft.Undo())
        {
            RefreshLiveDraftUi();
            Status.Text = "Alteração desfeita no Campo Vivo.";
        }
    }

    private void RedoDraft_Click(object sender, RoutedEventArgs e)
    {
        if (_liveDraft.Redo())
        {
            RefreshLiveDraftUi();
            Status.Text = "Alteração refeita no Campo Vivo.";
        }
    }

    private void CopyDraft_Click(object sender, RoutedEventArgs e)
    {
        var text = RenderConsolidatedDraft();
        if (string.IsNullOrWhiteSpace(text))
            return;
        try
        {
            Clipboard.SetText(text);
            Status.Text = "Chamado copiado para a área de transferência.";
        }
        catch (COMException error)
        {
            Status.Text = $"Não foi possível copiar para a área de transferência. {error.Message}";
        }
    }

    private void OpenDraftInEditor_Click(object sender, RoutedEventArgs e)
    {
        var editor = new ConsoleWindow();
        editor.Show();
        editor.DocumentText = RenderConsolidatedDraft();
        editor.Activate();
        Status.Text = "Chamado enviado para o Editor de Texto.";
    }

    private void ClearDraft_Click(object sender, RoutedEventArgs e)
    {
        _liveDraft.Reset();
        RefreshLiveDraftUi();
        Status.Text = "Campo Vivo limpo.";
    }

    private async void Transcribe_Click(object sender, RoutedEventArgs e) => await TranscribeAsync();

    private async void Proofread_Click(object sender, RoutedEventArgs e) => await ProofreadCurrentTranscriptAsync();

    private void RestoreRaw_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_turn.RawTranscript))
            return;

        Transcript.Text = _turn.RawTranscript;
        Status.Text = "Transcrição bruta original restaurada.";
        UpdateButtons();
    }

    private void AutoProofread_Changed(object sender, RoutedEventArgs e)
    {
        if (AutoProofreadCheck == null || !(IsLoaded || AutoProofreadCheck.IsLoaded) || _updatingAutoProofread)
            return;

        var previous = _pipelineConfig.Proofreader.AutoRunAfterTranscription;
        _pipelineConfig.Proofreader.AutoRunAfterTranscription = AutoProofreadCheck.IsChecked == true;
        try { PetAiPipelineConfigStore.Save(_pipelineConfig); }
        catch (PetAiConfigurationException error)
        {
            _pipelineConfig.Proofreader.AutoRunAfterTranscription = previous;
            UpdateAutoProofreadCheck();
            Status.Text = error.Message;
        }
    }

    private void ConfigAi_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new PetAiConfigWindow();
            AssignOwner(dialog);
            dialog.ShowDialog();
            if (dialog.SavedConfig is { } config)
            {
                SetPipelineConfig(config);
                UpdateAutoProofreadCheck();
                Status.Text = "Configurações de IAs atualizadas.";
                UpdateButtons();
            }
        }
        catch (PetAiConfigurationException error)
        {
            Status.Text = error.Message;
        }
    }

    internal async Task ProofreadCurrentTranscriptAsync()
    {
        var raw = Transcript.Text?.Trim();
        if (string.IsNullOrWhiteSpace(raw) || !CanStartRecording)
            return;

        if (!_studioFlowRunning)
            _flowStopRequested = false;

        var revision = _turn.TextRevision;
        _turn.RawTranscript ??= Transcript.Text;
        using var pipeline = _turn.EnterPipeline();
        using var cancellation = _turn.BeginOperation();
        UpdateButtons();
        Status.Text = "Revisando português, sintaxe e sentido…";

        try
        {
            var result = await _proofread(raw, _pipelineConfig, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (!CanApplyProofreading(revision))
                return;
            if (result.ProtectedContentWarning is { } protectedWarning)
            {
                Status.Text = protectedWarning;
                return;
            }
            var finalText = _pipelineConfig.EnableInlineFormattingRules
                ? VoiceFormattingRuleEngine.Apply(result.CorrectedText, _pipelineConfig.InlineFormatRules)
                : result.CorrectedText;
            Transcript.Text = finalText;
            var details = result.ChangesSummary.Length > 0
                ? $" ({string.Join("; ", result.ChangesSummary)})"
                : string.Empty;
            Status.Text = $"Revisão PT-BR concluída via {result.ModelUsed}{details}.";
            if (result.KnowledgeWarning is { } warning)
                Status.Text += " " + warning;
        }
        catch (OperationCanceledException)
        {
            Status.Text = "Revisão PT-BR cancelada.";
        }
        catch (Exception ex)
        {
            Status.Text = $"Não foi possível revisar o texto: {ex.Message}";
        }
        finally
        {
            _turn.EndOperation(cancellation);
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private bool CanApplyProofreading(long revision)
    {
        if (revision != _turn.TextRevision)
        {
            Status.Text = "A revisão terminou. O texto editado durante a operação foi preservado.";
            return false;
        }

        return true;
    }

    private async Task TranscribeAsync(bool forceProofread = false)
    {
        if (_audioInput.SelectedPath is not { } audioPath || !CanStartRecording)
            return;

        if (!_studioFlowRunning && !_finalizing)
            _flowStopRequested = false;

        var revision = _turn.TextRevision;
        using var pipeline = _turn.EnterPipeline();
        using var cancellation = _turn.BeginOperation();
        UpdateButtons();
        Status.Text = "Preparando áudio…";

        try
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            Task<string> pending;
            if (UseUbuntu.IsChecked == true)
            {
                var model = (UbuntuModel.SelectedItem as AsrModelDefinition)?.Id
                    ?? throw new InvalidOperationException("Selecione um modelo do catálogo para o WSL.");
                Status.Text = $"Transcrevendo com faster-whisper {model} no WSL…";
                pending = _transcription.WslAsync(audioPath, model, cancellation.Token);
            }
            else
                pending = TranscribeLocallyAsync(audioPath, cancellation);

            var transcript = await _turn.ReadTranscriptAsync(pending, cancellation, revision);
            if (transcript is null)
            {
                Status.Text = "A transcrição terminou. O texto editado durante a operação foi preservado.";
                return;
            }

            if (string.IsNullOrWhiteSpace(transcript))
            {
                Status.Text = "Nenhuma fala foi reconhecida.";
                return;
            }

            Transcript.Text = transcript;
            _hasTranscriptForCurrentAudio = true;

            if (_flowStopRequested || cancellation.IsCancellationRequested)
            {
                Status.Text = "Fluxo de IA interrompido.";
                return;
            }

            string? knowledgeWarning = null;
            string? reviewWarning = null;
            var shouldAutoProofread = forceProofread || (AutoProofreadCheck?.IsChecked == true && _pipelineConfig.Proofreader.Enabled);
            if (shouldAutoProofread)
            {
                var reviewRevision = _turn.TextRevision;
                Status.Text = $"Transcrição concluída em {started.Elapsed.TotalSeconds:F1} s. Revisando português e sintaxe…";
                try
                {
                    var proof = await _proofread(transcript, _pipelineConfig, cancellation.Token);
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (!CanApplyProofreading(reviewRevision))
                        return;
                    if (proof.ProtectedContentWarning is { } protectedWarning)
                    {
                        reviewWarning = protectedWarning;
                        Status.Text = $"Transcrição concluída em {started.Elapsed.TotalSeconds:F1} s.";
                    }
                    else
                    {
                        Transcript.Text = proof.CorrectedText;
                        var changes = proof.ChangesSummary.Length > 0
                            ? $" ({string.Join("; ", proof.ChangesSummary)})"
                            : string.Empty;
                        Status.Text = $"Transcrição e revisão PT-BR concluídas em {started.Elapsed.TotalSeconds:F1} s{changes}.";
                        UpdateXray(
                            rawText: transcript,
                            revisedText: proof.CorrectedText,
                            triggerLabel: "Pós-STT Automático",
                            ragHits: proof.RagHits,
                            patches: null);
                    }
                    knowledgeWarning = proof.KnowledgeWarning;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception proofEx)
                {
                    if (!CanApplyProofreading(reviewRevision))
                        return;
                    Status.Text = $"Transcrição concluída ({started.Elapsed.TotalSeconds:F1} s); revisão PT-BR indisponível: {proofEx.Message}";
                }
            }
            else
            {
                Status.Text = $"Transcrição concluída em {started.Elapsed.TotalSeconds:F1} s. Revise o texto acima.";
            }

            if (_flowStopRequested || cancellation.IsCancellationRequested)
                return;

            if (_pipelineConfig.EnableInlineFormattingRules && !string.IsNullOrWhiteSpace(Transcript.Text))
            {
                var formatted = VoiceFormattingRuleEngine.Apply(Transcript.Text, _pipelineConfig.InlineFormatRules);
                if (!string.Equals(formatted, Transcript.Text, StringComparison.Ordinal))
                    Transcript.Text = formatted;
            }

            if (!string.IsNullOrWhiteSpace(_recordingSlotKey))
            {
                var targetKey = _recordingSlotKey;
                _recordingSlotKey = null;
                foreach (var item in _draftFields)
                    item.IsRecording = false;

                var finalSlotText = Transcript.Text?.Trim() ?? string.Empty;
                if (!string.IsNullOrEmpty(finalSlotText))
                {
                    _liveDraft.SetFieldDirect(targetKey, finalSlotText);
                    RefreshLiveDraftUi();
                    var slotLabel = _draftFields.FirstOrDefault(f => f.Key == targetKey)?.Label ?? targetKey;
                    Status.Text = $"Campo '{slotLabel}' preenchido sem alterar os demais!";
                }
            }
            if (reviewWarning is not null)
                Status.Text = reviewWarning + " " + Status.Text;
            if (knowledgeWarning is not null)
                Status.Text += " " + knowledgeWarning;
        }
        catch (OperationCanceledException)
        {
            Status.Text = _flowStopRequested ? "Fluxo de IA interrompido." : "Transcrição cancelada.";
        }
        catch (TimeoutException error)
        {
            Status.Text = error.Message;
        }
        catch (Exception ex)
        {
            Status.Text = $"Não foi possível transcrever. {ex.Message}";
        }
        finally
        {
            if (_recordingSlotKey is not null)
            {
                _recordingSlotKey = null;
                foreach (var item in _draftFields)
                    item.IsRecording = false;
            }
            _turn.EndOperation(cancellation);
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private Task<string> TranscribeLocallyAsync(string audioPath, CancellationTokenSource cancellation)
    {
        var modelPath = _modelPath ?? throw new InvalidOperationException("Selecione um modelo GGML local.");
        var progress = new Progress<string>(message =>
        {
            if (_turn.Operation == cancellation && !cancellation.IsCancellationRequested)
                Status.Text = message;
        });
        return _transcription.WindowsAsync(audioPath, modelPath, _defaultModel, progress, cancellation.Token);
    }

    private async void Ask_Click(object sender, RoutedEventArgs e) => await AskAsync();

    internal async Task AskAsync(bool forceSpeak = false, bool suppressModals = false)
    {
        if (!CanStartRecording)
            return;

        if (!_studioFlowRunning)
            _flowStopRequested = false;

        var text = TranscriptExcerpt.Trim();
        if (text.Length == 0)
        {
            Status.Text = "Selecione um trecho com texto para enviar ao Pet.";
            return;
        }

        var revision = TranscriptRequestRevision;
        var trigger = CommandTriggerDetector.Detect(text, _pipelineConfig.FormatRules);

        if (trigger.Kind == TriggerKind.ClearDraft)
        {
            _liveDraft.Reset();
            RefreshLiveDraftUi();
            Reply.Text = "Campo Vivo limpo e encerrado.";
            Status.Text = Reply.Text;
            return;
        }

        if (trigger.Kind == TriggerKind.UndoDraft)
        {
            var undone = _liveDraft.Undo();
            RefreshLiveDraftUi();
            Reply.Text = undone ? "Última alteração desfeita no Campo Vivo." : "Não há alterações para desfazer.";
            Status.Text = Reply.Text;
            return;
        }

        if (trigger.Kind == TriggerKind.FinalizeDraft && _liveDraft.IsActive)
        {
            _liveDraft.FinalizeDraft();
            RefreshLiveDraftUi();
            Reply.Text = "Chamado finalizado no Campo Vivo! Você já pode copiar ou abrir no Editor.";
            Status.Text = Reply.Text;
            return;
        }

        using var pipeline = _turn.EnterPipeline();
        using var cancellation = _turn.BeginOperation(awaitReply: true);
        UpdateButtons();
        Status.Text = "Consultando o Ollama…";
        try
        {
            var isStartTrigger = trigger.Kind is TriggerKind.StartTicketTemplate
                or TriggerKind.StartTaskTemplate
                or TriggerKind.StartTextTemplate;

            if (isStartTrigger || _liveDraft.IsActive)
            {
                LiveDraftSession targetSession;
                if (isStartTrigger)
                {
                    targetSession = new LiveDraftSession();
                    if (trigger.MatchedRule != null)
                        targetSession.StartFromRule(trigger.MatchedRule);
                    else if (trigger.Kind == TriggerKind.StartTaskTemplate)
                        targetSession.StartTaskTemplate();
                    else if (trigger.Kind == TriggerKind.StartTextTemplate)
                        targetSession.StartTextTemplate();
                    else
                        targetSession.StartTicketTemplate();
                }
                else
                {
                    targetSession = _liveDraft;
                }

                var turnInput = isStartTrigger ? trigger.RemainderText : text;
                var turn = await _turn.ReadReplyAsync(LiveDraftAgentService.ComputeTurnAsync(
                    targetSession, turnInput, _pipelineConfig, cancellation.Token), cancellation);

                if (turn is null)
                    return;

                cancellation.Token.ThrowIfCancellationRequested();
                if (revision != TranscriptRequestRevision)
                {
                    Status.Text = TranscriptChangedStatus;
                    return;
                }

                if (isStartTrigger)
                {
                    if (trigger.MatchedRule != null)
                        _liveDraft.StartFromRule(trigger.MatchedRule);
                    else if (trigger.Kind == TriggerKind.StartTaskTemplate)
                        _liveDraft.StartTaskTemplate();
                    else if (trigger.Kind == TriggerKind.StartTextTemplate)
                        _liveDraft.StartTextTemplate();
                    else
                        _liveDraft.StartTicketTemplate();
                }

                LiveDraftAgentService.ApplyComputedTurn(_liveDraft, turnInput, turn);

                // Fallback determinístico: somente quando a IA não emitiu patch nem resposta, e a fala não parece uma pergunta.
                if (!turn.UsedStructuredExtraction && turn.AppliedPatches.Count == 0 && !isStartTrigger &&
                    !string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(turn.AssistantReply) &&
                    !LooksLikeQuestionOrCommand(text))
                {
                    var nextMissing = _liveDraft.GetMissingRequiredSlots().FirstOrDefault();
                    if (nextMissing != null)
                    {
                        _liveDraft.SetFieldDirect(nextMissing.Key, text);
                        var afterMissing = _liveDraft.GetMissingRequiredSlots();
                        turn = turn with
                        {
                            MissingRequiredSlots = afterMissing,
                            AssistantReply = afterMissing.Count > 0
                                ? $"Anotado em '{nextMissing.Label}'. {afterMissing[0].QuestionPrompt}"
                                : $"Anotado em '{nextMissing.Label}'. Todos os campos obrigatórios estão preenchidos! Clique em 'Juntar Tudo' ou complemente os opcionais."
                        };
                    }
                }

                RefreshLiveDraftUi();
                Reply.Text = turn.AssistantReply;
                Status.Text = turn.MissingRequiredSlots.Count == 0
                    ? "Campo Vivo completo! Diga 'finaliza' ou adicione mais detalhes."
                    : $"Campo Vivo atualizado (faltam {turn.MissingRequiredSlots.Count} campo(s) obrigatório(s)).";
                if (turn.KnowledgeWarning is { } warning)
                    Status.Text += " " + warning;
                UpdateXray(
                    rawText: _turn.RawTranscript ?? text,
                    revisedText: text,
                    triggerLabel: trigger.Kind == TriggerKind.None ? "Campo Vivo Ativo" : trigger.Kind.ToString(),
                    ragHits: turn.RagHits,
                    patches: turn.AppliedPatches);

                if (_flowStopRequested || cancellation.IsCancellationRequested)
                    return;

                await _turn.SpeakReplyAsync(Reply.Text, forceSpeak || SpeakAutomatically.IsChecked == true, cancellation, SpeakTextAsync);
                return;
            }

            var reply = await _turn.ReadReplyAsync(_askOllama(text, cancellation.Token), cancellation);
            if (reply is null)
                return;

            cancellation.Token.ThrowIfCancellationRequested();
            if (revision != TranscriptRequestRevision)
            {
                Status.Text = "O texto ou a seleção mudou durante a consulta. Envie o trecho atualizado.";
                return;
            }

            var createsTask = reply.Action == "create_task";
            Reply.Text = createsTask
                ? (suppressModals
                    ? (string.IsNullOrWhiteSpace(reply.Reply) ? PetTaskProposal.Create(reply, text, revision).Preview : reply.Reply)
                    : await ConfirmAndCreateTaskAsync(PetTaskProposal.Create(reply, text, revision), cancellation.Token))
                : reply.Reply;
            Status.Text = "Resposta recebida.";
            if (_flowStopRequested || cancellation.IsCancellationRequested)
                return;

            await _turn.SpeakReplyAsync(Reply.Text, forceSpeak || SpeakAutomatically.IsChecked == true, cancellation, SpeakTextAsync);
            if (!createsTask || suppressModals)
                cancellation.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (_turn.Operation == cancellation)
                Status.Text = _flowStopRequested ? "Fluxo de IA interrompido." : "Consulta cancelada.";
        }
        catch (Exception ex)
        {
            if (_turn.Operation == cancellation)
                Status.Text = $"Não foi possível concluir o pedido. {ex.Message}";
        }
        finally
        {
            if (_turn.Operation == cancellation)
            {
                _turn.EndOperation(cancellation);
                UpdateButtons();
                FinishDeferredClose();
            }
        }
    }

    private static bool LooksLikeQuestionOrCommand(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.EndsWith('?'))
            return true;

        var normalized = CommandTriggerDetector.NormalizeForMatch(trimmed);
        return normalized.StartsWith("qual ", StringComparison.Ordinal) ||
               normalized.StartsWith("quais ", StringComparison.Ordinal) ||
               normalized.StartsWith("como ", StringComparison.Ordinal) ||
               normalized.StartsWith("o que ", StringComparison.Ordinal) ||
               normalized.StartsWith("onde ", StringComparison.Ordinal) ||
               normalized.StartsWith("quando ", StringComparison.Ordinal) ||
               normalized.StartsWith("por que ", StringComparison.Ordinal) ||
               normalized.StartsWith("quanto ", StringComparison.Ordinal) ||
               normalized.StartsWith("falta ", StringComparison.Ordinal) ||
               normalized.StartsWith("mostra ", StringComparison.Ordinal) ||
               normalized.StartsWith("resuma ", StringComparison.Ordinal);
    }

    private async Task<string> ConfirmAndCreateTaskAsync(PetTaskProposal proposal, CancellationToken cancellationToken)
    {
        Reply.Text = proposal.Preview;
        var confirmation = new PetTaskConfirmationWindow(proposal);
        AssignOwner(confirmation);
        if (confirmation.ShowDialog() != true)
            return "Criação da tarefa cancelada.";

        var store = new TaskNoteStore();
        (Guid Id, string Path, string Title)? result;
        while (true)
        {
            Status.Text = "Salvando tarefa…";
            try
            {
                result = await proposal.SaveConfirmedAsync(store, TranscriptRequestRevision, cancellationToken);
                break;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return "Salvamento da tarefa cancelado.";
            }
            catch (TaskNoteConcurrencyException)
            {
                return "Já existe um arquivo no destino. Ele foi preservado. Envie uma nova consulta para criar outra tarefa.";
            }
            catch (Exception error) when (!_closeRequested && !cancellationToken.IsCancellationRequested &&
                error is IOException or UnauthorizedAccessException)
            {
                var retry = ShowOwnedMessageBox(
                    $"Não foi possível salvar a tarefa. {error.Message}\n\nTentar salvar a mesma proposta novamente?",
                    "Falha ao salvar tarefa", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (retry != MessageBoxResult.Yes)
                    return "Salvamento da tarefa cancelado.";
            }
        }

        if (result is not { } saved)
            return "O texto ou a seleção mudou. Envie uma nova consulta para criar a tarefa.";

        if (_closeRequested || cancellationToken.IsCancellationRequested)
            return $"A tarefa {saved.Title} foi salva em {saved.Path}.";

        return OpenSavedTask(saved.Id, saved.Path, saved.Title, store);
    }

    internal string OpenSavedTask(Guid id, string path, string title, TaskNoteStore store)
    {
        try
        {
            _openTask(id, path, store);
            if (_taskToOpen is { } pending && pending.Id == id && string.Equals(pending.Path, path, StringComparison.OrdinalIgnoreCase))
                _taskToOpen = null;
            return $"A tarefa {title} foi aberta.";
        }
        catch (Exception ex)
        {
            _taskToOpen = (id, path, title, store);
            return $"A tarefa {title} foi salva em {path}. Falha ao abrir: {ex.Message}";
        }
        finally
        {
            UpdateButtons();
        }
    }

    private void RetryOpenTask_Click(object sender, RoutedEventArgs e)
    {
        if (CanStartRecording && _taskToOpen is { } pending)
            Reply.Text = OpenSavedTask(pending.Id, pending.Path, pending.Title, pending.Store);
    }

    private void VoiceSelection_Changed(object sender, SelectionChangedEventArgs e) => RefreshVoices();

    private void VulkanHardware_Changed(object sender, SelectionChangedEventArgs e)
    {
        TriggerVulkanWarmup();
        if (IsHardwareMonitorActive)
            UpdateVoiceDiagnosticsCard([]);
    }

    private void RefreshVoices_Click(object sender, RoutedEventArgs e) => RefreshVoices();

    private readonly Dictionary<string, string> _lastVoiceByCatalog = new();
    private PetVoiceDefinition? SelectedVoiceDefinition =>
        VoiceEngine.SelectedValue is PetVoiceEngine id ? _voiceCatalog.Find(id) : null;

    private void RefreshVoices()
    {
        if (VoiceAvailability is null || VoiceRegion is null || PiperModel is null)
            return;

        var definition = SelectedVoiceDefinition;
        if (FishReferenceControls is not null)
            FishReferenceControls.Visibility = definition?.UsesLocalReference == true ? Visibility.Visible : Visibility.Collapsed;
        if (FishExportControls is not null && FishGpuCodec is not null)
        {
            FishExportControls.Visibility = definition?.ExportsLocalWave == true ? Visibility.Visible : Visibility.Collapsed;
            FishGpuCodec.Visibility = definition?.Hardware == PetVoiceHardware.WslCodec ? Visibility.Visible : Visibility.Collapsed;
            VulkanFullHardware.Visibility = definition?.Hardware == PetVoiceHardware.VulkanProfile ? Visibility.Visible : Visibility.Collapsed;
        }
        VoiceRegion.IsEnabled = definition?.UsesRegion == true;
        PiperModel.IsEnabled = definition?.SelectsVoice == true;
        if (PiperModel.SelectedItem is PetLocalVoice selected)
            _lastVoiceByCatalog[selected.Region ?? "fish"] = selected.Id;

        try
        {
            if (definition?.HasRemoteConfiguration == true)
                SetPipelineConfig(PetAiPipelineConfigStore.Load());

            var region = VoiceRegion.SelectedItem as string;
            var voices = definition?.ListVoices(region) ?? [];
            var previous = _lastVoiceByCatalog.GetValueOrDefault(definition?.UsesRegion == true ? region ?? "" : "fish");
            PiperModel.ItemsSource = voices;
            PiperModel.SelectedValue = voices.FirstOrDefault(voice => voice.Id == previous)?.Id ?? voices.FirstOrDefault()?.Id;
            VoiceAvailability.Text = definition?.Availability(_pipelineConfig.FishAudio, voices.Length > 0) ?? "";
            TriggerVulkanWarmup();
            if (HardwareMonitorExpander is { IsExpanded: true })
                UpdateVoiceDiagnosticsCard([]);
        }
        catch (Exception ex)
        {
            PiperModel.ItemsSource = null;
            VoiceAvailability.Text = $"Não foi possível listar as vozes. {ex.Message}";
        }
    }

    private void TriggerVulkanWarmup()
    {
        if (!IsVoiceSurfaceActive || _closeRequested || !CanStartRecording)
            return;
        if (SelectedVoiceDefinition?.Id != PetVoiceEngine.FishS2Vulkan)
            return;
        if (PiperModel.SelectedItem is not PetLocalVoice voice || string.IsNullOrWhiteSpace(voice.ModelKey))
            return;

        _vulkanWarmupCts?.Cancel();
        _vulkanWarmupCts?.Dispose();
        var cts = _vulkanWarmupCts = CancellationTokenSource.CreateLinkedTokenSource(_monitorCts.Token);
        var profile = VulkanFullHardware.SelectedValue is FishVulkanProfile hardware ? hardware : FishVulkanHardware.Default;
        _ = _fishVulkan.WarmupAsync(voice.ModelKey, profile, cts.Token);
    }

    private void HardwareMonitorExpander_Expanded(object sender, RoutedEventArgs e) => HardwareMonitor_Tick(sender, e);

    private void LogFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (LogFilterVoice is null || LogFilterLlm is null || LogFilterAll is null)
            return;
        _logCategory = LogFilterVoice.IsChecked == true
            ? InferenceEventCategory.Voice
            : LogFilterLlm.IsChecked == true
                ? InferenceEventCategory.LlmAsr
                : InferenceEventCategory.All;
        if (HardwareLogText is not null)
        {
            HardwareLogText.Text = InferenceRun.RecentEvents(_logCategory);
            HardwareLogText.ScrollToEnd();
        }
    }

    private void CopyHardwareLog_Click(object sender, RoutedEventArgs e)
    {
        var text = HardwareLogText?.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
            return;
        try
        {
            Clipboard.SetText(text);
            Status.Text = "Logs de diagnóstico copiados para a área de transferência.";
        }
        catch (COMException error)
        {
            Status.Text = $"Não foi possível copiar os logs. {error.Message}";
        }
    }

    private void FishReferenceName_Changed(object sender, TextChangedEventArgs e) => UpdateButtons();

    private static readonly DependencyPropertyDescriptor StatusTextDescriptor =
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));

    private void LogVoiceStatus(object? sender, EventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(Status.Text))
            InferenceRun.Event($"Pet · {Status.Text}");
    }

    private void ClearHardwareLog_Click(object sender, RoutedEventArgs e)
    {
        _fishS2.ClearLogs();
        _fishVulkan.ClearLogs();
        InferenceRun.ClearEvents();
        HardwareLogText.Clear();
    }

    private async void ReplayFish_Click(object sender, RoutedEventArgs e)
    {
        if (_turn.LastFishOutput is not { } last || _turn.Speech is not null || _closeRequested)
            return;
        _flowStopRequested = false;
        Stream? pending = null;
        try
        {
            pending = last.OpenWave();
            StopSpeaking();
            if (_turn.Playback is { } previous)
                await previous.Completion;
            if (!_closeRequested)
                await SpeakWithLocalVoiceAsync("áudio salvo", _ =>
                {
                    var wave = pending!;
                    pending = null;
                    return Task.FromResult<(Stream, PetSpeechIdentity?)>((wave, null));
                }, default);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or ObjectDisposedException)
        {
            if (!_closeRequested) Status.Text = $"Não foi possível reproduzir o áudio. {error.Message}";
        }
        finally
        {
            pending?.Dispose();
            if (!_closeRequested) UpdateButtons();
            FinishDeferredClose();
        }
    }

    private void HardwareMonitorResize_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        if (sender is System.Windows.Controls.Primitives.Thumb { Parent: Grid panel })
            panel.Height = Math.Clamp(panel.Height + e.VerticalChange, 120, Math.Max(120, ActualHeight - 180));
    }

    private void HardwareMonitor_Tick(object? sender, EventArgs e)
    {
        if (_isClosed || !IsHardwareMonitorActive)
            return;

        var monitorToken = _monitorCts.Token;
        if (!InferenceRun.HasActiveLocalInference && !_fishVulkan.IsSynthesizing)
        {
            if (!_gpuMonitorPending && DateTime.UtcNow - _lastGpuPoll >= TimeSpan.FromSeconds(5))
            {
                _lastGpuPoll = DateTime.UtcNow;
                _ = UpdateGpuMonitorAsync(monitorToken);
            }
            if (!_wslMonitorPending && DateTime.UtcNow - _lastWslPoll >= TimeSpan.FromSeconds(5))
            {
                _lastWslPoll = DateTime.UtcNow;
                _ = UpdateWslMonitorAsync(monitorToken);
            }
        }
        using var process = Process.GetCurrentProcess();
        var now = DateTime.UtcNow;
        var cpu = process.TotalProcessorTime;
        var elapsed = (now - _lastHardwareCheck).TotalSeconds;
        var usage = elapsed > 0 ? (cpu - _lastCpu).TotalSeconds / elapsed / Environment.ProcessorCount * 100 : 0;
        _lastCpu = cpu;
        _lastHardwareCheck = now;
        var systemCpu = "aguardando medição";
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var total = (ulong)(kernel + user);
            if (_lastSystemTotal > 0 && total > _lastSystemTotal)
                systemCpu = $"{100.0 * (1.0 - ((ulong)idle - _lastSystemIdle) / (double)(total - _lastSystemTotal)):F1}%";
            _lastSystemIdle = (ulong)idle;
            _lastSystemTotal = total;
        }
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        var memoryText = GlobalMemoryStatusEx(ref memory)
            ? $"{(memory.TotalPhysical - memory.AvailablePhysical) / 1073741824.0:F1} / {memory.TotalPhysical / 1073741824.0:F1} GiB"
            : "indisponível";
        long ollamaMemory = 0;
        foreach (var ollama in Process.GetProcessesByName("ollama"))
        {
            using (ollama)
            {
                try { ollamaMemory += ollama.WorkingSet64; }
                catch (Exception error) when (error is InvalidOperationException or Win32Exception) { }
            }
        }
        var operations = InferenceRun.RunningOperations();
        var workers = PetProcessRunner.RunningWorkers().ToList();
        if (_fishVulkan.ProcessId is { } vulkanId)
            workers.Add((vulkanId, "Fish S2 Vulkan residente"));
        var workerDetails = new List<string>();
        foreach (var worker in workers)
        {
            try
            {
                using var child = Process.GetProcessById(worker.Id);
                var currentCpu = child.TotalProcessorTime;
                var childCpu = _workerCpu.TryGetValue(worker.Id, out var previous) && now > previous.Time
                    ? $"{(currentCpu - previous.Cpu).TotalSeconds / (now - previous.Time).TotalSeconds / Environment.ProcessorCount * 100:F1}%"
                    : "calculando";
                _workerCpu[worker.Id] = (currentCpu, now);
                workerDetails.Add($"{worker.Name} (PID {worker.Id}) · CPU {childCpu} · RAM {child.WorkingSet64 / 1048576.0:F0} MiB");
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception) { }
        }
        foreach (var id in _workerCpu.Keys.Except(workers.Select(item => item.Id)).ToArray())
            _workerCpu.Remove(id);
        var sampleAge = _fishVulkan.IsSynthesizing
            ? "sensores pausados (Vulkan Full)"
            : _lastHardwareSampleAt == DateTime.MinValue
                ? "aguardando"
                : $"há {(now - _lastHardwareSampleAt).TotalSeconds:F0} s";

        UpdateVoiceDiagnosticsCard(operations);

        HardwareSensorsAgeText.Text = sampleAge;
        HardwareGpuText.Text = _fishVulkan.IsSynthesizing
            ? "GPU · leitura externa pausada durante geração Vulkan (modo máximo)"
            : _gpuMonitor;
        HardwareCpuText.Text = $"Sistema {systemCpu} · {Environment.ProcessorCount} threads lógicas · App {usage:F1}%";
        HardwareRamText.Text =
            $"RAM {memoryText} (livre {memory.AvailablePhysical / 1073741824.0:F1} GiB) · App {process.WorkingSet64 / 1048576.0:F0} MiB · Ollama {ollamaMemory / 1048576.0:F0} MiB\n" +
            $"Processos: {(workerDetails.Count > 0 ? string.Join(" | ", workerDetails) : "nenhum ativo")} · WSL: {_wslMonitor}";

        if (!HardwareLogText.IsVisible) return;
        var logs = InferenceRun.RecentEvents(_logCategory);
        if (!string.Equals(HardwareLogText.Text, logs, StringComparison.Ordinal))
        {
            var offset = HardwareLogText.VerticalOffset;
            var atBottom = offset >= HardwareLogText.ExtentHeight - HardwareLogText.ViewportHeight - 2;
            if (logs.StartsWith(HardwareLogText.Text, StringComparison.Ordinal))
                HardwareLogText.AppendText(logs[HardwareLogText.Text.Length..]);
            else
                HardwareLogText.Text = logs;
            if (atBottom) HardwareLogText.ScrollToEnd();
            else HardwareLogText.ScrollToVerticalOffset(offset);
        }
    }

    private void UpdateVoiceDiagnosticsCard(string[] operations)
    {
        if (VoiceDiagEngine is null)
            return;

        var def = SelectedVoiceDefinition;
        var voice = PiperModel.SelectedItem as PetLocalVoice;
        var diag = _fishVulkan.SnapshotDiagnostics();

        VoiceDiagEngine.Text = def?.Label ?? "Nenhum selecionado";
        VoiceDiagVoice.Text = def?.Id == PetVoiceEngine.FishApi
            ? $"API ({_pipelineConfig.FishAudio.Model} · ref {FishApiSynthesisAdapter.VoiceId(_pipelineConfig.FishAudio)})"
            : voice?.DisplayName ?? (def?.Id == PetVoiceEngine.WindowsSpeech ? "Voz padrão Windows pt-BR" : "—");

        if (def?.Id == PetVoiceEngine.FishS2Vulkan)
        {
            var profile = VulkanFullHardware.SelectedValue is FishVulkanProfile p ? p : FishVulkanHardware.Default;
            var hw = FishVulkanHardware.Resolve(profile);
            var codecText = diag.CodecBackend ?? (hw.GpuCodec ? "Vulkan (solicitado)" : "CPU");
            VoiceDiagHardware.Text = $"Vulkan {FishVulkanHardware.ResolveDeviceIndex()} · {hw.GpuLayers}/36 camadas GPU · Codec {codecText} · {hw.Threads} threads";
            VoiceDiagWorker.Text = diag.ProcessId is { } pid
                ? $"PID {pid} · {(diag.IsReady ? "Residente pronto" : "Inicializando")} · Ref {(diag.LastReferenceCached ? "Cacheada" : "Nova")} · Reuso {(diag.LastWorkerReused ? "Sim" : "Não")}"
                : "Offline (inicia sob demanda ou no pré-aquecimento)";
        }
        else if (def?.Id == PetVoiceEngine.FishS2Wsl)
        {
            VoiceDiagHardware.Text = FishGpuCodec.IsChecked == true ? "WSL2 CPU + Codec GPU (se disponível)" : "WSL2 CPU";
            VoiceDiagWorker.Text = "Sessão residente WSL2";
        }
        else
        {
            VoiceDiagHardware.Text = def?.Id == PetVoiceEngine.WindowsSpeech ? "SAPI Windows nativo" : "WSL2 / Local";
            VoiceDiagWorker.Text = "Sob demanda";
        }

        if (diag.LastTotalSeconds is { } totalSec && def?.Id == PetVoiceEngine.FishS2Vulkan)
        {
            var perFrame = diag.LastFrames is > 0 && diag.LastInferenceMs is > 0
                ? $" ({diag.LastInferenceMs.Value / diag.LastFrames.Value:F0} ms/q)"
                : "";
            var prefill = diag.LastPrefillMs is > 0 ? $" · prefill {diag.LastPrefillMs.Value / 1000.0:F2} s" : "";
            var decode = diag.LastDecodeMs is > 0 ? $" · decode {diag.LastDecodeMs.Value / 1000.0:F2} s" : "";
            var audio = diag.LastAudioSeconds is > 0 ? $" · áudio {diag.LastAudioSeconds.Value:F2} s" : "";
            var framesText = diag.LastFrames is > 0 ? $" · {diag.LastFrames} quadros{perFrame}" : "";
            VoiceDiagMetrics.Text = $"{totalSec:F2} s total{framesText}{prefill}{decode}{audio}";
        }
        else
        {
            VoiceDiagMetrics.Text = "Aguardando primeira síntese nesta sessão";
        }

        var activeOp = operations.FirstOrDefault(o =>
            o.Contains("fish", StringComparison.OrdinalIgnoreCase) ||
            o.Contains("piper", StringComparison.OrdinalIgnoreCase));
        if (diag.IsSynthesizing)
        {
            VoiceDiagBadge.Text = "Gerando";
            VoiceDiagStage.Text = activeOp ?? $"Etapa: {diag.LastStage ?? "inference"}";
        }
        else if (_turn.Playback is { StopRequested: false })
        {
            VoiceDiagBadge.Text = "Falando";
            VoiceDiagStage.Text = "Reproduzindo áudio no dispositivo Windows";
        }
        else
        {
            VoiceDiagBadge.Text = diag.IsReady && def?.Id == PetVoiceEngine.FishS2Vulkan ? "Pronto (Residente)" : "Pronto";
            VoiceDiagStage.Text = string.IsNullOrWhiteSpace(Status.Text) ? "Ocioso" : Status.Text;
        }
    }

    private async Task UpdateWslMonitorAsync(CancellationToken cancellationToken)
    {
        _wslMonitorPending = true;
        const string script = """
            import os, pathlib
            rows = []
            for process in pathlib.Path('/proc').iterdir():
                if not process.name.isdigit() or int(process.name) == os.getpid():
                    continue
                try:
                    args = (process / 'cmdline').read_bytes().split(b'\0')
                    if not args or not pathlib.Path(args[0].decode(errors='ignore')).name.startswith('python'):
                        continue
                    command = b' '.join(args[1:])
                    if b'serve_s2' in command:
                        name = 'Fish S2' if b's2' in args else 'Fish 1.5'
                    elif b'PiperVoice' in command:
                        name = 'Piper'
                    elif b'faster_whisper' in command:
                        name = 'faster-whisper'
                    else:
                        continue
                    status = (process / 'status').read_text()
                    rss = next(int(line.split()[1]) for line in status.splitlines() if line.startswith('VmRSS:'))
                    rows.append(f'{name} · PID {process.name} · RAM {rss / 1024:.0f} MiB')
                except (OSError, StopIteration, ValueError):
                    continue
            print('\n'.join(rows) if rows else 'WSL · nenhuma IA de áudio detectada')
            """;
        try
        {
            var start = new PetWslConfiguration().Monitoring(script);
            start.StandardOutputEncoding = Encoding.UTF8;
            using var child = Process.Start(start) ?? throw new InvalidOperationException("Consulta WSL indisponível.");
            var output = child.StandardOutput.ReadToEndAsync(cancellationToken);
            var errors = child.StandardError.ReadToEndAsync(cancellationToken);
            try { await child.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(12), cancellationToken); }
            catch (Exception error) when (error is TimeoutException or OperationCanceledException)
            {
                try { child.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                throw;
            }
            await errors;
            var result = await output;
            _wslMonitor = child.ExitCode == 0 && !string.IsNullOrWhiteSpace(result)
                ? result.Trim() : "WSL · métricas indisponíveis";
            _lastHardwareSampleAt = DateTime.UtcNow;
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException or TimeoutException)
        {
            _wslMonitor = "WSL · métricas indisponíveis";
        }
        finally { _wslMonitorPending = false; }
    }

    private async Task UpdateGpuMonitorAsync(CancellationToken cancellationToken)
    {
        _gpuMonitorPending = true;
        const string script = """
            $ErrorActionPreference='Stop'
            $engines = @(Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine)
            $memory = @(Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory)
            $lines = @(foreach ($adapter in $memory) {
                $luid = [regex]::Match($adapter.Name, 'luid_0x[0-9a-fA-F]+_0x[0-9a-fA-F]+').Value
                $groups = @($engines | Where-Object { $_.Name.Contains($luid) } | Group-Object { $_.Name -replace '^pid_\d+_', '' })
                $peak = 0.0
                foreach ($group in $groups) {
                    $sum = ($group.Group | Measure-Object UtilizationPercentage -Sum).Sum
                    if ($sum -gt $peak) { $peak = $sum }
                }
                $dedicated = [double]$adapter.DedicatedUsage / 1MB
                $shared = [double]$adapter.SharedUsage / 1MB
                "GPU $luid · motor mais usado $([math]::Round($peak,1))% · dedicada $([math]::Round($dedicated)) MiB · compartilhada $([math]::Round($shared)) MiB"
            })
            if ($lines.Count -eq 0) { 'GPU · contadores indisponíveis' } else { [string]::Join([Environment]::NewLine, $lines) }
            """;
        try
        {
            var start = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
            };
            foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-Command", "[Console]::OutputEncoding=[Text.Encoding]::UTF8; " + script })
                start.ArgumentList.Add(argument);
            using var child = Process.Start(start) ?? throw new InvalidOperationException("Consulta GPU indisponível.");
            var output = child.StandardOutput.ReadToEndAsync(cancellationToken);
            var errors = child.StandardError.ReadToEndAsync(cancellationToken);
            try { await child.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(12), cancellationToken); }
            catch (Exception error) when (error is TimeoutException or OperationCanceledException)
            {
                try { child.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                throw;
            }
            await errors;
            var result = await output;
            _gpuMonitor = child.ExitCode == 0 && !string.IsNullOrWhiteSpace(result)
                ? result.Trim() : "GPU · contadores indisponíveis";
            _lastHardwareSampleAt = DateTime.UtcNow;
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException or TimeoutException)
        {
            _gpuMonitor = "GPU · contadores indisponíveis";
        }
        finally { _gpuMonitorPending = false; }
    }

    private async void SaveFishAudio_Click(object sender, RoutedEventArgs e)
    {
        if (_turn.LastFishOutput is not { } output) return;
        try
        {
            using var wave = output.OpenWave();
            await SaveFishExportAsync("fish-audio.wav", "Áudio WAV|*.wav", path => PetSpeechExport.WriteWaveAsync(path, wave));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            if (!_closeRequested)
                Status.Text = $"Não foi possível abrir o áudio para salvar. {error.Message}";
        }
    }

    private async void SaveFishPrompt_Click(object sender, RoutedEventArgs e)
    {
        var prompt = _turn.LastFishOutput?.Prompt ?? Reply.Text;
        if (!string.IsNullOrWhiteSpace(prompt))
            await SaveFishExportAsync("fish-prompt.txt", "Texto UTF-8|*.txt", path => PetSpeechExport.WritePromptAsync(path, prompt));
    }

    private async Task SaveFishExportAsync(string fileName, string filter, Func<string, Task> write)
    {
        var dialog = new SaveFileDialog { FileName = fileName, Filter = filter, AddExtension = true, OverwritePrompt = true };
        if (ShowFileDialog(dialog) != true)
            return;

        var destination = dialog.FileName;
        try
        {
            await write(destination);
            if (!_closeRequested)
                Status.Text = $"Arquivo salvo em {destination}.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!_closeRequested)
                Status.Text = $"Não foi possível salvar. {error.Message}";
        }
    }

    private void SaveFishReference_Click(object sender, RoutedEventArgs e)
    {
        if (!CanStartRecording || !_hasTranscriptForCurrentAudio || _audioInput.SelectedPath is not { } audioPath)
            return;

        var voice = FishReferenceName.Text.Trim();
        try
        {
            WslFishVoice.SaveReference(voice, audioPath, Transcript.Text);
            RefreshVoices();
            PiperModel.SelectedValue = new PetLocalVoice(null, voice).Id;
            FishReferenceName.Clear();
            Status.Text = $"Referência {voice} salva. Use Ler transcrição para testá-la no Fish local.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            Status.Text = $"Não foi possível salvar a referência. {ex.Message}";
        }
    }

    private void Reply_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_isClosed)
            UpdateButtons();
    }

    private void FormatReplyForFish_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Reply.Text))
            return;

        if (ReloadPipelineConfig() is { } warning)
        {
            Status.Text = warning;
            return;
        }
        if (_pipelineConfig.FishAudio.ListIntensity == FishAudioListIntensity.Off &&
            string.IsNullOrWhiteSpace(_pipelineConfig.FishAudio.CustomListTags))
        {
            Status.Text = "A intensidade de lista da Fish Audio está desligada em 'Configurar IAs'.";
            return;
        }

        var previewConfig = new FishAudioConfig
        {
            ApiKey = _pipelineConfig.FishAudio.ApiKey,
            Model = _pipelineConfig.FishAudio.Model,
            ReferenceId = _pipelineConfig.FishAudio.ReferenceId,
            Format = _pipelineConfig.FishAudio.Format,
            SaveDirectory = _pipelineConfig.FishAudio.SaveDirectory,
            EnablePromptFormatting = true,
            ListIntensity = _pipelineConfig.FishAudio.ListIntensity,
            CustomListTags = _pipelineConfig.FishAudio.CustomListTags
        };

        Reply.Text = FishAudioPromptFormatter.Format(Reply.Text, previewConfig);
        Status.Text = "Texto formatado para Fish Audio. Edite se quiser e clique em Ouvir.";
    }

    private async void AiDirectFish_Click(object sender, RoutedEventArgs e)
    {
        var currentText = Reply.Text;
        if (!CanStartRecording || string.IsNullOrWhiteSpace(currentText))
            return;

        if (!_studioFlowRunning)
            _flowStopRequested = false;

        using var pipeline = _turn.EnterPipeline();
        using var operation = _turn.BeginOperation();
        UpdateButtons();
        Status.Text = "Direcionando emoções para Fish Audio com IA…";

        try
        {
            SetPipelineConfig(PetAiPipelineConfigStore.Load());
            var result = await FishAudioEmotionDirectorService.DirectAsync(
                currentText,
                _pipelineConfig,
                operation.Token);

            if (_closeRequested)
                return;

            operation.Token.ThrowIfCancellationRequested();
            if (Reply.Text != currentText)
            {
                Status.Text = "Direcionamento concluído. O texto editado foi preservado.";
                return;
            }
            Reply.Text = result.DirectedText;
            Status.Text = result.Notes.Length > 0
                ? $"IA aplicou emoções ({result.ModelUsed}): {string.Join(" · ", result.Notes.Take(2))}"
                : $"Emoções Fish Audio aplicadas pela IA ({result.ModelUsed}). Revise e clique em Ouvir.";
        }
        catch (OperationCanceledException)
        {
            if (!_closeRequested)
                Status.Text = "Direcionamento de emoções cancelado.";
        }
        catch (Exception ex)
        {
            if (!_closeRequested)
                Status.Text = $"Não foi possível direcionar emoções com a IA. {ex.Message}";
        }
        finally
        {
            _turn.EndOperation(operation);
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private async void Speak_Click(object sender, RoutedEventArgs e)
    {
        _flowStopRequested = false;
        var text = Reply.SelectionLength > 0 ? Reply.SelectedText : Reply.Text;
        await SpeakTextAsync(text);
    }

    internal string TranscriptExcerpt => Transcript.SelectionLength > 0 ? Transcript.SelectedText : Transcript.Text;
    internal long TranscriptRequestRevision => _turn.RequestRevision;

    private async void ReadTranscript_Click(object sender, RoutedEventArgs e)
    {
        _flowStopRequested = false;
        await SpeakTextAsync(TranscriptExcerpt);
    }

    private void StopSpeaking_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            StopSpeaking();
            Status.Text = "Leitura interrompida.";
        }
        catch (Exception ex) { Status.Text = $"Não foi possível parar a voz. {ex.Message}"; }
        finally { UpdateButtons(); }
    }

    private async Task SpeakTextAsync(string text, CancellationToken cancellationToken = default)
    {
        if (_closeRequested || _turn.Speech is not null || string.IsNullOrWhiteSpace(text))
            return;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            PetSpeechText.Validate(text);
            StopSpeaking();
            if (_turn.Playback is { } previousPlayback)
            {
                using var waiting = _turn.BeginSpeech(cancellationToken);
                UpdateButtons();
                try { await previousPlayback.Completion.WaitAsync(waiting.Token); }
                finally { _turn.EndSpeech(waiting); }
                waiting.Token.ThrowIfCancellationRequested();
                if (_closeRequested)
                    return;
            }

            var definition = SelectedVoiceDefinition ?? throw new InvalidOperationException("Selecione um motor de voz disponível.");
            if (definition.HasRemoteConfiguration)
                SetPipelineConfig(PetAiPipelineConfigStore.Load());

            var config = _pipelineConfig.FishAudio;
            var voice = PiperModel.SelectedItem as PetLocalVoice;
            var profile = VulkanFullHardware.SelectedValue is FishVulkanProfile hardware ? hardware : FishVulkanHardware.Default;
            var request = definition.CreateRequest(text, voice, VoiceRegion.SelectedItem as string, config,
                FishGpuCodec.IsChecked == true, profile);
            var adapter = definition.OpenAdapter(config);

            if (definition.Playback == PetVoicePlayback.Native)
            {
                await SpeakWithWindowsAsync(adapter, request, cancellationToken);
                return;
            }
            if (definition.Playback == PetVoicePlayback.SavedFile)
            {
                await SpeakWithFishAudioAsync(adapter, request, cancellationToken);
                return;
            }

            var identity = definition.ExportsLocalWave ? _turn.Identify(request) : null;
            await SpeakWithLocalVoiceAsync(voice?.DisplayName ?? definition.Label, async token =>
            {
                var result = await adapter.SynthesizeAsync(request, token);
                if (result is not VoiceSynthesisResult.PcmWave wave)
                    throw new InvalidDataException("O motor local deve entregar um WAV PCM.");
                InferenceRun.Event($"Síntese local · {wave.Engine} · {wave.VoiceId} · WAV PCM");
                return (wave.Audio, identity is null ? null : identity with { Prompt = wave.EffectivePrompt });
            }, cancellationToken);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_closeRequested)
                Status.Text = $"Não foi possível iniciar a leitura. {ex.Message}";
        }
        finally
        {
            if (!_closeRequested)
                UpdateButtons();
            FinishDeferredClose();
        }
    }

    private async Task SpeakWithLocalVoiceAsync(string model, Func<CancellationToken, Task<(Stream Audio, PetSpeechIdentity? Identity)>> synthesize,
        CancellationToken cancellationToken)
    {
        using var pipeline = _turn.EnterPipeline();
        using var cancellation = _turn.BeginSpeech(cancellationToken);
        UpdateButtons();
        Status.Text = $"Preparando áudio local · {model}…";
        var requestedAt = Stopwatch.GetTimestamp();
        try
        {
            var playback = await _turn.SynthesizeAndPlayAsync(synthesize, cancellation, _openLocalAudioDevice);
            InferenceRun.Event($"Reprodução local · {model} · Play solicitado após {Stopwatch.GetElapsedTime(requestedAt).TotalSeconds:F2} s");
            _ = ObservePlaybackAsync(playback);
            _ = LogFirstAudioAsync(playback, model, requestedAt);
            if (playback.Completion.IsCompleted)
                return;

            BeginSpeechAnimation();
            Status.Text = $"Falando com {model}.";
        }
        catch
        {
            _turn.Playback?.RequestStop();
            cancellation.Token.ThrowIfCancellationRequested();
            throw;
        }
        finally
        {
            _turn.EndSpeech(cancellation);
        }
    }

    private static async Task LogFirstAudioAsync(PiperPlaybackSession playback, string model, long requestedAt)
    {
        if (await playback.FirstAudioAsync(requestedAt) is { } elapsed)
            InferenceRun.Event($"Reprodução local · {model} · dispositivo avançou após {elapsed.TotalSeconds:F2} s");
    }

    private async Task ObservePlaybackAsync(PiperPlaybackSession playback, string? savedFile = null)
    {
        var error = await playback.Completion;
        if (!_turn.EndPlayback(playback, error))
            return;

        if (!_closeRequested)
        {
            if (!playback.StopRequested)
            {
                EndSpeechAnimation();
                Status.Text = error is not null ? error.Message : savedFile is null
                    ? "Leitura finalizada." : $"Áudio concluído ({Path.GetFileName(savedFile)}).";
            }
            else if (error is not null)
                Status.Text = $"Não foi possível finalizar a leitura. {error.Message}";
            UpdateButtons();
        }
        FinishDeferredClose();
    }

    private async Task SpeakWithWindowsAsync(IVoiceSynthesisAdapter adapter, VoiceSynthesisRequest request, CancellationToken cancellationToken)
    {
        using var pipeline = _turn.EnterPipeline();
        using var cancellation = _turn.BeginSpeech(cancellationToken);
        UpdateButtons();
        try
        {
            if (await adapter.SynthesizeAsync(request, cancellation.Token) is not VoiceSynthesisResult.NativeSpeech speech)
                throw new InvalidDataException("O adaptador do Windows deve entregar reprodução nativa.");
            cancellation.Token.ThrowIfCancellationRequested();
            var completion = speech.PlayAsync(cancellation.Token);
            _playingNativeSpeech = true;
            BeginSpeechAnimation();
            Status.Text = "Falando com a voz do Windows.";
            await completion;
            if (!_closeRequested) Status.Text = "Leitura finalizada.";
        }
        finally
        {
            _playingNativeSpeech = false;
            EndSpeechAnimation();
            _turn.EndSpeech(cancellation);
        }
    }

    private async Task SpeakWithFishAudioAsync(IVoiceSynthesisAdapter adapter, VoiceSynthesisRequest request,
        CancellationToken cancellationToken)
    {
        using var pipeline = _turn.EnterPipeline();
        using var cancellation = _turn.BeginSpeech(cancellationToken);
        UpdateButtons();
        Status.Text = "Gerando áudio na Fish Audio…";
        try
        {
            if (await adapter.SynthesizeAsync(request, cancellation.Token) is not VoiceSynthesisResult.SavedAudio result)
                throw new InvalidDataException("O adaptador Fish Audio API deve entregar um arquivo de áudio.");
            var audioPath = result.Path;
            cancellation.Token.ThrowIfCancellationRequested();
            if (_closeRequested)
                return;

            var playback = _turn.PlaySavedFile(cancellation, audioPath, _openLocalAudioDevice);
            _ = ObservePlaybackAsync(playback, audioPath);
            if (playback.Completion.IsCompleted) return;
            BeginSpeechAnimation();
            Status.Text = $"Falando com Fish Audio • salvo em {Path.GetFileName(audioPath)}.";
        }
        catch
        {
            cancellation.Token.ThrowIfCancellationRequested();
            throw;
        }
        finally
        {
            _turn.EndSpeech(cancellation);
        }
    }

    private void StopSpeaking()
    {
        EndSpeechAnimation();
        _turn.StopSpeech();
    }

    private void BeginSpeechAnimation()
    {
        if (_closeRequested)
            return;

        _speakingPet = Application.Current.Windows.OfType<PetWindow>().FirstOrDefault();
        _speakingPet?.BeginSpeechAnimation();
        _windowsSpeechFrame = 0;
        _speechTimer.Start();
    }

    private void UpdateSpeechAnimation(object? sender, EventArgs e)
    {
        try
        {
            if (_turn.Playback is { StopRequested: false } playback)
            {
                _speakingPet?.SetSpeechLevel(playback.HasLevelMeter
                    ? playback.GetLevel()
                    : 0.35 + 0.25 * Math.Sin(_windowsSpeechFrame++ * 0.55));
                return;
            }

            if (_playingNativeSpeech)
            {
                _speakingPet?.SetSpeechLevel(0.32 + 0.27 * Math.Sin(_windowsSpeechFrame++ * 0.55));
                return;
            }

            EndSpeechAnimation();
            UpdateButtons();
        }
        catch (Exception ex)
        {
            EndSpeechAnimation();
            Status.Text = $"Não foi possível acompanhar a animação da voz. {ex.Message}";
            UpdateButtons();
        }
    }

    private void EndSpeechAnimation()
    {
        _speechTimer.Stop();
        _speakingPet?.EndSpeechAnimation();
        _speakingPet = null;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => CancelOperation();

    private void CancelOperation()
    {
        if (TryCancelPendingQuery("Consulta cancelada."))
        {
            UpdateButtons();
            return;
        }

        if (_turn.Operation is null)
            return;

        _turn.Operation.Cancel();
        Status.Text = "Cancelando operação…";
        UpdateButtons();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
            return;

        _closeRequested = true;
        TryCancelPendingQuery(status: null);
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
        _turn.Operation is null && !_finalizing && !_recording && _turn.Speech is null && _turn.Playback is null;

    private void StopWorkForClose()
    {
        if (_isClosed)
            return;

        CancelOperation();
        try { StopSpeaking(); }
        catch (Exception error) { Status.Text = $"Não foi possível interromper a leitura. {error.Message}"; }

        if (_recording && !_finalizing)
            _ = FinishRecordingAsync();
        FinishDeferredClose();
    }

    protected override void OnClosed(EventArgs e)
    {
        _isClosed = true;
        _closeRequested = true;
        DetachStudioDescriptors();
        _hardwareTimer.Stop();
        StatusTextDescriptor.RemoveValueChanged(Status, LogVoiceStatus);
        try
        {
            if (!TryCancelPendingQuery(status: null))
                _turn.Operation?.Cancel();
            _monitorCts.Cancel();
            _monitorCts.Dispose();
            _vulkanWarmupCts?.Cancel();
            _vulkanWarmupCts?.Dispose();
            _audioInput.Dispose();
            _transcription.Dispose();
            _fishS2.Dispose();
            _fishVulkan.Dispose();
            _turn.ReleaseLastWave();
            StopSpeaking();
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

        // A Closing subscriber may veto the retry after the work has drained.
        _closeRequested = false;
        _deferredClose = null;
        UpdateButtons();
        deferredClose.TrySetResult(false);
    }

    internal sealed class DraftFieldItem : INotifyPropertyChanged
    {
        private string _value;
        private bool _isRecording;

        public DraftFieldItem(string key, string label, bool required, string questionPrompt, string? defaultValue = null)
        {
            Key = key;
            Label = label;
            Required = required;
            QuestionPrompt = questionPrompt;
            _value = defaultValue ?? string.Empty;
        }

        public string Key { get; }
        public string Label { get; }
        public bool Required { get; }
        public string QuestionPrompt { get; }
        public string DisplayHeader => Required ? $"{Label} *" : $"{Label} (opcional)";
        public string RecordButtonText => _isRecording ? "⏹ Parar" : "🎤 Gravar";

        public string Value
        {
            get => _value;
            set
            {
                if (_value == value)
                    return;
                _value = value;
                OnPropertyChanged();
            }
        }

        public bool IsRecording
        {
            get => _isRecording;
            set
            {
                if (_isRecording == value)
                    return;
                _isRecording = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(RecordButtonText));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
