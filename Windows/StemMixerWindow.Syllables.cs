using System.Windows;
using MaestriniDev.Services.MusicTutor;
namespace MaestriniDev.Windows;
public partial class StemMixerWindow
{
    private async void KaraokeSyllables_Click(object sender,RoutedEventArgs e)
    {
        if(_vocalsTrackIndex<0||_karaokeDoc is null){KaraokeStatusText.Text="Carregue a voz e a letra sincronizada antes de reconhecer sílabas.";return;}
        if(!CanChangeAnalysis||_karaokeTask is {IsCompleted:false})return;
        var original=_karaokeDoc;var generation=_packageLoadGeneration;var path=_rows[_vocalsTrackIndex].Track.Path;
        var cts=CancelAndReplaceKaraokeCts();SetKaraokeBusy(true,"Reconhecendo tempos das sílabas com wav2vec2 CTC…");
        try
        {
            var task=WslLyricsService.AlignSyllablesAsync(path,original,KaraokeLanguageBox.SelectedValue as string??"auto",cts.Token);_karaokeTask=task;
            var result=await task;if(cts.IsCancellationRequested||_closed||generation!=_packageLoadGeneration)return;
            if(!ReferenceEquals(original,_karaokeDoc))throw new InvalidOperationException("A letra mudou durante o alinhamento. Reconheça novamente as sílabas.");
            ApplySyllableDocument(original,result);
        }
        catch(OperationCanceledException){if(!_closed)KaraokeStatusText.Text="Alinhamento de sílabas cancelado.";}
        catch(Exception error){if(!_closed)KaraokeStatusText.Text="Falha nas sílabas: "+error.Message;}
        finally{if(!_closed)SetKaraokeBusy(false);}
    }
    private void ApplySyllableDocument(KaraokeLyricsDocument original,KaraokeLyricsDocument result)
    {
        result=KaraokeSyllableAlignment.PrepareAugmentation(original,result);
        var before=CaptureMusicEdit();var oldRevision=MusicEventReview.LyricsRevision(original);var oldLegacy=MusicEventReview.LegacyLyricsRevision(original);var revision=MusicEventReview.LyricsRevision(result);
        // Commit current editor drafts before enriching metadata; never overwrite their manual pitches/times.
        foreach(var (id,editor) in _eventEditors)_eventReview.Drafts[id]=editor.GetDraft();
        _eventReview.OriginalLyrics??=original;_eventReview.LyricsAnalyses.Add(result);
        void Migrate(TrackEventReview review)
        {
            if(review.SourceLyricsRevision==oldRevision||review.SourceLyricsRevision==oldLegacy)review.SourceLyricsRevision=revision;
            foreach(var item in review.Events)if(item.LyricsRevision==oldRevision||item.LyricsRevision==oldLegacy)item.LyricsRevision=revision;
        }
        foreach(var review in _eventReview.Tracks.Values.Concat(_eventReview.Drafts.Values))Migrate(review);
        ApplyKaraokeDocument(result,$"{result.Lines.Sum(l=>l.Words.Sum(w=>w.Syllables?.Count??0))} sílabas alinhadas. Sugestões disponíveis na revisão da voz; palavras e correções preservadas.", preserveDraft: true);
        foreach(var editor in _eventEditors.Values)editor.UpdateSyllableContext(oldRevision,result);
        RefreshEventOverlays();RecordMusicEdit(before);
    }
}
