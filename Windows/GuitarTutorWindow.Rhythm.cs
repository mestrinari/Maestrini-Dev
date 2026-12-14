using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using MaestriniDev.Services.Media;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private static readonly string RhythmDataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "MusicTutor");

    private readonly BeatCheckpointSettings _checkpointSettings = new(RhythmDataDirectory);
    private string? _rhythmCheckpoint;
    internal RhythmAnalysis? ScoreRhythm { get; private set; }
    private bool HasExportableBeats => _audioPath is not null && ScoreRhythm is { Beats.Length: > 0 };
    private object _rhythmAudioRevision = new();

    private void RhythmCheckpoint_Click(object sender, RoutedEventArgs e)
    {
        if (IsIdle) SelectRhythmCheckpoint();
    }

    private bool SelectRhythmCheckpoint()
    {
        var dialog = new OpenFileDialog { Filter = "Checkpoint Beat This! (*.ckpt)|*.ckpt", CheckFileExists = true };
        var directory = Path.GetDirectoryName(BeatCheckpointSettings.IsAvailable(_rhythmCheckpoint)
            ? _rhythmCheckpoint : _checkpointSettings.DefaultPath);
        if (Directory.Exists(directory)) dialog.InitialDirectory = directory;
        if (dialog.ShowDialog(this) != true) return false;

        if (!BeatCheckpointSettings.IsAvailable(dialog.FileName))
        {
            StatusText.Text = "Selecione um checkpoint .ckpt em uma unidade Windows, como C: ou D:.";
            return false;
        }

        _rhythmCheckpoint = dialog.FileName;
        RhythmCheckpointCheckText.Text = string.Empty;
        try
        {
            _checkpointSettings.Save(dialog.FileName);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Checkpoint selecionado para esta sessão. Falha ao salvar: {error.Message}";
        }
        ShowRhythmCheckpoint();
        return true;
    }

    private void InitializeRhythmCheckpoint()
    {
        _rhythmCheckpoint = _checkpointSettings.Resolve(
            Environment.GetEnvironmentVariable(BeatCheckpointSettings.EnvironmentVariable));
        ShowRhythmCheckpoint();
    }

    private void ShowRhythmCheckpoint()
    {
        var checkpoint = _rhythmCheckpoint;
        RhythmCheckpointText.Text = checkpoint is null
            ? "Nenhum checkpoint local. Escolha final0.ckpt para analisar o ritmo."
            : BeatCheckpointSettings.IsAvailable(checkpoint)
                ? $"Checkpoint: {checkpoint}"
                : $"Checkpoint indisponível: {checkpoint}. Escolha um arquivo .ckpt válido.";
    }

    private async void RhythmAnalyze_Click(object sender, RoutedEventArgs e) =>
        await AnalyzeSelectedAudioRhythmAsync();

    private Task AnalyzeSelectedAudioRhythmAsync()
    {
        if (!IsIdle || _audioPath is null) return Task.CompletedTask;
        if (!EnsureRhythmCheckpoint()) return Task.CompletedTask;

        MusicAiParameterProfile profile;
        try { profile = ReadCurrentAiProfile(AudioSettingsArea.Rhythm); }
        catch (FormatException error) { StatusText.Text = error.Message; return Task.CompletedTask; }

        return AnalyzeRhythmAsync(_rhythmCheckpoint!, SelectedBeatSource(),
            (p, cp, bs, tok) => AnalyzeLocalRhythmAsync(p, cp, bs, profile.ToRhythmParameters(), tok), profile);
    }

    private bool EnsureRhythmCheckpoint()
    {
        if (BeatCheckpointSettings.IsAvailable(_rhythmCheckpoint)) return true;

        ShowRhythmCheckpoint();
        return SelectRhythmCheckpoint();
    }

    private BeatSource SelectedBeatSource() => RhythmSourceBox.SelectedIndex == 1 ? BeatSource.Hpss : BeatSource.Direct;

    private async void RhythmCheckCheckpoint_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle) return;
        if (!BeatCheckpointSettings.IsAvailable(_rhythmCheckpoint))
        {
            ShowRhythmCheckpoint();
            if (!SelectRhythmCheckpoint()) return;
        }

        await VerifyCheckpointAsync(_rhythmCheckpoint!, new BeatThisWorker().CheckCheckpointAsync);
    }

    internal Task VerifyCheckpointAsync(string checkpoint, Func<string, CancellationToken, Task<BeatCheckpointReport>> verify) =>
        RunInspectionAsync(token => verify(checkpoint, token), () => true,
            "Carregando checkpoint do Beat This! em CPU…", "Verificação do checkpoint",
            text => RhythmCheckpointCheckText.Text = text,
            report => $"Checkpoint carregado em CPU · Beat This! {report.BeatThisVersion} · PyTorch {report.TorchVersion}");

    private async void RhythmEnvironment_Click(object sender, RoutedEventArgs e)
    {
        var source = RhythmSourceBox.SelectedIndex == 1 ? BeatSource.Hpss : BeatSource.Direct;
        await CheckRhythmEnvironmentAsync(token => MusicEnvironmentCheck.RunAsync(source, token));
    }

    internal Task CheckRhythmEnvironmentAsync(Func<CancellationToken, Task<MusicEnvironmentCheck.Result[]>> check) =>
        RunInspectionAsync(check, () => true, "Verificando ambiente de ritmo…", "Verificação do ambiente",
            text => RhythmEnvironmentText.Text = text,
            results => string.Join(Environment.NewLine,
                results.Select(result => result.Failure is null
                    ? $"{result.Name} — disponível"
                    : $"{result.Name} — {result.Failure}")));

    private static StageArtifactStore CreateRhythmStore() => new(Path.Combine(RhythmDataDirectory, "RhythmArtifacts"));

    private static Task<(RhythmAnalysis Analysis, bool Cached, string? Warning)> AnalyzeLocalRhythmAsync(
        string path, string checkpoint, BeatSource source, CancellationToken token) =>
        AnalyzeLocalRhythmAsync(path, checkpoint, source, null, token);

    private static Task<(RhythmAnalysis Analysis, bool Cached, string? Warning)> AnalyzeLocalRhythmAsync(
        string path, string checkpoint, BeatSource source, RhythmPipelineParameters? parameters, CancellationToken token) =>
        new RhythmPipeline(CreateRhythmStore()).AnalyzeAsync(path, checkpoint, source, parameters, token);

    private async void RhythmPickAudio_Click(object sender, RoutedEventArgs e) => await PickRhythmAudioAsync();

    internal async Task PickRhythmAudioAsync(
        string? preselectedPath = null,
        Func<MediaConversionRequest, CancellationToken, Task<string>>? convertToWav = null)
    {
        if (!IsIdle) return;

        var selectedPath = preselectedPath;
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            var dialog = new OpenFileDialog
            {
                Title = "Escolher áudio ou vídeo para análise de ritmo",
                Filter = FfmpegMediaConverterService.InputDialogFilter
            };
            if (dialog.ShowDialog(this) != true)
                return;

            selectedPath = dialog.FileName;
        }

        if (selectedPath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            await SelectKnownAudioAsync(selectedPath);
            if (!_closeRequested)
                StatusText.Text = "Áudio carregado. Clique em Analisar ritmo.";
            return;
        }

        StopSpeaking();
        StopAudioPlayback();
        var revision = _rhythmAudioRevision;
        string? convertedPath = null;
        var cancelled = false;
        string? failureMessage = null;

        using (var cancellation = new CancellationTokenSource())
        {
            _operation = cancellation;
            UpdateButtons();
            var fileName = Path.GetFileName(selectedPath);
            StatusText.Text = RhythmSummaryText.Text = $"Convertendo {fileName} para WAV via FFmpeg…";

            var rawStem = Path.GetFileNameWithoutExtension(selectedPath);
            var invalidChars = Path.GetInvalidFileNameChars();
            var cleanStem = string.Concat(rawStem.Select(c => invalidChars.Contains(c) ? '_' : c));
            if (string.IsNullOrWhiteSpace(cleanStem))
                cleanStem = "audio";
            var outputPath = RecordingDataPath($"{cleanStem}-ritmo-{Guid.NewGuid():N}.wav");
            var request = new MediaConversionRequest(
                selectedPath,
                outputPath,
                "wav",
                ExtractAudioOnly: true,
                SampleRateHz: 44100,
                Channels: null,
                Quality: MediaQualityPreset.Max);

            try
            {
                var converter = convertToWav ?? FfmpegMediaConverterService.ConvertAsync;
                convertedPath = await converter(request, cancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            catch (Exception error)
            {
                failureMessage = error.Message;
            }
        }

        await Dispatcher.InvokeAsync(async () =>
        {
            _operation = null;
            if (!ReferenceEquals(revision, _rhythmAudioRevision))
            {
                UpdateButtons();
                FinishDeferredClose();
                return;
            }

            if (cancelled)
            {
                RhythmSummaryText.Text = StatusText.Text = "Conversão de áudio cancelada.";
            }
            else if (failureMessage is not null || string.IsNullOrWhiteSpace(convertedPath))
            {
                ShowRhythmFailure($"não foi possível converter o áudio: {failureMessage ?? "arquivo de saída ausente."}");
            }

            UpdateButtons();
            FinishDeferredClose();

            if (!cancelled && failureMessage is null && !string.IsNullOrWhiteSpace(convertedPath)
                && !_closeRequested && ReferenceEquals(revision, _rhythmAudioRevision))
            {
                await SelectKnownAudioAsync(convertedPath);
                if (!_closeRequested)
                {
                    RhythmAudioText.Text = $"Áudio para análise: {Path.GetFileName(selectedPath)} (WAV convertido)";
                    StatusText.Text = "Áudio convertido e pronto. Clique em Analisar ritmo.";
                }
            }
        }).Task.Unwrap();
    }

    internal async Task AnalyzeRhythmAsync(string checkpoint, BeatSource source,
        Func<string, string, BeatSource, CancellationToken, Task<(RhythmAnalysis Analysis, bool Cached, string? Warning)>> analyze,
        MusicAiParameterProfile? profile = null)
    {
        if (!IsIdle || _audioPath is not { } path) return;

        if (_audioPreview == AudioPreview.BeatGuide) StopAudioPlayback();
        var revision = _rhythmAudioRevision;
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        ScoreRhythm = null;
        BeatGuideStatus.Text = string.Empty;
        PracticePresetStatus.Text = string.Empty;
        ResetBeatPreviewRange();
        RhythmResultsBox.Clear();
        RhythmSummaryText.Text = "Analisando ritmo…";
        StatusText.Text = "Analisando ritmo com Beat This! em CPU…";

        RhythmAnalysis? analysis = null;
        var cached = false;
        string? warning = null;
        Exception? failure = null;
        try
        {
            (analysis, cached, warning) = await analyze(path, checkpoint, source, cancellation.Token).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            failure = error;
        }

        // The worker may finish without a WPF synchronization context.
        await Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                if (!ReferenceEquals(revision, _rhythmAudioRevision)) return;
                if (cancellation.IsCancellationRequested)
                {
                    RhythmSummaryText.Text = StatusText.Text = "Análise rítmica cancelada.";
                    return;
                }

                if (failure is not null || analysis is null)
                {
                    ShowRhythmFailure(failure?.Message ?? "Resultado da análise rítmica ausente.");
                    return;
                }

                PublishRhythm(analysis, source, cached, warning);
                var indexWarning = File.Exists(path)
                    ? await RecordAudioRunInKnowledgeAsync(path, AnalysisRunKind.Rhythm,
                        profile ?? MusicAiParameterProfile.Default, null, null, analysis, null, null, null, cancellation.Token)
                    : "";
                if (ReferenceEquals(revision, _rhythmAudioRevision))
                    StatusText.Text = "Análise rítmica concluída." + indexWarning;
            }
            catch (OperationCanceledException)
            {
                StatusText.Text = "Indexação da análise rítmica cancelada.";
            }
            catch (Exception error)
            {
                ShowRhythmFailure(error.Message);
            }
            finally
            {
                _operation = null;
                UpdateButtons();
                FinishDeferredClose();
            }
        }).Task.Unwrap();
    }

    private void PublishRhythm(RhythmAnalysis analysis, BeatSource source, bool cached, string? warning)
    {
        RenderRhythm(analysis);
        ScoreRhythm = analysis;
        _reportBeatSource = source;
        BeatPreviewStart.Maximum = Math.Max(0, analysis.DurationSeconds - 0.01);
        BeatPreviewEnd.Maximum = analysis.DurationSeconds;
        BeatPreviewEnd.Value = analysis.DurationSeconds;
        var input = source == BeatSource.Hpss ? "HPSS" : "áudio direto";
        RhythmSummaryText.Text = $"{analysis.Beats.Length} batida(s) · {input}"
            + (cached ? " · batidas reaproveitadas do cache" : "")
            + (warning is null ? "" : Environment.NewLine + warning);
    }

    private void ShowRhythmFailure(string message)
    {
        RhythmResultsBox.Clear();
        RhythmSummaryText.Text = StatusText.Text = $"Falha na análise rítmica: {message}";
    }

    private void ClearRhythm()
    {
        _rhythmAudioRevision = new object();
        ScoreRhythm = null;
        _reportStructure = null;
        _reportLoudness = null;
        AnalysisReportStatus.Text = string.Empty;
        BeatGuideStatus.Text = string.Empty;
        PracticePresetStatus.Text = string.Empty;
        PracticePresetNames.ItemsSource = null;
        PracticePresetNames.Text = PracticePresetStore.DefaultName;
        ResetBeatPreviewRange();
        LoudnessText.Text = string.Empty;
        ClearStructureSections();
        ScoreBpmBox.Clear();
        ScoreMeterBox.Clear();
        RhythmSummaryText.Text = "Aguardando análise rítmica.";
        RhythmResultsBox.Clear();
    }

    private async void PlayBeatGuide_Click(object sender, RoutedEventArgs e) => await PlayBeatGuideAsync();

    private async Task PlayBeatGuideAsync()
    {
        if (!IsIdle || !HasExportableBeats || _audioPath is not { } path || ScoreRhythm is not { } analysis)
            return;

        var repeat = BeatPreviewLoop.IsChecked == true;
        var start = BeatPreviewStart.Value;
        var end = repeat ? BeatPreviewEnd.Value : (double?)null;
        var percent = SelectedBeatPreviewSpeed();
        var label = repeat ? "trecho em repetição com cliques" : "áudio com guia de cliques";
        if (percent == 100)
        {
            StartAudioPlayback(path, label, beats: analysis.Beats, beatStartSeconds: start, beatEndSeconds: end);
            return;
        }

        StopAudioPlayback();
        var revision = _rhythmAudioRevision;
        StageArtifact? prepared = null;
        await RunInspectionAsync(token => new PracticeTempoAudio(CreateRhythmStore()).PrepareAsync(path, percent, token),
            () => ReferenceEquals(revision, _rhythmAudioRevision), "Preparando áudio em velocidade de estudo…",
            "Preparação da prévia", text => BeatGuideStatus.Text = text, audio =>
            {
                prepared = audio;
                return audio.CacheHit ? $"Prévia a {percent}% · cache" : $"Prévia a {percent}%";
            }).ConfigureAwait(false);

        await Dispatcher.InvokeAsync(() =>
        {
            if (prepared is null || !IsIdle || !ReferenceEquals(revision, _rhythmAudioRevision)
                || !ReferenceEquals(analysis, ScoreRhythm)) return;
            var rate = PracticeTempoAudio.Rate(percent);
            StartAudioPlayback(prepared.Path, $"{label} a {percent}%",
                beats: PracticeTempoAudio.ToPreviewBeats(analysis.Beats, rate), preparedWave: true, beatPlaybackRate: rate,
                beatStartSeconds: PracticeTempoAudio.ToPreviewSeconds(start, rate),
                beatEndSeconds: end is double limit ? PracticeTempoAudio.ToPreviewSeconds(limit, rate) : null);
        });
    }

    private void ResetBeatPreviewRange()
    {
        BeatPreviewStart.Maximum = 0;
        BeatPreviewEnd.Maximum = 0;
        BeatPreviewLoop.IsChecked = false;
    }

    private void BeatPreviewLoop_Changed(object sender, RoutedEventArgs e)
    {
        if (BeatPreviewEnd is not null)
            BeatPreviewEnd.IsEnabled = BeatPreviewStart.IsEnabled && BeatPreviewLoop.IsChecked == true;
    }

    private void BeatPreviewClickVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        if (_beatOverlay is { } overlay)
            overlay.ClickVolume = (float)(args.NewValue / 100);
    }

    private void StopBeatGuide_Click(object sender, RoutedEventArgs e)
    {
        if (_audioPreview != AudioPreview.BeatGuide) return;
        StopAudioPlayback();
        if (_operation is null) StatusText.Text = "Prévia com cliques interrompida.";
        UpdateButtons();
    }

    private async void ExportBeatGuide_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || !HasExportableBeats || _audioPath is not { } source || ScoreRhythm is not { } analysis)
            return;

        var dialog = new SaveFileDialog
        {
            Filter = "Guia de cliques WAV (*.wav)|*.wav",
            DefaultExt = ".wav",
            FileName = Path.GetFileNameWithoutExtension(source) + "-cliques.wav",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true) return;

        var destination = dialog.FileName;
        var revision = _rhythmAudioRevision;
        await RunInspectionAsync(token => Task.Run(() =>
        {
            BeatGuideWave.Export(destination, source, analysis, token);
            return destination;
        }, token), () => ReferenceEquals(revision, _rhythmAudioRevision),
            "Exportando guia de cliques…", "Exportação do guia de cliques",
            text => BeatGuideStatus.Text = text, path => $"Guia salvo em: {path}", preserveCompletedResult: true);
    }

    internal RhythmAnalysis? GetExportRhythm(TranscriptionResult transcription) =>
        ScoreTimingOverride.Parse(ScoreBpmBox.Text, ScoreMeterBox.Text).Apply(ScoreRhythm, transcription);

    private void RenderRhythm(RhythmAnalysis analysis)
    {
        var output = new StringBuilder();
        output.AppendLine("Andamento");
        if (analysis.Tempo.Length == 0) output.AppendLine("Batidas insuficientes para estimar o BPM.");
        foreach (var segment in analysis.Tempo)
        {
            var trend = segment.Trend switch
            {
                TempoTrend.Accelerando => "aceleração",
                TempoTrend.Ritardando => "desaceleração",
                TempoTrend.AbruptChange => "mudança abrupta",
                TempoTrend.Variable => "variável",
                _ => "estável"
            };
            var pulse = segment.PulseNumerator is int numerator
                ? $" · pulso {numerator}/{segment.PulseDenominator}"
                : " · unidade de pulso indeterminada";
            var bpm = segment.StartBpm == segment.EndBpm
                ? segment.StartBpm.ToString("F1", CultureInfo.CurrentCulture)
                : $"{segment.StartBpm:F1} → {segment.EndBpm:F1}";
            output.AppendLine($"{segment.Start:F2}s–{segment.End:F2}s · {bpm} BPM · {trend}{pulse}");
        }

        output.AppendLine().AppendLine("Compasso");
        foreach (var section in analysis.Meter)
        {
            var signature = section.Numerator is int numerator
                ? $"{numerator}/{section.Denominator} (estimado)"
                : "Indeterminado";
            output.AppendLine($"{section.Start:F2}s–{section.End:F2}s · {signature}");
        }
        RhythmResultsBox.Text = output.ToString().TrimEnd();
    }
}
