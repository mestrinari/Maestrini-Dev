using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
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
    private static readonly WhisperModelOption BaseModel =
        WhisperTranscriptionService.SupportedModels.Single(model => model.FileName == "ggml-base.bin");

    private readonly AudioRecorderService _recorder = new();
    private readonly Func<string, CancellationToken, Task<PetReply>> _askOllama;
    private readonly Action<Guid, string, TaskNoteStore> _openTask;
    private WhisperTranscriptionService? _whisper;
    private CancellationTokenSource? _operation;
    private object? _speechVoice;
    private CancellationTokenSource? _speechSynthesis;
    private PiperPlaybackSession? _piperPlayback;
    private readonly DispatcherTimer _speechTimer = new() { Interval = TimeSpan.FromMilliseconds(PiperPlaybackAudio.FrameMilliseconds) };
    private PetWindow? _speakingPet;
    private int _windowsSpeechFrame;
    private string? _audioPath;
    private string? _modelPath;
    private string? _lastRawTranscript;
    private PetAiPipelineConfig _pipelineConfig = new();
    private readonly LiveDraftSession _liveDraft = new();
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
        Action<Guid, string, TaskNoteStore>? openTask = null)
    {
        _askOllama = askOllama;
        _openTask = openTask ?? ((id, path, store) => TaskNoteWindow.OpenSavedFromFile(id, path, store));
        InitializeComponent();
        _speechTimer.Tick += UpdateSpeechAnimation;
        _modelPath = Path.Combine(WhisperLocalModel.DefaultDirectory, BaseModel.FileName);
        ModelLabel.Text = WhisperLocalModel.IsAvailable(_modelPath)
            ? "Modelo: ggml-base.bin"
            : "Selecione um modelo Whisper GGML local (.bin).";
        AudioLabel.Text = "Grave pelo microfone ou abra um arquivo WAV.";
        VoiceRegion.ItemsSource = WslPiperVoice.Regions;
        VoiceRegion.SelectedIndex = 0;
        if (PiperModel.Items.Count > 0)
            VoiceEngine.SelectedIndex = 1;
        _pipelineConfig = PetAiPipelineConfigStore.Load();
        if (AutoProofreadCheck != null)
            AutoProofreadCheck.IsChecked = _pipelineConfig.Proofreader.Enabled && _pipelineConfig.Proofreader.AutoRunAfterTranscription;
        RefreshLiveDraftUi();
        RefreshMicrophones();
    }

    private static string PetDataPath(params string[] parts) =>
        Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaestriniDev", "PetAi", .. parts]);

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
        TranscribeButton.IsEnabled = idle && _audioPath is not null && (useUbuntu || WhisperLocalModel.IsAvailable(_modelPath));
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
        ReadTranscriptButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(Transcript.Text);
        StopSpeakingButton.IsEnabled = !_closeRequested &&
            (_speechTimer.IsEnabled || _speechSynthesis is { IsCancellationRequested: false } ||
             _piperPlayback is { StopRequested: false });
        if (UndoDraftButton != null) UndoDraftButton.IsEnabled = idle && _liveDraft.CanUndo;
        if (RedoDraftButton != null) RedoDraftButton.IsEnabled = idle && _liveDraft.CanRedo;
        if (CopyDraftButton != null) CopyDraftButton.IsEnabled = _liveDraft.IsActive;
        if (OpenDraftEditorButton != null) OpenDraftEditorButton.IsEnabled = _liveDraft.IsActive;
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
            var path = PetDataPath("Recordings", $"pet-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.wav");
            _recorder.StartRecording(path, Microphones.SelectedIndex);
            _recording = true;
            Status.Text = "Gravando…";
            if (_recorder.RecordingCompletion is { } completion)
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

        if (ReferenceEquals(completion, _recorder.RecordingCompletion))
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
            SelectAudio(await _recorder.StopRecordingAsync());
            selected = true;
            if (_recorder.ReachedDurationLimit)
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
        if (dialog.ShowDialog(this) == true)
            SelectAudio(dialog.FileName);
    }

    private void SelectAudio(string path)
    {
        _audioPath = path;
        AudioLabel.Text = $"Áudio: {Path.GetFileName(path)}";
        Status.Text = "Áudio selecionado. Clique em Transcrever para gerar o texto.";
        UpdateButtons();
    }

    private void Model_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Modelo Whisper GGML (*.bin)|*.bin" };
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

    private void RefreshLiveDraftUi()
    {
        if (LiveDraftBox == null || LiveDraftStatus == null)
            return;

        LiveDraftBox.Text = _liveDraft.RenderMarkdown();
        if (!_liveDraft.IsActive)
        {
            LiveDraftStatus.Text = "Inativo — diga \"Panda, anota isso...\" ou clique em Iniciar Chamado.";
        }
        else
        {
            var missing = _liveDraft.GetMissingRequiredSlots();
            LiveDraftStatus.Text = missing.Count == 0
                ? (_liveDraft.IsFinalized ? "Finalizado — pronto para copiar/abrir." : "Completo — pode complementar ou dizer \"finaliza\".")
                : $"Ativo — faltam {missing.Count} campo(s): {string.Join(", ", missing.Select(m => m.Label))}";
        }

        UpdateButtons();
    }

    private void StartTicket_Click(object sender, RoutedEventArgs e)
    {
        _liveDraft.StartTicketTemplate();
        RefreshLiveDraftUi();
        var missing = _liveDraft.GetMissingRequiredSlots();
        if (missing.Count > 0)
            Reply.Text = $"Chamado iniciado! {missing[0].QuestionPrompt}";
        Status.Text = "Template de chamado iniciado no Campo Vivo.";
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
        Clipboard.SetText(_liveDraft.RenderMarkdown());
        Status.Text = "Chamado copiado para a área de transferência.";
    }

    private void OpenDraftInEditor_Click(object sender, RoutedEventArgs e)
    {
        var editor = new ConsoleWindow();
        editor.Show();
        editor.DocumentText = _liveDraft.RenderMarkdown();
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
        if (AutoProofreadCheck == null || !IsLoaded)
            return;

        _pipelineConfig.Proofreader.AutoRunAfterTranscription = AutoProofreadCheck.IsChecked == true;
        try { PetAiPipelineConfigStore.Save(_pipelineConfig); }
        catch { }
    }

    private void ConfigAi_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PetAiConfigWindow { Owner = this };
        dialog.ShowDialog();
        if (dialog.Saved)
        {
            _pipelineConfig = PetAiPipelineConfigStore.Load();
            if (AutoProofreadCheck != null)
                AutoProofreadCheck.IsChecked = _pipelineConfig.Proofreader.Enabled && _pipelineConfig.Proofreader.AutoRunAfterTranscription;
            Status.Text = "Configurações de IAs atualizadas.";
            UpdateButtons();
        }
    }

    private async Task ProofreadCurrentTranscriptAsync()
    {
        var raw = Transcript.Text?.Trim();
        if (string.IsNullOrWhiteSpace(raw) || !CanStartRecording)
            return;

        _lastRawTranscript ??= Transcript.Text;
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        Status.Text = "Revisando português, sintaxe e sentido…";

        try
        {
            var result = await TranscriptProofreaderService.ProofreadAsync(raw, _pipelineConfig, cancellation.Token);
            Transcript.Text = result.CorrectedText;
            var details = result.ChangesSummary.Length > 0
                ? $" ({string.Join("; ", result.ChangesSummary)})"
                : string.Empty;
            Status.Text = $"Revisão PT-BR concluída via {result.ModelUsed}{details}.";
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

    private async Task TranscribeAsync()
    {
        if (_audioPath is not { } audioPath || !CanStartRecording)
            return;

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
                var model = ((ComboBoxItem)UbuntuModel.SelectedItem).Tag.ToString()!;
                Status.Text = $"Transcrevendo com faster-whisper {model} no WSL…";
                transcript = await Task.Run(() => WslWhisperService.TranscribeAsync(audioPath, model, cancellation.Token),
                    cancellation.Token);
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

            var shouldAutoProofread = AutoProofreadCheck?.IsChecked == true && _pipelineConfig.Proofreader.Enabled;
            if (shouldAutoProofread)
            {
                Status.Text = $"Transcrição concluída em {started.Elapsed.TotalSeconds:F1} s. Revisando português e sintaxe…";
                try
                {
                    var proof = await TranscriptProofreaderService.ProofreadAsync(transcript, _pipelineConfig, cancellation.Token);
                    if (!cancellation.Token.IsCancellationRequested)
                    {
                        Transcript.Text = proof.CorrectedText;
                        var changes = proof.ChangesSummary.Length > 0
                            ? $" ({string.Join("; ", proof.ChangesSummary)})"
                            : string.Empty;
                        Status.Text = $"Transcrição e revisão PT-BR concluídas em {started.Elapsed.TotalSeconds:F1} s{changes}.";
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception proofEx)
                {
                    Status.Text = $"Transcrição concluída ({started.Elapsed.TotalSeconds:F1} s); revisão PT-BR indisponível: {proofEx.Message}";
                }
            }
            else
            {
                Status.Text = $"Transcrição concluída em {started.Elapsed.TotalSeconds:F1} s. Revise o texto acima.";
            }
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
            _operation = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private Task<string> TranscribeLocallyAsync(string audioPath, CancellationTokenSource cancellation)
    {
        var modelPath = _modelPath ?? throw new InvalidOperationException("Selecione um modelo GGML local.");
        var whisper = _whisper ??= new WhisperTranscriptionService();
        return PetOperationDeadline.RunAsync(async token =>
        {
            var progress = new Progress<string>(message =>
            {
                if (_operation == cancellation && !token.IsCancellationRequested)
                    Status.Text = message;
            });
            var report = await Task.Run(async () =>
            {
                _ = WhisperLocalModel.Read(modelPath);
                using var temporary = PreparedWaveInput.PrepareForWhisper(audioPath, token);
                token.ThrowIfCancellationRequested();
                return await whisper.TranscribeWithModelAsync(temporary.Path, BaseModel, modelPath, progress, token);
            }, token);
            return report.Transcript;
        }, TimeSpan.FromMinutes(10), "A transcrição com o Whisper no Windows excedeu 10 minutos.", cancellation.Token);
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
        var trigger = CommandTriggerDetector.Detect(text);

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
            if (trigger.Kind == TriggerKind.StartTicketTemplate || _liveDraft.IsActive)
            {
                if (trigger.Kind == TriggerKind.StartTicketTemplate)
                    _liveDraft.StartTicketTemplate();

                var turn = await LiveDraftAgentService.ProcessTurnAsync(
                    _liveDraft, trigger.Kind == TriggerKind.StartTicketTemplate ? trigger.RemainderText : text,
                    _pipelineConfig, cancellation.Token);

                if (_operation != cancellation)
                    return;

                _awaitingOllama = false;
                cancellation.Token.ThrowIfCancellationRequested();

                RefreshLiveDraftUi();
                Reply.Text = turn.AssistantReply;
                Status.Text = turn.MissingRequiredSlots.Count == 0
                    ? "Campo Vivo completo! Diga 'finaliza' ou adicione mais detalhes."
                    : $"Campo Vivo atualizado (faltam {turn.MissingRequiredSlots.Count} campo(s) obrigatório(s)).";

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

    private void RefreshVoices()
    {
        if (VoiceAvailability is null || VoiceRegion is null || PiperModel is null)
            return;

        var usePiper = VoiceEngine.SelectedIndex == 1;
        VoiceRegion.IsEnabled = usePiper;
        PiperModel.IsEnabled = usePiper;
        var previous = PiperModel.SelectedItem as string;
        try
        {
            var voices = VoiceRegion.SelectedItem is string region ? WslPiperVoice.ListModels(region) : [];
            PiperModel.ItemsSource = voices;
            PiperModel.SelectedItem = previous is not null && voices.Contains(previous)
                ? previous
                : voices.FirstOrDefault();
            VoiceAvailability.Text = usePiper && voices.Length == 0
                ? "Nenhuma voz Piper instalada para esta região."
                : "";
        }
        catch (Exception ex)
        {
            PiperModel.ItemsSource = null;
            VoiceAvailability.Text = $"Não foi possível listar as vozes. {ex.Message}";
        }
    }

    private async void Speak_Click(object sender, RoutedEventArgs e) => await SpeakTextAsync(Reply.Text);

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

            if (VoiceEngine.SelectedIndex == 1)
            {
                if (VoiceRegion.SelectedItem is not string region || PiperModel.SelectedItem is not string model)
                    throw new InvalidOperationException("Selecione uma região com um modelo instalado.");
                await SpeakWithPiperAsync(text, region, model, cancellationToken);
                return;
            }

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

    private async Task SpeakWithPiperAsync(string text, string region, string model, CancellationToken cancellationToken)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _speechSynthesis = cancellation;
        UpdateButtons();
        Status.Text = "Gerando a voz no WSL…";
        PiperPlaybackAudio? prepared = null;
        try
        {
            var token = cancellation.Token;
            prepared = await Task.Run(async () =>
            {
                var audio = await WslPiperVoice.SynthesizeAsync(text, region, model, token);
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

    private void StopSpeaking()
    {
        EndSpeechAnimation();
        _speechSynthesis?.Cancel();
        _piperPlayback?.RequestStop();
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
        _operation is null && !_finalizing && !_recording && _speechSynthesis is null && _piperPlayback is null;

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
        try
        {
            if (!TryCancelPendingQuery(status: null))
                _operation?.Cancel();
            _recorder.Dispose();
            _whisper?.Dispose();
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
}
