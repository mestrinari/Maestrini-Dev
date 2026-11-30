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
                _reportLoudness = measurement;
                var loudness = measurement.IntegratedLufs is double lufs ? $"{lufs:F1} LUFS" : "LUFS indeterminado";
                var peak = measurement.SamplePeakDbfs is double dbfs ? $"{dbfs:F1} dBFS (pico de amostra)" : "sem pico de amostra";
                return $"{loudness} · {peak}" + (cached ? " · cache" : "");
            });

    private Task RunAudioInspectionAsync<TResult>(
        Func<string, CancellationToken, Task<(TResult Result, bool Cached)>> inspect,
        string progress, string operation, Action<string> show, Func<TResult, bool, string> format)
        where TResult : class
    {
        if (_audioPath is not { } path) return Task.CompletedTask;

        var revision = _rhythmAudioRevision;
        return RunInspectionAsync(token => inspect(path, token), () => ReferenceEquals(revision, _rhythmAudioRevision),
            progress, operation, show, pair => format(pair.Result, pair.Cached));
    }

    private async Task RunInspectionAsync<TResult>(Func<CancellationToken, Task<TResult>> inspect,
        Func<bool> stillCurrent, string progress, string operation, Action<string> show, Func<TResult, string> format,
        bool preserveCompletedResult = false)
    {
        if (!IsIdle) return;

        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        StatusText.Text = progress;
        show(progress);

        TResult? result = default;
        string? failure = null;
        try
        {
            result = await inspect(cancellation.Token).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            failure = error.Message;
        }

        await Dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (!stillCurrent()) return;
                if (cancellation.IsCancellationRequested && (!preserveCompletedResult || failure is not null))
                {
                    StatusText.Text = $"{operation} cancelada.";
                    show(StatusText.Text);
                    return;
                }
                if (failure is not null || result is null)
                {
                    StatusText.Text = $"{operation} indisponível: {failure ?? "resultado ausente"}";
                    show(StatusText.Text);
                    return;
                }

                show(format(result));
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
