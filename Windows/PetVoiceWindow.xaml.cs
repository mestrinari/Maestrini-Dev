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
    private const int SpeechFrameMilliseconds = 32;
    private static readonly WhisperModelOption BaseModel =
        WhisperTranscriptionService.SupportedModels.Single(model => model.FileName == "ggml-base.bin");

    private readonly AudioRecorderService _recorder = new();
    private WhisperTranscriptionService? _whisper;
    private CancellationTokenSource? _operation;
    private object? _speechVoice;
    private CancellationTokenSource? _speechSynthesis;
    private WaveOutEvent? _piperOutput;
    private WaveFileReader? _piperAudio;
    private readonly DispatcherTimer _speechTimer = new() { Interval = TimeSpan.FromMilliseconds(SpeechFrameMilliseconds) };
    private PetWindow? _speakingPet;
    private double[]? _speechLevels;
    private int _windowsSpeechFrame;
    private string? _audioPath;
    private string? _modelPath;
    private long _transcriptRevision;
    private bool _recording;
    private bool _finalizing;
    private bool _closeRequested;

    public PetVoiceWindow()
    {
        InitializeComponent();
        _speechTimer.Tick += UpdateSpeechAnimation;
        _modelPath = PetDataPath("Models", BaseModel.FileName);
        ModelLabel.Text = File.Exists(_modelPath)
            ? "Modelo: ggml-base.bin"
            : "Selecione um modelo Whisper GGML local (.bin).";
        AudioLabel.Text = "Grave pelo microfone ou abra um arquivo WAV.";
        VoiceRegion.ItemsSource = WslPiperVoice.Regions;
        VoiceRegion.SelectedIndex = 0;
        if (PiperModel.Items.Count > 0)
            VoiceEngine.SelectedIndex = 1;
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
        UpdateButtons();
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

        var idle = !_recording && !_finalizing && _operation is null;
        Microphones.IsEnabled = idle;
        RefreshButton.IsEnabled = idle;
        RecordButton.IsEnabled = idle && Microphones.SelectedIndex >= 0;
        StopButton.IsEnabled = _recording && !_finalizing;
        OpenButton.IsEnabled = idle;
        var useUbuntu = UseUbuntu.IsChecked == true;
        UseUbuntu.IsEnabled = idle;
        UbuntuModel.IsEnabled = idle && useUbuntu;
        ModelButton.IsEnabled = idle && !useUbuntu;
        TranscribeButton.IsEnabled = idle && _audioPath is not null && (useUbuntu || File.Exists(_modelPath));
        CancelButton.IsEnabled = _operation is { IsCancellationRequested: false };
        AskButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(Transcript.Text);
        SpeakButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(Reply.Text);
        ReadTranscriptButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(Transcript.Text);
        StopSpeakingButton.IsEnabled = _speechTimer.IsEnabled || _speechSynthesis is not null || _piperOutput is not null;
    }

    internal bool CanStartRecording => !_recording && !_finalizing && _operation is null && !_closeRequested;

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
        }
        catch (Exception ex)
        {
            Status.Text = $"Não foi possível iniciar a gravação. {ex.Message}";
        }

        UpdateButtons();
    }

    internal bool IsRecording => _recording;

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
        }

        if (_closeRequested)
            FinishDeferredClose();
        else if (selected && transcribe)
        {
            if (UseUbuntu.IsChecked != true && !File.Exists(_modelPath))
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

        _modelPath = dialog.FileName;
        ModelLabel.Text = $"Modelo: {Path.GetFileName(_modelPath)}";
        UpdateButtons();
    }

    private async void Transcribe_Click(object sender, RoutedEventArgs e) => await TranscribeAsync();

    private async Task TranscribeAsync()
    {
        if (_audioPath is not { } audioPath || _operation is not null || _recording || _finalizing)
            return;

        Transcript.Clear();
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
                Status.Text = $"Transcrevendo com faster-whisper {model} no Ubuntu…";
                transcript = await WslWhisperService.TranscribeAsync(audioPath, model, cancellation.Token);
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
        if (_recording || _finalizing || _operation is not null || _closeRequested)
            return;

        var text = Transcript.Text.Trim();
        if (text.Length == 0)
            return;

        var revision = _transcriptRevision;
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        Status.Text = "Consultando o Qwen…";
        try
        {
            var reply = await PetChatService.AskAsync(text, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (revision != _transcriptRevision)
            {
                Status.Text = "A transcrição mudou durante a consulta. Envie o texto atualizado.";
                return;
            }

            var result = reply.Action == "create_task"
                ? ConfirmAndCreateTask(PetTaskProposal.Create(reply, text, revision), cancellation.Token)
                : reply.Reply;
            cancellation.Token.ThrowIfCancellationRequested();
            Reply.Text = result;
            Status.Text = "Resposta recebida.";
            if (SpeakAutomatically.IsChecked == true)
                await SpeakTextAsync(Reply.Text);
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

    private string ConfirmAndCreateTask(PetTaskProposal proposal, CancellationToken cancellationToken)
    {
        var preview = proposal.Preview;
        Reply.Text = preview;
        var prompt = $"{preview}\n\nCriar e abrir esta tarefa com a transcrição consultada nas anotações?";
        if (MessageBox.Show(this, prompt, "Confirmar tarefa", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return "Criação da tarefa cancelada.";

        var document = proposal.Confirm(_transcriptRevision, cancellationToken);
        if (document is null)
            return "A transcrição mudou. Envie uma nova consulta para criar a tarefa.";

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

    private async void ReadTranscript_Click(object sender, RoutedEventArgs e) => await SpeakTextAsync(Transcript.Text);

    private void StopSpeaking_Click(object sender, RoutedEventArgs e)
    {
        try { StopSpeaking(); UpdateButtons(); }
        catch (COMException ex) { Status.Text = $"Não foi possível parar a voz. {ex.Message}"; }
    }

    private async Task SpeakTextAsync(string text)
    {
        try
        {
            StopSpeaking();
            if (VoiceEngine.SelectedIndex == 1)
            {
                if (VoiceRegion.SelectedItem is not string region || PiperModel.SelectedItem is not string model)
                    throw new InvalidOperationException("Selecione uma região com um modelo instalado.");
                await SpeakWithPiperAsync(text, region, model);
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
            Status.Text = $"Não foi possível falar a resposta. {ex.Message}";
        }
        finally { UpdateButtons(); }
    }

    private async Task SpeakWithPiperAsync(string text, string region, string model)
    {
        using var cancellation = new CancellationTokenSource();
        _speechSynthesis = cancellation;
        UpdateButtons();
        Status.Text = "Gerando a voz no Ubuntu…";
        MemoryStream? audio = null;
        try
        {
            audio = await WslPiperVoice.SynthesizeAsync(text, region, model, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            _piperAudio = new WaveFileReader(audio);
            audio = null;
            var levels = ReadSpeechLevels(_piperAudio);
            var output = new WaveOutEvent();
            _piperOutput = output;
            output.PlaybackStopped += (_, args) => Dispatcher.InvokeAsync(() =>
            {
                if (_piperOutput != output)
                    return;
                EndSpeechAnimation();
                ReleasePiperAudio();
                Status.Text = args.Exception is null ? "Leitura finalizada." : args.Exception.Message;
                UpdateButtons();
            });
            output.Init(_piperAudio);
            output.Play();
            BeginSpeechAnimation(levels);
            Status.Text = $"Falando com {model}.";
        }
        catch
        {
            if (_speechSynthesis == cancellation)
                ReleasePiperAudio();
            throw;
        }
        finally
        {
            audio?.Dispose();
            if (_speechSynthesis == cancellation)
                _speechSynthesis = null;
        }
    }

    private void StopSpeaking()
    {
        EndSpeechAnimation();
        _speechSynthesis?.Cancel();
        ReleasePiperAudio();
        if (_speechVoice is null)
            return;
        dynamic voice = _speechVoice;
        voice.Speak("", 1 | 2 | 16);
    }

    private static double[] ReadSpeechLevels(WaveFileReader wav)
    {
        var samples = wav.ToSampleProvider();
        var size = Math.Max(1, samples.WaveFormat.SampleRate * SpeechFrameMilliseconds / 1000)
            * samples.WaveFormat.Channels;
        var buffer = new float[size];
        var levels = new List<double>();
        int count;
        while ((count = samples.Read(buffer, 0, buffer.Length)) > 0)
        {
            double energy = 0;
            for (var index = 0; index < count; index++)
                energy += buffer[index] * buffer[index];
            var rms = Math.Sqrt(energy / count);
            levels.Add(Math.Clamp((rms - 0.015) * 5, 0, 1));
        }
        wav.Position = 0;
        return levels.ToArray();
    }

    private void BeginSpeechAnimation(double[]? levels = null)
    {
        _speakingPet = Application.Current.Windows.OfType<PetWindow>().FirstOrDefault();
        _speakingPet?.BeginSpeechAnimation();
        _speechLevels = levels;
        _windowsSpeechFrame = 0;
        _speechTimer.Start();
    }

    private void UpdateSpeechAnimation(object? sender, EventArgs e)
    {
        try
        {
            if (_piperOutput is { } output && _speechLevels is { } levels)
            {
                var milliseconds = output.GetPosition() * 1000.0 / output.OutputWaveFormat.AverageBytesPerSecond;
                var frame = (int)(milliseconds / SpeechFrameMilliseconds);
                _speakingPet?.SetSpeechLevel(frame >= 0 && frame < levels.Length ? levels[frame] : 0);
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
        _speechLevels = null;
    }

    private void ReleasePiperAudio()
    {
        var output = _piperOutput;
        _piperOutput = null;
        output?.Dispose();
        _piperAudio?.Dispose();
        _piperAudio = null;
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
        try { StopSpeaking(); }
        catch (COMException) { }
        finally
        {
            if (_speechVoice is not null)
                Marshal.ReleaseComObject(_speechVoice);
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
