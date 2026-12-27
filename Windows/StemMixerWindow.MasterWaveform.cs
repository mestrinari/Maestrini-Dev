using System.IO;
using System.Windows;
using MaestriniDev.Services.MusicTutor;
namespace MaestriniDev.Windows;
public partial class StemMixerWindow
{
    private InstrumentWaveformView? _masterWaveView;
    private async void MasterWaveform_Click(object sender, RoutedEventArgs e)
    {
        if (_mixdownCancellation is not null || _mixer.TotalFrames == 0 || _chordCancellation is not null) return;
        await (_mixdownTask = BuildMasterWaveformAsync());
    }
    private async Task BuildMasterWaveformAsync()
    {
        using var cancellation = new CancellationTokenSource(); _mixdownCancellation = cancellation;
        var path = Path.Combine(Path.GetTempPath(), "panda-master-" + Guid.NewGuid().ToString("N") + ".wav");
        var handedToView = false;
        try
        {
            UpdateMixdownButtons();
            var snapshot = CapturePackageSession();
            await Task.Run(() => StemMixdown.Export(snapshot, path, cancellation.Token), cancellation.Token);
            if (_closed || _closing) return;
            var view = new InstrumentWaveformView { AudioPath = path };
            view.Seek += SeekToKaraokePosition;
            ConfigureWaveSnap(MasterReviewId,view,"timeline");
            view.EditEvent += id => OpenEventReview(MasterReviewId, EnsureEventReview(MasterReviewId).Events.FirstOrDefault(e => e.Id == id)?.Start, id);
            view.Ready += () => { try { File.Delete(path); } catch (IOException) { } };
            if (_viewLayout.Waves.TryGetValue("master", out var saved)) view.RestoreView(saved);
            SynchronizeWaveDisplay(MasterReviewId, view);
            view.WordVisibilityChanged += words => WaveWordVisibilityChanged(MasterReviewId, view, words);
            view.DeleteEvent += id => { OpenEventReview(MasterReviewId, null, id); if (_eventEditors.TryGetValue(MasterReviewId, out var editor)) editor.DeleteSelectedEvents(); };
            view.EventVisibilityChanged += (notes, chords, beats) => WaveEventVisibilityChanged(MasterReviewId, view, notes, chords, beats);
            view.ViewChanged += () => { _viewLayout.Waves["master"] = view.CaptureView(); MarkPackageChanged(); };
            _masterWaveView = view; MasterWaveformHost.Content = view; handedToView = true;
            RefreshEventOverlays();
            StatusText.Text = "Prévia da master atualizada. Atualize novamente após mudar a mixagem.";
        }
        catch (OperationCanceledException) { StatusText.Text = "Prévia cancelada."; }
        catch (Exception error) { StatusText.Text = error.Message; }
        finally
        {
            _mixdownCancellation = null; UpdateMixdownButtons();
            if (!handedToView) { try { File.Delete(path); } catch (IOException) { } }
        }
    }
}
