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

    internal Task MeasureLoudnessAsync(Func<string, CancellationToken, Task<(AudioLoudness Measurement, bool Cached)>> measure) =>
        RunAudioInspectionAsync(measure, "Medindo loudness…", "Medição", text => LoudnessText.Text = text,
            (measurement, cached) =>
            {
                var loudness = measurement.IntegratedLufs is double lufs ? $"{lufs:F1} LUFS" : "LUFS indeterminado";
                var peak = measurement.SamplePeakDbfs is double dbfs ? $"{dbfs:F1} dBFS (pico de amostra)" : "sem pico de amostra";
                return $"{loudness} · {peak}" + (cached ? " · cache" : "");
            });

    private async Task RunAudioInspectionAsync<TResult>(
        Func<string, CancellationToken, Task<(TResult Result, bool Cached)>> inspect,
        string progress, string operation, Action<string> show, Func<TResult, bool, string> format)
        where TResult : class
    {
        if (!IsIdle || _audioPath is not { } path) return;

        var revision = _rhythmAudioRevision;
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        StatusText.Text = progress;
        show(progress);

        TResult? result = null;
        var cached = false;
        string? failure = null;
        try
        {
            (result, cached) = await inspect(path, cancellation.Token).ConfigureAwait(false);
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
                    StatusText.Text = $"{operation} cancelada.";
                    show(StatusText.Text);
                    return;
                }
                if (result is null)
                {
                    StatusText.Text = $"{operation} indisponível: {failure ?? "resultado ausente"}";
                    show(StatusText.Text);
                    return;
                }

                show(format(result, cached));
                StatusText.Text = $"{operation} concluída.";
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
