using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Models;
using MaestriniDev.Services;
using MaestriniDev.Services.PetAi;
using MaestriniDev.Windows.TaskNotes;
using Microsoft.Win32;
using NAudio.Wave;

namespace MaestriniDev.Windows;

public partial class PetVoiceWindow : Window
{
    private static readonly WhisperModelOption BaseModel =
        WhisperTranscriptionService.SupportedModels.Single(model => model.FileName == "ggml-base.bin");

    private readonly AudioRecorderService _recorder = new();
    private WhisperTranscriptionService? _whisper;
    private CancellationTokenSource? _operation;
    private object? _speechVoice;
    private string? _audioPath;
    private string? _modelPath;
    private bool _recording;
    private bool _finalizing;
    private bool _closeRequested;

    public PetVoiceWindow()
    {
        InitializeComponent();
        _modelPath = PetDataPath("Models", BaseModel.FileName);
        ModelLabel.Text = File.Exists(_modelPath)
            ? "Modelo: ggml-base.bin"
            : "Selecione um modelo Whisper GGML local (.bin).";
        AudioLabel.Text = "Grave pelo microfone ou abra um arquivo WAV.";
        RefreshMicrophones();
    }

    private static string PetDataPath(params string[] parts) =>
        Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaestriniDev", "PetAi", .. parts]);

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshMicrophones();

    private void Microphones_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void Engine_Changed(object sender, RoutedEventArgs e) => UpdateButtons();

    private void Transcript_Changed(object sender, TextChangedEventArgs e) => UpdateButtons();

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

