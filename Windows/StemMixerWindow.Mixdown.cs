using System.IO;
using System.Windows;
using MaestriniDev.Services.MusicTutor;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private StemLoopFrames? _activeLoop;
    private CancellationTokenSource? _mixdownCancellation;
    private Task? _mixdownTask;

    private StemExportSettings SelectedExportSettings => new(
        Equals(MixdownRangeBox.SelectedValue, "loop"),
        MixdownEncodingBox.SelectedValue switch
        {
            "16" => StemMixdown.Encoding.Pcm16,
            "24" => StemMixdown.Encoding.Pcm24,
            _ => StemMixdown.Encoding.Float32
        },
        MixdownNormalizeBox.SelectedValue switch { "-1" => -1, "-3" => -3, "-6" => -6, _ => null });

    private StemLoopRegion? ReadLoop(bool exportRange = false, double? startOverride = null, double? endOverride = null)
    {
        if (!exportRange && LoopEnabledBox.IsChecked != true) return null;
        var start = startOverride.GetValueOrDefault();
        if (!startOverride.HasValue && !TrySeconds(LoopStartBox.Text, out start))
            throw new ArgumentException("Informe o início do loop em segundos.");
        var end = endOverride ?? PositionSlider.Maximum;
        if (!endOverride.HasValue && !string.IsNullOrWhiteSpace(LoopEndBox.Text) && !TrySeconds(LoopEndBox.Text, out end))
            throw new ArgumentException("Informe o fim do loop em segundos.");
        return new StemLoopRegion(start, end);
    }

    private void UpdateMixdownButtons()
    {
        var idle = CanEditTiming && _mixdownCancellation is null;
        LoopOptions.IsEnabled = MixdownRangeBox.IsEnabled = MixdownEncodingBox.IsEnabled = MixdownNormalizeBox.IsEnabled = idle;
        ExportMixButton.IsEnabled = MeasureMixButton.IsEnabled = idle && _mixer.TotalFrames > 0;
        KaraokeExportAudioButton.IsEnabled = KaraokeCombineAudioButton.IsEnabled = idle && _mixer.TotalFrames > 0;
        CancelMixdownButton.Visibility = _mixdownCancellation is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateChordAnalysisButton();
    }

    private async void ExportMix_Click(object sender, RoutedEventArgs e)
    {
        if (!CanEditTiming || _mixdownCancellation is not null) return;
        var dialog = new SaveFileDialog { Filter = "Mixagem WAV (*.wav)|*.wav", DefaultExt = ".wav", FileName = "mixagem.wav" };
        if (dialog.ShowDialog(DialogOwner) == true)
            await (_mixdownTask = ProcessMixdownAsync(dialog.FileName));
    }

    private async void MeasureMix_Click(object sender, RoutedEventArgs e) =>
        await (_mixdownTask = ProcessMixdownAsync(null));

    private void CancelMixdown_Click(object sender, RoutedEventArgs e) => _mixdownCancellation?.Cancel();

    private async Task ProcessMixdownAsync(string? destination)
    {
        if (!CanEditTiming || _mixdownCancellation is not null) return;
        var settings = SelectedExportSettings;
        StemLoopRegion? region = null;
        try
        {
            if (settings.ExportLoop)
            {
                region = ReadLoop(exportRange: true);
                region?.Resolve(_mixer);
            }
        }
        catch (ArgumentException error)
        {
            MixdownText.Visibility = Visibility.Visible;
            MixdownText.Text = error.Message;
            return;
        }

        CancelWaveformLoad();
        using var cancellation = new CancellationTokenSource();
        _mixdownCancellation = cancellation;
        UpdateTimingButtons();
        UpdateMixdownButtons();
        PlayButton.IsEnabled = false;
        var session = _mixer.CaptureSession(0, OutputMode.SelectedIndex == 0,
            SelectedBufferMs, DeviceLatencyMode.SelectedValue as string ?? "default");
        MixdownText.Visibility = Visibility.Visible;
        var action = destination is null ? "Medindo pico" : "Exportando WAV";
        var scope = region is null ? "Mixagem inteira" : "Trecho do loop";
        MixdownText.Text = $"{action} · {scope} · 0%";
        var progress = new Progress<int>(percent =>
        {
            if (ReferenceEquals(_mixdownCancellation, cancellation)) MixdownText.Text = $"{action} · {scope} · {percent}%";
        });

        try
        {
            var token = cancellation.Token;
            var result = await Task.Run(() => destination is null
                ? StemMixdown.Measure(session, token, progress, region, settings.NormalizeDb)
                : StemMixdown.Export(session, destination, token, progress, settings.Encoding, region, settings.NormalizeDb), token);
            if (!ReferenceEquals(_mixdownCancellation, cancellation)) return;
            var message = destination is null ? "Medição concluída." : "WAV exportado.";
            var peak = PeakText(result.Peak);
            var detail = result.NormalizedPeak is double normalized
                ? $" · Pico após ganho {PeakText(normalized)} · Ganho {result.GainDb:+0.0;-0.0;0.0} dB"
                : result.Peak > 1 ? " · Saturação. Reduza o master e meça novamente." : "";
            MixdownText.Text = $"{message} {scope} · Duração {result.Duration:0.##} s · Pico original {peak}" + detail;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (ReferenceEquals(_mixdownCancellation, cancellation)) MixdownText.Text = "Processamento cancelado.";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or FormatException or NotSupportedException)
        {
            if (ReferenceEquals(_mixdownCancellation, cancellation)) MixdownText.Text = error.Message;
        }
        finally
        {
            if (ReferenceEquals(_mixdownCancellation, cancellation))
            {
                _mixdownCancellation = null;
                UpdateTimingButtons();
                UpdateMixdownButtons();
                PlayButton.IsEnabled = _mixer.TotalFrames > 0;
            }
        }
    }
    private static string PeakText(double peak) => peak > 0 ? $"{20 * Math.Log10(peak):+0.0;-0.0;0.0} dBFS" : "silêncio";
}
