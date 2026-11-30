using System.Windows;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private async void Loudness_Click(object sender, RoutedEventArgs e) =>
        await MeasureLoudnessAsync(MeasureLocalLoudnessAsync);

    private static async Task<(AudioLoudness Measurement, bool Cached)> MeasureLocalLoudnessAsync(
        string path, CancellationToken token)
    {
        var store = CreateRhythmStore();
        var audio = await new CanonicalAudioNormalizer(store).NormalizeAsync(path, token).ConfigureAwait(false);
        return await new LoudnessService(store).MeasureAsync(audio, token).ConfigureAwait(false);
    }

    internal async Task MeasureLoudnessAsync(Func<string, CancellationToken, Task<(AudioLoudness Measurement, bool Cached)>> measure)
    {
        if (!IsIdle || _audioPath is not { } path) return;

        var revision = _rhythmAudioRevision;
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        LoudnessText.Text = StatusText.Text = "Medindo loudness…";

        AudioLoudness? measurement = null;
        var cached = false;
        string? failure = null;
        try
        {
            (measurement, cached) = await measure(path, cancellation.Token).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            failure = error.Message;
        }

        await Dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (!ReferenceEquals(revision, _rhythmAudioRevision)) return;
                if (cancellation.IsCancellationRequested)
                {
                    LoudnessText.Text = StatusText.Text = "Medição cancelada.";
                    return;
                }
                if (measurement is null)
                {
                    LoudnessText.Text = "Loudness indisponível.";
                    StatusText.Text = $"Falha na medição: {failure ?? "resultado ausente"}.";
                    return;
                }

                var loudness = measurement.IntegratedLufs is double lufs ? $"{lufs:F1} LUFS" : "LUFS indeterminado";
                var peak = measurement.SamplePeakDbfs is double dbfs ? $"{dbfs:F1} dBFS (pico de amostra)" : "sem pico de amostra";
                LoudnessText.Text = $"{loudness} · {peak}" + (cached ? " · cache" : "");
                StatusText.Text = "Medição de loudness concluída.";
            }
            finally
            {
                _operation = null;
                UpdateButtons();
                FinishDeferredClose();
            }
        });
    }
}
