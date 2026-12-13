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
    private CancellationTokenSource? _operation;
    private object? _speechVoice;
    private CancellationTokenSource? _speechSynthesis;
    private PiperPlaybackSession? _piperPlayback;
    private WaveOutEvent? _fishOutput;
    private MediaFoundationReader? _fishReader;
    private readonly WslFishS2Session _fishS2 = new();
    private readonly FishVulkanSession _fishVulkan = new();
    private readonly DispatcherTimer _hardwareTimer = new() { Interval = TimeSpan.FromSeconds(1) };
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
    private (byte[] Wave, string Prompt)? _lastLocalFishOutput;
    private readonly DispatcherTimer _speechTimer = new() { Interval = TimeSpan.FromMilliseconds(PiperPlaybackAudio.FrameMilliseconds) };
    private PetWindow? _speakingPet;
    private int _windowsSpeechFrame;
    private bool _hasTranscriptForCurrentAudio;
    private string? _modelPath;
    private string? _lastRawTranscript;
    private string? _recordingSlotKey;
    private bool _syncingDraftFields;
    private PetAiPipelineConfig _pipelineConfig = new();
    private bool _updatingAutoProofread;
    private readonly LiveDraftSession _liveDraft = new();
    private readonly ObservableCollection<DraftFieldItem> _draftFields = new();
    private (Guid Id, string Path, string Title, TaskNoteStore Store)? _taskToOpen;
    private long _transcriptRevision;
    private (int Start, int Length) _transcriptSelection;
    private bool _recording;
    private bool _awaitingOllama;
    private bool _finalizing;
    private bool _closeRequested;
    private bool _isClosed;
    private TaskCompletionSource<bool>? _deferredClose;

    public PetVoiceWindow() : this(PetChatService.AskAsync)
    {
    }

    internal PetVoiceWindow(Func<string, CancellationToken, Task<PetReply>> askOllama,
        Action<Guid, string, TaskNoteStore>? openTask = null,
        Func<string, PetAiPipelineConfig, CancellationToken, Task<ProofreadResult>>? proofread = null)
    {
        _askOllama = askOllama;
        _proofread = proofread ?? TranscriptProofreaderService.ProofreadAsync;
        _openTask = openTask ?? ((id, path, store) => TaskNoteWindow.OpenSavedFromFile(id, path, store));
        InitializeComponent();
        StatusTextDescriptor.AddValueChanged(Status, LogVoiceStatus);
        _hardwareTimer.Tick += HardwareMonitor_Tick;
        _hardwareTimer.Start();
        _speechTimer.Tick += UpdateSpeechAnimation;
        string? catalogWarning = null;
        try
        {
            var registry = InferenceModelRegistry.Load();
            _defaultModel = WhisperTranscriptionService.ToOption(registry.Resolve("whisper.net", "base"));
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
        VoiceRegion.ItemsSource = WslPiperVoice.Regions;
        VoiceRegion.SelectedItem = "Brasil";
        if (PiperModel.Items.Count > 0)
            VoiceEngine.SelectedValue = PetVoiceEngine.PiperWsl;
        var configurationWarning = ReloadPipelineConfig();
        if (configurationWarning is not null)
            _pipelineConfig.Proofreader.AutoRunAfterTranscription = false;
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
        FishVoiceOption.Content = config.FishAudio.ReferenceId == FishAudioTtsService.DefaultReferenceId
            ? "Po Kung Fu Panda (Fish Audio API)"
            : "Fish Audio API (voz configurada)";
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
        _transcriptRevision++;
        TranscriptRequestRevision++;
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
        TranscriptRequestRevision++;
        TryCancelPendingQuery(TranscriptChangedStatus);
        UpdateButtons();
    }

    private bool TryCancelPendingQuery(string? status)
    {
        if (!_awaitingOllama || _operation is not { } pending)
            return false;

        _awaitingOllama = false;
        _operation = null;
        if (status is not null)
            Status.Text = status;
        pending.Cancel();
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
            RestoreRawButton.Visibility = !string.IsNullOrEmpty(_lastRawTranscript) &&
                                          !string.Equals(Transcript.Text, _lastRawTranscript, StringComparison.Ordinal)
                ? Visibility.Visible
                : Visibility.Collapsed;
            RestoreRawButton.IsEnabled = idle;
        }
        if (ConfigAiButton != null)
            ConfigAiButton.IsEnabled = idle;
        CancelButton.IsEnabled = _operation is { IsCancellationRequested: false };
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
            SaveFishAudioButton.IsEnabled = _lastLocalFishOutput is not null;
        if (ReplayFishButton is not null)
            ReplayFishButton.IsEnabled = idle && _lastLocalFishOutput is not null;
        if (SaveFishPromptButton is not null)
            SaveFishPromptButton.IsEnabled = !string.IsNullOrWhiteSpace(_lastLocalFishOutput?.Prompt ?? Reply.Text);
        StopSpeakingButton.IsEnabled = !_closeRequested &&
            (_speechTimer.IsEnabled || _speechSynthesis is { IsCancellationRequested: false } ||
             _piperPlayback is { StopRequested: false } || _fishOutput is not null);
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
    }

    internal bool CanStartRecording =>
        !_recording && !_finalizing && _operation is null && _speechSynthesis is null && !_closeRequested;

    private void Record_Click(object sender, RoutedEventArgs e) => StartRecording();

    internal void StartRecording()
    {
        if (!CanStartRecording)
            return;

        try
        {
            if (Microphones.SelectedIndex < 0)
                throw new InvalidOperationException("Nenhum microfone disponível.");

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
    internal event EventHandler? RecordingFinished;

    private async Task ObserveRecordingCompletionAsync(Task<string> completion)
    {
        try { await completion; }
        catch (Exception) { /* FinishRecordingAsync reports the original error. */ }

        if (ReferenceEquals(completion, _audioInput.RecordingCompletion))
            await FinishRecordingAsync();
    }

    private async void Stop_Click(object sender, RoutedEventArgs e) => await FinishRecordingAsync();

    internal async Task FinishRecordingAsync(bool transcribe = false)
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
        }

        if (_closeRequested)
            FinishDeferredClose();
        else if (selected && transcribe)
        {
            if (UseUbuntu.IsChecked != true && !WhisperLocalModel.IsAvailable(_modelPath))
                UseUbuntu.IsChecked = true;
            await TranscribeAsync();
        }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Áudio WAV (*.wav)|*.wav" };
        if (dialog.ShowDialog(this) != true) return;
        try { SelectAudio(dialog.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { Status.Text = $"Não foi possível importar o WAV. {ex.Message}"; }
    }

    private void SelectAudio(string path)
    {
        _audioInput.Import(path);
        _transcriptRevision++;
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
        if (dialog.ShowDialog(this) != true)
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

        if (Microphones.SelectedIndex < 0)
        {
            Status.Text = "Selecione um microfone para gravar a resposta deste campo.";
            return;
        }

        try
        {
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

        foreach (var item in _draftFields)
        {
            if (!string.IsNullOrWhiteSpace(item.Value))
                _liveDraft.SetFieldDirect(item.Key, item.Value);
        }

        var (title, steps) = _liveDraft.BuildTaskProposalData();
        var proposal = PetTaskProposal.Create(
            new PetReply("create_task", string.Empty, title, steps),
            RenderConsolidatedDraft(),
            TranscriptRequestRevision);

        Reply.Text = await ConfirmAndCreateTaskAsync(proposal, CancellationToken.None);
        Status.Text = "Fluxo de Lista de Tarefas concluído.";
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
        Clipboard.SetText(RenderConsolidatedDraft());
        Status.Text = "Chamado copiado para a área de transferência.";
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
        if (string.IsNullOrEmpty(_lastRawTranscript))
            return;

        Transcript.Text = _lastRawTranscript;
        Status.Text = "Transcrição bruta original restaurada.";
        UpdateButtons();
    }

    private void AutoProofread_Changed(object sender, RoutedEventArgs e)
    {
        if (AutoProofreadCheck == null || !IsLoaded || _updatingAutoProofread)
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
            var dialog = new PetAiConfigWindow { Owner = this };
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

        var revision = _transcriptRevision;
        _lastRawTranscript ??= Transcript.Text;
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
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
            _operation = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private bool CanApplyProofreading(long revision)
    {
        if (revision != _transcriptRevision)
        {
            Status.Text = "A revisão terminou. O texto editado durante a operação foi preservado.";
            return false;
        }

        return true;
    }

    private async Task TranscribeAsync()
    {
        if (_audioInput.SelectedPath is not { } audioPath || !CanStartRecording)
            return;

        using var pipeline = InferenceRun.BeginPipeline();
        var revision = _transcriptRevision;
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        Status.Text = "Preparando áudio…";

        try
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            string transcript;
            if (UseUbuntu.IsChecked == true)
            {
                var model = (UbuntuModel.SelectedItem as AsrModelDefinition)?.Id
                    ?? throw new InvalidOperationException("Selecione um modelo do catálogo para o WSL.");
                Status.Text = $"Transcrevendo com faster-whisper {model} no WSL…";
                transcript = await _transcription.WslAsync(audioPath, model, cancellation.Token);
            }
            else
                transcript = await TranscribeLocallyAsync(audioPath, cancellation);

            cancellation.Token.ThrowIfCancellationRequested();
            if (revision != _transcriptRevision)
            {
                Status.Text = "A transcrição terminou. O texto editado durante a operação foi preservado.";
                return;
            }

            if (string.IsNullOrWhiteSpace(transcript))
            {
                Status.Text = "Nenhuma fala foi reconhecida.";
                return;
            }

            _lastRawTranscript = transcript;
            Transcript.Text = transcript;
            _hasTranscriptForCurrentAudio = true;

            string? knowledgeWarning = null;
            string? reviewWarning = null;
            var shouldAutoProofread = AutoProofreadCheck?.IsChecked == true && _pipelineConfig.Proofreader.Enabled;
            if (shouldAutoProofread)
            {
                var reviewRevision = _transcriptRevision;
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
            Status.Text = "Transcrição cancelada.";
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
            _operation = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private Task<string> TranscribeLocallyAsync(string audioPath, CancellationTokenSource cancellation)
    {
        var modelPath = _modelPath ?? throw new InvalidOperationException("Selecione um modelo GGML local.");
        var progress = new Progress<string>(message =>
        {
            if (_operation == cancellation && !cancellation.IsCancellationRequested)
                Status.Text = message;
        });
        return _transcription.WindowsAsync(audioPath, modelPath, _defaultModel, progress, cancellation.Token);
    }

    private async void Ask_Click(object sender, RoutedEventArgs e) => await AskAsync();

    internal async Task AskAsync()
    {
        if (!CanStartRecording)
            return;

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

        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        _awaitingOllama = true;
        UpdateButtons();
        Status.Text = "Consultando o Ollama…";
        try
        {
            var isStartTrigger = trigger.Kind is TriggerKind.StartTicketTemplate
                or TriggerKind.StartTaskTemplate
                or TriggerKind.StartTextTemplate;

            if (isStartTrigger || _liveDraft.IsActive)
            {
                if (trigger.MatchedRule != null)
                    _liveDraft.StartFromRule(trigger.MatchedRule);
                else if (trigger.Kind == TriggerKind.StartTicketTemplate)
                    _liveDraft.StartTicketTemplate();
                else if (trigger.Kind == TriggerKind.StartTaskTemplate)
                    _liveDraft.StartTaskTemplate();
                else if (trigger.Kind == TriggerKind.StartTextTemplate)
                    _liveDraft.StartTextTemplate();

                var turn = await LiveDraftAgentService.ProcessTurnAsync(
                    _liveDraft, isStartTrigger ? trigger.RemainderText : text,
                    _pipelineConfig, cancellation.Token);

                if (_operation != cancellation)
                    return;

                _awaitingOllama = false;
                cancellation.Token.ThrowIfCancellationRequested();

                // Fallback determinístico: se o usuário respondeu objetivamente após uma pergunta e a IA não emitiu patch,
                // preenche diretamente o primeiro campo obrigatório pendente para não repetir a pergunta em loop.
                if (turn.AppliedPatches.Count == 0 && !string.IsNullOrWhiteSpace(text) && !isStartTrigger &&
                    _liveDraft.TryExtractStructuredFields(text) == 0)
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
                    rawText: _lastRawTranscript ?? text,
                    revisedText: text,
                    triggerLabel: trigger.Kind == TriggerKind.None ? "Campo Vivo Ativo" : trigger.Kind.ToString(),
                    ragHits: turn.RagHits,
                    patches: turn.AppliedPatches);

                if (!cancellation.IsCancellationRequested && SpeakAutomatically.IsChecked == true)
                    await SpeakTextAsync(Reply.Text, cancellation.Token);
                return;
            }

            var reply = await _askOllama(text, cancellation.Token);
            if (_operation != cancellation)
                return;

            _awaitingOllama = false;
            cancellation.Token.ThrowIfCancellationRequested();
            if (revision != TranscriptRequestRevision)
            {
                Status.Text = "O texto ou a seleção mudou durante a consulta. Envie o trecho atualizado.";
                return;
            }

            var createsTask = reply.Action == "create_task";
            Reply.Text = createsTask
                ? await ConfirmAndCreateTaskAsync(PetTaskProposal.Create(reply, text, revision), cancellation.Token)
                : reply.Reply;
            Status.Text = "Resposta recebida.";
            if (!cancellation.IsCancellationRequested && SpeakAutomatically.IsChecked == true)
                await SpeakTextAsync(Reply.Text, cancellation.Token);
            if (!createsTask)
                cancellation.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (_operation == cancellation)
                Status.Text = "Consulta cancelada.";
        }
        catch (Exception ex)
        {
            if (_operation == cancellation)
                Status.Text = $"Não foi possível concluir o pedido. {ex.Message}";
        }
        finally
        {
            if (_operation == cancellation)
            {
                _awaitingOllama = false;
                _operation = null;
                UpdateButtons();
                FinishDeferredClose();
            }
        }
    }

    private async Task<string> ConfirmAndCreateTaskAsync(PetTaskProposal proposal, CancellationToken cancellationToken)
    {
        Reply.Text = proposal.Preview;
        var confirmation = new PetTaskConfirmationWindow(proposal) { Owner = this };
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
                var retry = MessageBox.Show(this,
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

    private void RefreshVoices_Click(object sender, RoutedEventArgs e) => RefreshVoices();

    private readonly Dictionary<string, string> _lastVoiceByCatalog = new();
    private PetVoiceEngine? SelectedEngine => VoiceEngine.SelectedValue as PetVoiceEngine?;
    private static bool UsesFishReference(PetVoiceEngine? engine) =>
        engine is PetVoiceEngine.Fish15Wsl or PetVoiceEngine.FishS2Wsl or PetVoiceEngine.FishS2Vulkan;

    private void RefreshVoices()
    {
        if (VoiceAvailability is null || VoiceRegion is null || PiperModel is null)
            return;

        var engine = SelectedEngine;
        var usePiper = engine == PetVoiceEngine.PiperWsl;
        var useFish = engine == PetVoiceEngine.FishApi;
        var useLocalFish = UsesFishReference(engine);
        if (FishReferenceControls is not null)
            FishReferenceControls.Visibility = useLocalFish ? Visibility.Visible : Visibility.Collapsed;
        if (FishExportControls is not null && FishGpuCodec is not null)
        {
            FishExportControls.Visibility = useLocalFish ? Visibility.Visible : Visibility.Collapsed;
            FishGpuCodec.Visibility = engine == PetVoiceEngine.FishS2Wsl ? Visibility.Visible : Visibility.Collapsed;
            VulkanFullHardware.Visibility = engine == PetVoiceEngine.FishS2Vulkan ? Visibility.Visible : Visibility.Collapsed;
        }
        VoiceRegion.IsEnabled = usePiper;
        PiperModel.IsEnabled = usePiper || useLocalFish;
        if (PiperModel.SelectedItem is PetLocalVoice selected)
            _lastVoiceByCatalog[selected.Region ?? "fish"] = selected.Id;
        try
        {
            var region = useLocalFish ? null : VoiceRegion.SelectedItem as string;
            var keys = useLocalFish ? WslFishVoice.ListVoices()
                : region is not null ? WslPiperVoice.ListModels(region) : [];
            var voices = keys.Select(key => new PetLocalVoice(region, key)).ToArray();
            PiperModel.ItemsSource = voices;
            PiperModel.SelectedValue = _lastVoiceByCatalog.GetValueOrDefault(region ?? "fish") ?? voices.FirstOrDefault()?.Id;
            if (useLocalFish)
            {
                VoiceAvailability.Text = voices.Length == 0
                    ? "Nenhuma referência Fish Speech instalada."
                    : engine == PetVoiceEngine.FishS2Vulkan
                        ? "Fish S2 Pro Q4 · RX 580 Vulkan + CPU"
                    : engine == PetVoiceEngine.FishS2Wsl
                        ? "Fish S2 Pro • geração local no WSL • aceita tags como [sad] e [happy]"
                        : "Fish Speech 1.5 • geração local no WSL";
            }
            else if (useFish)
            {
                SetPipelineConfig(PetAiPipelineConfigStore.Load());
                var hasKey = !string.IsNullOrWhiteSpace(FishAudioTtsService.ResolveApiKey(_pipelineConfig.FishAudio));
                VoiceAvailability.Text = hasKey
                    ? $"Fish Audio ({_pipelineConfig.FishAudio.Model}) • áudios em: {FishAudioTtsService.ResolveSaveDirectory(_pipelineConfig.FishAudio)}"
                    : "Fish Audio: informe a API Key em 'Configurar IAs' para sintetizar vozes.";
            }
            else
            {
                VoiceAvailability.Text = usePiper && voices.Length == 0
                    ? "Nenhuma voz Piper instalada para esta região."
                    : "";
            }
        }
        catch (Exception ex)
        {
            PiperModel.ItemsSource = null;
            VoiceAvailability.Text = $"Não foi possível listar as vozes. {ex.Message}";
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
        if (_lastLocalFishOutput is not { } last || _speechSynthesis is not null || _closeRequested)
            return;
        try
        {
            StopSpeaking();
            if (_piperPlayback is { } previous)
                await previous.Completion;
            if (!_closeRequested)
                await SpeakWithLocalVoiceAsync("áudio salvo", _ => Task.FromResult<Stream>(new MemoryStream(last.Wave, false)), default);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
            if (!_closeRequested) Status.Text = $"Não foi possível reproduzir o áudio. {error.Message}";
        }
        finally
        {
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
        if (!_gpuMonitorPending && DateTime.UtcNow - _lastGpuPoll >= TimeSpan.FromSeconds(5))
        {
            _lastGpuPoll = DateTime.UtcNow;
            _ = UpdateGpuMonitorAsync();
        }
        if (!_wslMonitorPending && DateTime.UtcNow - _lastWslPoll >= TimeSpan.FromSeconds(5))
        {
            _lastWslPoll = DateTime.UtcNow;
            _ = UpdateWslMonitorAsync();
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
        foreach (var operation in operations)
            InferenceRun.Event(operation);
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
                workerDetails.Add($"{worker.Name} · PID {worker.Id} · CPU Windows {childCpu} · RAM Windows {child.WorkingSet64 / 1048576.0:F0} MiB");
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception) { }
        }
        foreach (var id in _workerCpu.Keys.Except(workers.Select(item => item.Id)).ToArray())
            _workerCpu.Remove(id);
        HardwareMonitorText.Text = $"Sistema · CPU {systemCpu} · RAM {memoryText}\n" +
            $"Processadores lógicos {Environment.ProcessorCount} · RAM livre {memory.AvailablePhysical / 1073741824.0:F1} GiB\n" +
            $"App · CPU {usage:F1}% · RAM {process.WorkingSet64 / 1048576.0:F0} MiB\n" +
            $"Ollama (processos Windows) · RAM {ollamaMemory / 1048576.0:F0} MiB\n" +
            $"Etapa · {Status.Text}\n" +
            $"Inferências ativas · {(operations.Length > 0 ? string.Join("\n", operations) : "nenhuma")}\n" +
            $"Processos · {(workerDetails.Count > 0 ? string.Join("\n", workerDetails) : "nenhum processo temporário")}\n" +
            "Fish S2 residente no WSL · CPU e RAM nos registros abaixo\n" +
            $"{_wslMonitor}\n" +
            $"{_gpuMonitor}\nTemperaturas · sensores indisponíveis";
        if (!HardwareLogText.IsVisible) return;
        var logs = InferenceRun.RecentEvents();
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

    private async Task UpdateWslMonitorAsync()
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
            var output = child.StandardOutput.ReadToEndAsync();
            var errors = child.StandardError.ReadToEndAsync();
            try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12)); }
            catch (TimeoutException)
            {
                try { child.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                throw;
            }
            await errors;
            var result = await output;
            _wslMonitor = child.ExitCode == 0 && !string.IsNullOrWhiteSpace(result)
                ? result.Trim() : "WSL · métricas indisponíveis";
        }
        catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException or TimeoutException)
        {
            _wslMonitor = "WSL · métricas indisponíveis";
        }
        finally { _wslMonitorPending = false; }
    }

    private async Task UpdateGpuMonitorAsync()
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
            var output = child.StandardOutput.ReadToEndAsync();
            var errors = child.StandardError.ReadToEndAsync();
            try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12)); }
            catch (TimeoutException)
            {
                try { child.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                throw;
            }
            await errors;
            var result = await output;
            _gpuMonitor = child.ExitCode == 0 && !string.IsNullOrWhiteSpace(result)
                ? result.Trim() : "GPU · contadores indisponíveis";
        }
        catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException or TimeoutException)
        {
            _gpuMonitor = "GPU · contadores indisponíveis";
        }
        finally { _gpuMonitorPending = false; }
    }

    private async void SaveFishAudio_Click(object sender, RoutedEventArgs e)
    {
        if (_lastLocalFishOutput is { } output)
            await SaveFishExportAsync("fish-audio.wav", "Áudio WAV|*.wav", output.Wave);
    }

    private async void SaveFishPrompt_Click(object sender, RoutedEventArgs e)
    {
        var prompt = _lastLocalFishOutput?.Prompt ?? Reply.Text;
        if (!string.IsNullOrWhiteSpace(prompt))
            await SaveFishExportAsync("fish-prompt.txt", "Texto UTF-8|*.txt", Encoding.UTF8.GetBytes(prompt));
    }

    private async Task SaveFishExportAsync(string fileName, string filter, byte[] data)
    {
        var dialog = new SaveFileDialog { FileName = fileName, Filter = filter, AddExtension = true, OverwritePrompt = true };
        if (dialog.ShowDialog(this) != true)
            return;

        var destination = dialog.FileName;
        var pending = Path.Combine(Path.GetDirectoryName(destination)!, $".fish-{Guid.NewGuid():N}.tmp");
        try
        {
            try
            {
                await File.WriteAllBytesAsync(pending, data);
                File.Move(pending, destination, overwrite: true);
            }
            finally
            {
                if (File.Exists(pending))
                    File.Delete(pending);
            }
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

        using var operation = new CancellationTokenSource();
        _operation = operation;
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
            _operation = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private async void Speak_Click(object sender, RoutedEventArgs e)
    {
        var text = Reply.SelectionLength > 0 ? Reply.SelectedText : Reply.Text;
        await SpeakTextAsync(text);
    }

    internal string TranscriptExcerpt => Transcript.SelectionLength > 0 ? Transcript.SelectedText : Transcript.Text;
    internal long TranscriptRequestRevision { get; private set; }

    private async void ReadTranscript_Click(object sender, RoutedEventArgs e) => await SpeakTextAsync(TranscriptExcerpt);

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
        if (_closeRequested || _speechSynthesis is not null || string.IsNullOrWhiteSpace(text))
            return;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            PetSpeechText.Validate(text);
            StopSpeaking();
            if (_piperPlayback is { } previousPlayback)
            {
                using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _speechSynthesis = waiting;
                UpdateButtons();
                try { await previousPlayback.Completion.WaitAsync(waiting.Token); }
                finally { _speechSynthesis = null; }
                waiting.Token.ThrowIfCancellationRequested();
                if (_closeRequested)
                    return;
            }

            var engine = SelectedEngine;
            if (engine == PetVoiceEngine.FishApi)
            {
                await SpeakWithFishAudioAsync(text, cancellationToken);
                return;
            }

            if (UsesFishReference(engine))
            {
                if (PiperModel.SelectedItem is not PetLocalVoice { Region: null, ModelKey: var fishVoice })
                    throw new InvalidOperationException("Selecione uma voz Fish Speech local.");
                var s2 = engine == PetVoiceEngine.FishS2Wsl;
                var vulkan = engine == PetVoiceEngine.FishS2Vulkan;
                var gpuCodec = s2 && FishGpuCodec.IsChecked == true;
                var hardware = VulkanFullHardware.SelectedValue is FishVulkanProfile profile ? profile : FishVulkanProfile.FullGpu;
                await SpeakWithLocalVoiceAsync(fishVoice,
                    token => vulkan ? _fishVulkan.SynthesizeAsync(text, fishVoice, token, hardware)
                        : s2 ? _fishS2.SynthesizeAsync(text, fishVoice, token, gpuCodec)
                        : WslFishVoice.SynthesizeAsync(text, fishVoice, token),
                    cancellationToken, text);
                return;
            }

            if (engine == PetVoiceEngine.PiperWsl)
            {
                if (PiperModel.SelectedItem is not PetLocalVoice { Region: string region, ModelKey: var model })
                    throw new InvalidOperationException("Selecione uma região com um modelo instalado.");
                await SpeakWithLocalVoiceAsync(model, async token => await WslPiperVoice.SynthesizeAsync(text, region, model, token),
                    cancellationToken);
                return;
            }

            if (engine != PetVoiceEngine.WindowsSpeech)
                throw new InvalidOperationException("Selecione um motor de voz disponível.");
            if (_speechVoice is null)
            {
                var voiceType = Type.GetTypeFromProgID("SAPI.SpVoice")
                    ?? throw new InvalidOperationException("A síntese de voz do Windows está indisponível.");
                _speechVoice = Activator.CreateInstance(voiceType)
                    ?? throw new InvalidOperationException("Não foi possível iniciar a síntese de voz.");
            }

            dynamic voice = _speechVoice;
            dynamic voices = voice.GetVoices("Language=416", "");
            try
            {
                if (voices.Count == 0)
                    throw new InvalidOperationException("Nenhuma voz de desktop em português do Brasil foi encontrada.");

                object token = voices.Item(0);
                try { voice.Voice = token; }
                finally { Marshal.ReleaseComObject(token); }
                const int asyncPurgePlainText = 1 | 2 | 16;
                voice.Speak(text, asyncPurgePlainText);
                BeginSpeechAnimation();
            }
            finally { Marshal.ReleaseComObject(voices); }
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

    private async Task SpeakWithLocalVoiceAsync(string model, Func<CancellationToken, Task<Stream>> synthesize,
        CancellationToken cancellationToken, string? fishPrompt = null)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _speechSynthesis = cancellation;
        UpdateButtons();
        Status.Text = $"Preparando áudio local · {model}…";
        var requestedAt = Stopwatch.GetTimestamp();
        PiperPlaybackAudio? prepared = null;
        try
        {
            var token = cancellation.Token;
            (prepared, var wave) = await Task.Run(async () =>
            {
                var audio = await synthesize(token);
                var playbackAudio = PiperPlaybackAudio.Prepare(audio, token);
                try
                {
                    var copy = fishPrompt is null ? null : await playbackAudio.CopyWaveBeforePlaybackAsync(token);
                    return (playbackAudio, copy);
                }
                catch
                {
                    playbackAudio.Dispose();
                    throw;
                }
            }, token);
            token.ThrowIfCancellationRequested();
            if (_closeRequested)
                return;
            if (fishPrompt is not null && wave is not null)
                _lastLocalFishOutput = (wave, fishPrompt);

            var output = new WaveOutEvent();
            var audio = prepared;
            prepared = null;
            var playback = _piperPlayback = PiperPlaybackSession.Start(output, audio);
            InferenceRun.Event($"Reprodução local · {model} · Play solicitado após {Stopwatch.GetElapsedTime(requestedAt).TotalSeconds:F2} s");
            _ = ObservePiperPlaybackAsync(playback);
            if (playback.Completion.IsCompleted)
                return;

            BeginSpeechAnimation();
            Status.Text = $"Falando com {model}.";
        }
        catch
        {
            _piperPlayback?.RequestStop();
            cancellation.Token.ThrowIfCancellationRequested();
            throw;
        }
        finally
        {
            prepared?.Dispose();
            _speechSynthesis = null;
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
            if (!playback.StopRequested)
            {
                EndSpeechAnimation();
                Status.Text = error is null ? "Leitura finalizada." : error.Message;
            }
            else if (error is not null)
                Status.Text = $"Não foi possível finalizar a leitura. {error.Message}";
            UpdateButtons();
        }
        FinishDeferredClose();
    }

    private async Task SpeakWithFishAudioAsync(string text, CancellationToken cancellationToken)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _speechSynthesis = cancellation;
        UpdateButtons();
        Status.Text = "Gerando áudio na Fish Audio…";
        try
        {
            SetPipelineConfig(PetAiPipelineConfigStore.Load());
            var audioPath = await FishAudioTtsService.SynthesizeToFileAsync(
                text,
                _pipelineConfig.FishAudio,
                cancellationToken: cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (_closeRequested)
                return;

            var reader = new MediaFoundationReader(audioPath);
            var output = new WaveOutEvent();
            try
            {
                output.Init(reader);
            }
            catch
            {
                output.Dispose();
                reader.Dispose();
                throw;
            }

            _fishReader = reader;
            _fishOutput = output;
            output.PlaybackStopped += (_, args) => Dispatcher.BeginInvoke(() =>
            {
                if (_fishOutput != output)
                    return;

                DisposeFishPlayback();
                EndSpeechAnimation();
                if (!_closeRequested)
                {
                    Status.Text = args.Exception is null
                        ? $"Áudio concluído ({Path.GetFileName(audioPath)})."
                        : $"Erro ao reproduzir áudio da Fish Audio. {args.Exception.Message}";
                    UpdateButtons();
                }
                FinishDeferredClose();
            });

            output.Play();
            BeginSpeechAnimation();
            Status.Text = $"Falando com Fish Audio • salvo em {Path.GetFileName(audioPath)}.";
        }
        catch
        {
            DisposeFishPlayback();
            cancellation.Token.ThrowIfCancellationRequested();
            throw;
        }
        finally
        {
            _speechSynthesis = null;
        }
    }

    private void DisposeFishPlayback()
    {
        var output = _fishOutput;
        var reader = _fishReader;
        _fishOutput = null;
        _fishReader = null;
        if (output is not null)
        {
            try { output.Stop(); }
            catch { }
            output.Dispose();
        }
        reader?.Dispose();
    }

    private void StopSpeaking()
    {
        EndSpeechAnimation();
        _speechSynthesis?.Cancel();
        _piperPlayback?.RequestStop();
        DisposeFishPlayback();
        if (_speechVoice is null)
            return;
        dynamic voice = _speechVoice;
        voice.Speak("", 1 | 2 | 16);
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
            if (_piperPlayback is { StopRequested: false } playback)
            {
                _speakingPet?.SetSpeechLevel(playback.GetLevel());
                return;
            }

            if (_fishOutput is { PlaybackState: PlaybackState.Playing })
            {
                _speakingPet?.SetSpeechLevel(0.35 + 0.25 * Math.Sin(_windowsSpeechFrame++ * 0.55));
                return;
            }

            if (_speechVoice is { } speechVoice && !((dynamic)speechVoice).WaitUntilDone(0))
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

        if (_operation is null)
            return;

        _operation.Cancel();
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
        _operation is null && !_finalizing && !_recording && _speechSynthesis is null && _piperPlayback is null && _fishOutput is null;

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
        _hardwareTimer.Stop();
        StatusTextDescriptor.RemoveValueChanged(Status, LogVoiceStatus);
        try
        {
            if (!TryCancelPendingQuery(status: null))
                _operation?.Cancel();
            _audioInput.Dispose();
            _transcription.Dispose();
            _fishS2.Dispose();
            _fishVulkan.Dispose();
            try { StopSpeaking(); }
            catch (COMException) { }
            finally
            {
                if (_speechVoice is not null)
                    Marshal.ReleaseComObject(_speechVoice);
            }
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