        var idle = !_recording && !_finalizing && _operation is null;
        Microphones.IsEnabled = idle;
        RefreshButton.IsEnabled = idle;
        RecordButton.IsEnabled = idle && Microphones.SelectedIndex >= 0;
        StopButton.IsEnabled = _recording && !_finalizing;
        OpenButton.IsEnabled = idle;
        var useUbuntu = UseUbuntu.IsChecked == true;
        UseUbuntu.IsEnabled = idle;
        ModelButton.IsEnabled = idle && !useUbuntu;
        TranscribeButton.IsEnabled = idle && _audioPath is not null && (useUbuntu || File.Exists(_modelPath));
        CancelButton.IsEnabled = _operation is { IsCancellationRequested: false };
        AskButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(Transcript.Text);
        SpeakButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(Reply.Text);
        StopSpeakingButton.IsEnabled = _speechVoice is not null;
    }

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            StopSpeaking();
            var path = PetDataPath("Recordings", $"pet-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.wav");
            _recorder.StartRecording(path, Microphones.SelectedIndex);
            _recording = true;
            Status.Text = "Gravando…";
        }
        catch (Exception ex)
        {
            Status.Text = $"Não foi possível iniciar a gravação. {ex.Message}";
        }

        UpdateButtons();
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        _finalizing = true;
        UpdateButtons();
        try
        {
            SelectAudio(await _recorder.StopRecordingAsync());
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
            FinishDeferredClose();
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

        _modelPath = dialog.FileName;
        ModelLabel.Text = $"Modelo: {Path.GetFileName(_modelPath)}";
        UpdateButtons();
    }

    private async void Transcribe_Click(object sender, RoutedEventArgs e)
    {
        if (_audioPath is not { } audioPath)
            return;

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
                Status.Text = "Transcrevendo com faster-whisper no Ubuntu…";
                transcript = await WslWhisperService.TranscribeAsync(audioPath, cancellation.Token);
            }
            else
                transcript = await TranscribeLocallyAsync(audioPath, cancellation);

            cancellation.Token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(transcript))
            {
                Status.Text = "Nenhuma fala foi reconhecida.";
                return;
            }

            Transcript.Text = transcript;
            Status.Text = $"Transcrição concluída em {started.Elapsed.TotalSeconds:F1} s. Revise o texto acima.";
        }
        catch (OperationCanceledException)
        {
            Status.Text = "Transcrição cancelada.";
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

    private async Task<string> TranscribeLocallyAsync(string audioPath, CancellationTokenSource cancellation)
    {
        var modelPath = _modelPath ?? throw new InvalidOperationException("Selecione um modelo GGML local.");
        var whisper = _whisper ??= new WhisperTranscriptionService();
        var progress = new Progress<string>(message =>
        {
            if (_operation == cancellation && !cancellation.IsCancellationRequested)
                Status.Text = message;
        });

        var report = await Task.Run(async () =>
        {
            using var temporary = new TempWav(audioPath, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            return await whisper.TranscribeWithModelAsync(
                temporary.Path, BaseModel, modelPath, progress, cancellation.Token);
        }, cancellation.Token);

        return report.Transcript;
    }

    private async void Ask_Click(object sender, RoutedEventArgs e)
    {
        var text = Transcript.Text.Trim();
        if (text.Length == 0)
            return;

        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        Status.Text = "Consultando o Qwen…";
        try
        {
            var reply = await PetChatService.AskAsync(text, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            Reply.Text = reply.Action == "create_task" ? ConfirmAndCreateTask(reply, text) : reply.Reply;
            Status.Text = "Resposta recebida.";
            if (SpeakAutomatically.IsChecked == true)
                SpeakReply();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Status.Text = "Consulta cancelada.";
        }
        catch (Exception ex)
        {
            Status.Text = $"Não foi possível concluir o pedido. {ex.Message}";
        }
        finally
        {
            _operation = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private string ConfirmAndCreateTask(PetReply reply, string transcript)
    {
        var steps = string.Join(Environment.NewLine, reply.Steps.Select((step, index) => $"{index + 1}. {step}"));
        var preview = $"{reply.Title}\n\n{steps}\n\nCriar e abrir esta nota de tarefa?";
        Reply.Text = $"{reply.Title}\n\n{steps}";
        if (MessageBox.Show(this, preview, "Confirmar tarefa", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return "Criação da tarefa cancelada.";

        var document = TaskNoteDocument.Create(reply.Title, notes: transcript) with
        {
            Checklist = reply.Steps.Select(step => new TaskNoteChecklistItem
            {
                Id = Guid.NewGuid(),
                Text = step.Trim()
            }).ToArray()
        };
        var store = new TaskNoteStore();
        var path = store.Save(document);
        try
        {
            TaskNoteWindow.OpenFromFile(path, store);
            return $"A tarefa {document.Title} foi criada e aberta.";
        }
        catch (Exception ex)
        {
            return $"A tarefa {document.Title} foi salva em {path}. Falha ao abrir: {ex.Message}";
        }
    }

    private void Speak_Click(object sender, RoutedEventArgs e) => SpeakReply();

    private void StopSpeaking_Click(object sender, RoutedEventArgs e)
    {
        try { StopSpeaking(); }
        catch (COMException ex) { Status.Text = $"Não foi possível parar a voz. {ex.Message}"; }
    }

    private void SpeakReply()
    {
        try
        {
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
                voice.Speak(Reply.Text, asyncPurgePlainText);
            }
            finally { Marshal.ReleaseComObject(voices); }
        }
        catch (Exception ex)
        {
            Status.Text = $"Não foi possível falar a resposta. {ex.Message}";
        }
        UpdateButtons();
    }

    private void StopSpeaking()
    {
        if (_speechVoice is null)
            return;
        dynamic voice = _speechVoice;
        voice.Speak("", 1 | 2 | 16);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => CancelOperation();

    private void CancelOperation()
    {
        if (_operation is null)
            return;

        _operation.Cancel();
        Status.Text = "Cancelando operação…";
        UpdateButtons();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_operation is null && !_finalizing)
            return;

        e.Cancel = true;
        _closeRequested = true;
        CancelOperation();
    }

    protected override void OnClosed(EventArgs e)
    {
        _recorder.Dispose();
        _whisper?.Dispose();
        if (_speechVoice is not null)
        {
            try { StopSpeaking(); }
            catch (COMException) { }
            finally { Marshal.ReleaseComObject(_speechVoice); }
        }
        base.OnClosed(e);
    }

    private void FinishDeferredClose()
    {
        if (_closeRequested)
            Close();
    }

    private sealed class TempWav : IDisposable
    {
        private readonly string? _temporaryPath;
        public string Path { get; }

        public TempWav(string source, CancellationToken cancellationToken)
        {
            using var reader = new WaveFileReader(source);
            var format = reader.WaveFormat;
            Path = source;
            if (format.Encoding == WaveFormatEncoding.Pcm && format.SampleRate == 16000 &&
                format.BitsPerSample == 16 && format.Channels == 1)
                return;

            _temporaryPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"maestrini-{Guid.NewGuid():N}.wav");
            Path = _temporaryPath;
            try
            {
                using var resampler = new MediaFoundationResampler(reader, new WaveFormat(16000, 16, 1));
                using var writer = new WaveFileWriter(Path, resampler.WaveFormat);
                var buffer = new byte[32768];
                int bytesRead;
                while ((bytesRead = resampler.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    writer.Write(buffer, 0, bytesRead);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (_temporaryPath is not null)
                File.Delete(_temporaryPath);
        }
    }
}
