using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private string? _rhythmCheckpoint = Environment.GetEnvironmentVariable("MAESTRINI_BEAT_THIS_CHECKPOINT");
    internal RhythmAnalysis? ScoreRhythm { get; private set; }
    private object _rhythmAudioRevision = new();

    private void RhythmCheckpoint_Click(object sender, RoutedEventArgs e)
    {
        if (IsIdle) SelectRhythmCheckpoint();
    }

    private bool SelectRhythmCheckpoint()
    {
        var dialog = new OpenFileDialog { Filter = "Checkpoint Beat This! (*.ckpt)|*.ckpt", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return false;
        _rhythmCheckpoint = dialog.FileName;
        ShowRhythmCheckpoint();
        return true;
    }

    private void ShowRhythmCheckpoint() =>
        RhythmCheckpointText.Text = _rhythmCheckpoint is null
            ? "Escolha um checkpoint local do Beat This!."
            : $"Checkpoint: {Path.GetFileName(_rhythmCheckpoint)}";

    private async void RhythmAnalyze_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || _audioPath is null) return;
        if (string.IsNullOrWhiteSpace(_rhythmCheckpoint) && !SelectRhythmCheckpoint()) return;

        var source = RhythmSourceBox.SelectedIndex == 1 ? BeatSource.Hpss : BeatSource.Direct;
        await AnalyzeRhythmAsync(_rhythmCheckpoint!, source, AnalyzeLocalRhythmAsync);
    }

    private static async Task<(RhythmAnalysis Analysis, bool Cached)> AnalyzeLocalRhythmAsync(
        string path, string checkpoint, BeatSource source, CancellationToken token)
    {
        var store = new StageArtifactStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaestriniDev", "MusicTutor", "RhythmArtifacts"));
        var canonical = await new CanonicalAudioNormalizer(store).NormalizeAsync(path, token).ConfigureAwait(false);
        var tracker = new BeatTrackingService(store, new BeatThisWorker());
        var (beats, cacheHit) = await tracker.TrackAsync(canonical, checkpoint, source, token).ConfigureAwait(false);
        return (RhythmAnalyzer.Analyze(beats), cacheHit);
    }

    internal async Task AnalyzeRhythmAsync(string checkpoint, BeatSource source,
        Func<string, string, BeatSource, CancellationToken, Task<(RhythmAnalysis Analysis, bool Cached)>> analyze)
    {
        if (!IsIdle || _audioPath is not { } path) return;

        var revision = _rhythmAudioRevision;
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        ScoreRhythm = null;
        RhythmResultsBox.Clear();
        RhythmSummaryText.Text = "Analisando ritmo…";
        StatusText.Text = "Analisando ritmo com Beat This! em CPU…";

        RhythmAnalysis? analysis = null;
        var cached = false;
        Exception? failure = null;
        try
        {
            (analysis, cached) = await analyze(path, checkpoint, source, cancellation.Token).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            failure = error;
        }

        // The worker may finish without a WPF synchronization context.
        await Dispatcher.InvokeAsync(() =>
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

                RenderRhythm(analysis);
                ScoreRhythm = analysis;
                var input = source == BeatSource.Hpss ? "HPSS" : "áudio direto";
                RhythmSummaryText.Text = $"{analysis.Beats.Length} batida(s) · {input}"
                    + (cached ? " · batidas reaproveitadas do cache" : "");
                StatusText.Text = "Análise rítmica concluída.";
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
        });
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
        ScoreBpmBox.Clear();
        ScoreMeterBox.Clear();
        RhythmSummaryText.Text = "Aguardando análise rítmica.";
        RhythmResultsBox.Clear();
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
