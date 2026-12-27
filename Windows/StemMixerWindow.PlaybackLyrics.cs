using System.Windows;
using MaestriniDev.Services.MusicTutor;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private KaraokeLyricsDocument? _playbackLyrics;

    private async void AnalyzePlaybackLyrics_Click(object sender, RoutedEventArgs e)
    {
        if (_vocalsTrackIndex < 0)
        {
            KaraokeStatusText.Text = "Selecione a faixa de voz para sincronizar a letra do player.";
            return;
        }
        var path = _rows[_vocalsTrackIndex].Track.Path;
        var draft = KaraokeEditorBox.Text;
        var text = !string.IsNullOrWhiteSpace(draft) ? draft :
            _karaokeDoc is { } lyrics ? KaraokeSynchronizer.BuildEditableText(lyrics) : "";
        var language = KaraokeLanguageBox.SelectedValue as string ?? "auto";
        if (string.IsNullOrWhiteSpace(text))
        {
            KaraokeStatusText.Text = "Informe a letra em Editar / Realinhar ou importe um JSON silábico para o player.";
            return;
        }

        await RunPlaybackLyricsWorkAsync(token => WslLyricsService.AlignCustomLyricsAsync(path, text, language, allowDownload: true,
            new MusicWslConfiguration(), token, persistSidecar: false));
    }

    private async void ImportPlaybackLyrics_Click(object sender, RoutedEventArgs e)
    {
        if (!CanChangeAnalysis || _rows.Length == 0 || _karaokeTask is { IsCompleted: false }) return;
        var file = new OpenFileDialog { Filter = "Letra silábica Panda (*.json)|*.json", CheckFileExists = true };
        if (file.ShowDialog(DialogOwner) != true) return;
        var voice = _vocalsTrackIndex >= 0 ? _rows[_vocalsTrackIndex].Track.Path : null;
        await RunPlaybackLyricsWorkAsync(token => KaraokeSyllableAlignment.LoadForPlaybackAsync(file.FileName, voice, token));
    }

    private async Task RunPlaybackLyricsWorkAsync(Func<CancellationToken, Task<KaraokeLyricsDocument>> load)
    {
        if (!CanChangeAnalysis || _karaokeTask is { IsCompleted: false }) return;
        var generation = _packageLoadGeneration;
        var cancellation = CancelAndReplaceKaraokeCts();
        SetKaraokeBusy(true, "Preparando os tempos de áudio das sílabas para o player…");
        try
        {
            var task = load(cancellation.Token);
            _karaokeTask = task;
            var document = await task;
            if (_closed || cancellation.IsCancellationRequested || generation != _packageLoadGeneration) return;
            KaraokeSyllableAlignment.ValidateForPlayback(document);
            var before = CaptureMusicEdit();
            _playbackLyrics = document;
            RecordMusicEdit(before);
            MarkPackageChanged();
            var count = document.Lines.Sum(line => line.Words.Sum(word => word.Syllables?.Count ?? 0));
            KaraokeStatusText.Text = $"{count} sílaba(s) preparadas para o player. Salve o .panda para incluir o arquivo de animação.";
        }
        catch (OperationCanceledException)
        {
            if (!_closed) KaraokeStatusText.Text = "Sincronização do player cancelada.";
        }
        catch (Exception error)
        {
            if (!_closed) KaraokeStatusText.Text = $"Falha na letra do player: {error.Message}";
        }
        finally
        {
            if (!_closed && generation == _packageLoadGeneration)
            {
                SetKaraokeBusy(false);
                UpdatePackageCommands();
            }
        }
    }
}
