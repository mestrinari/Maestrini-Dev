using System.IO;
using System.Windows;
using MaestriniDev.Services.MusicTutor;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private async void KaraokeExportAudio_Click(object sender, RoutedEventArgs e) => await ChooseAudioExportAsync(false);
    private async void KaraokeCombineAudio_Click(object sender, RoutedEventArgs e) => await ChooseAudioExportAsync(true);

    private async Task ChooseAudioExportAsync(bool combine)
    {
        if (!CanEditTiming || _mixdownCancellation is not null)
        {
            KaraokeStatusText.Text = "Pare a reprodução e aguarde a exportação atual para exportar áudios.";
            return;
        }
        var options = new KaraokeAudioExportWindow(_rows.Select(r => r.Track.Name), combine) { Owner = DialogOwner };
        if (options.ShowDialog() != true) return;
        string destination;
        if (combine)
        {
            var save = new SaveFileDialog
            {
                Filter = options.Extension == ".mp3" ? "Áudio MP3 (*.mp3)|*.mp3" : "Áudio WAV (*.wav)|*.wav",
                DefaultExt = options.Extension, FileName = "faixas-combinadas" + options.Extension
            };
            if (save.ShowDialog(DialogOwner) != true) return;
            destination = save.FileName;
        }
        else
        {
            var folder = new OpenFolderDialog { Title = "Escolha onde criar a pasta com os áudios exportados" };
            if (folder.ShowDialog(DialogOwner) != true) return;
            destination = Path.Combine(folder.FolderName, $"Panda-audios-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}");
        }
        await (_mixdownTask = ExportKaraokeAudioAsync(options, destination, combine));
    }

    private async Task ExportKaraokeAudioAsync(KaraokeAudioExportWindow options, string destination, bool combine)
    {
        using var cancellation = new CancellationTokenSource();
        _mixdownCancellation = cancellation;
        CancelWaveformLoad();
        UpdateMixdownButtons();
        UpdateTimingButtons();
        PlayButton.IsEnabled = false;
        MixdownText.Visibility = Visibility.Visible;
        var completed = 0;
        try
        {
            var session = _mixer.CaptureSession(0, OutputMode.SelectedIndex == 0,
                SelectedBufferMs, DeviceLatencyMode.SelectedValue as string ?? "default");
            var groups = combine ? new[] { options.SelectedTracks } : options.SelectedTracks.Select(i => new[] { i }).ToArray();
            if (!combine) Directory.CreateDirectory(destination);
            foreach (var indices in groups)
            {
                var name = string.Join(" + ", indices.Select(i => session.Tracks[i].Name));
                var path = destination;
                if (!combine)
                {
                    var safeName = new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
                    if (safeName.Length > 80) safeName = safeName[..80];
                    path = Path.Combine(destination, $"{indices[0] + 1:D2}-{safeName}{options.Extension}");
                }
                var prefix = $"Exportando {completed + 1}/{groups.Length}: {name}";
                KaraokeStatusText.Text = prefix;
                MixdownText.Text = prefix;
                var progress = new Progress<int>(percent =>
                {
                    if (ReferenceEquals(_mixdownCancellation, cancellation))
                        MixdownText.Text = $"{prefix} · Renderizando {percent}%";
                });
                await KaraokeAudioExporter.ExportAsync(session, indices, path, options.ApplyLevels,
                    options.Normalize, cancellation.Token, progress);
                completed++;
            }
            KaraokeStatusText.Text = MixdownText.Text = $"Exportação concluída: {completed} arquivo(s). Destino: {destination}";
        }
        catch (OperationCanceledException)
        {
            KaraokeStatusText.Text = MixdownText.Text = $"Exportação cancelada. {completed} arquivo(s) concluído(s).";
        }
        catch (Exception error)
        {
            KaraokeStatusText.Text = MixdownText.Text = $"Falha na exportação ({completed} concluído(s)): {error.Message}";
        }
        finally
        {
            _mixdownCancellation = null;
            if (!_closed)
            {
                UpdateMixdownButtons();
                UpdateTimingButtons();
                PlayButton.IsEnabled = !_closing && _mixer.TotalFrames > 0;
            }
        }
    }
}
