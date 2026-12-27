using System.Text.Json;
using MaestriniDev.Services.MusicTutor;
namespace MaestriniDev.Windows;
public partial class StemMixerWindow
{
    private sealed record ScoreEdit(string Track,TrackEventReview Before,TrackEventReview After);
    private void ConfigureScoreEditing(ReviewedLeadSheetWindow window,int generation)
    {
        var undo=new List<ScoreEdit>();var redo=new List<ScoreEdit>();
        TrackEventReview Read(string id)=>_eventEditors.TryGetValue(id,out var editor)?editor.GetDraft():WithReviewWords(id,EnsureEventReview(id));
        void Guard(){if(_closed||generation!=_packageLoadGeneration||!CanChangeAnalysis||_karaokeTask is {IsCompleted:false})throw new InvalidOperationException("A sessão mudou ou está ocupada. Reabra a prévia após a análise.");}
        string Fingerprint(TrackEventReview review)
        {
            var copy=review.Clone();foreach(var ev in copy.Events)ev.LyricsRevision=null;
            return JsonSerializer.Serialize(copy.Events.OrderBy(e=>e.Id));
        }
        TrackEventReview Apply(TrackEventReview review)
        {
            var draft=review.Clone();var revision=MusicEventReview.LyricsRevision(_karaokeDoc);
            if(draft.WordsIncluded)draft.SourceLyricsRevision=revision;
            foreach(var ev in draft.Events.Where(e=>e.LyricsRevision is not null))ev.LyricsRevision=revision;
            draft.Edited=true;draft.UpdatedAt=DateTimeOffset.UtcNow;
            var approved=draft.Events.ToDictionary(e=>e.Id,e=>e.Clone());
            ValidateReviewDraft(draft);CommitEventReview(draft);
            var applied=_eventReview.Tracks[draft.TrackId];var nextRevision=MusicEventReview.LyricsRevision(_karaokeDoc);
            // The correction was explicitly made by the user: retain the reviewed bindings after a text change.
            foreach(var ev in applied.Events)
            {
                var original=approved.GetValueOrDefault(ev.Id);
                if(original is null)continue;
                ev.Reviewed=original.Reviewed;
                if(original.LyricsRevision is not null)ev.LyricsRevision=nextRevision;
            }
            _eventReview.Drafts.Remove(draft.TrackId);
            if(_eventEditors.TryGetValue(draft.TrackId,out var editor)){editor.AcceptApplied(applied);editor.UpdateLyricsContext(_karaokeDoc);}
            RefreshEventOverlays();MarkPackageChanged();_ = RefreshLeadSheetPreviewsAsync(window);return Read(draft.TrackId).Clone();
        }
        window.ConfigureBatchTimingEditing((settings,changes)=>
        {
            Guard();
            if(changes.Count==0)return;
            string Track(LeadTimingChange c)=>c.Original.Kind=="chord"?settings.ChordTrackId:settings.VoiceTrackId;
            var id=Track(changes[0]);if(changes.Any(c=>Track(c)!=id))throw new FormatException("Mova uma trilha por vez.");
            var source=CaptureLeadSheetSource(settings.VoiceTrackId,settings.ChordTrackId).Events.ToDictionary(e=>e.Id);
            var before=Read(id).Clone();var candidate=before.Clone();
            foreach(var change in changes)
            {
            var hit=change.Hit;var original=change.Original;var start=change.Start;var end=change.End;
            var latest=source.GetValueOrDefault(original.Id);
            if(latest is null||JsonSerializer.Serialize(latest)!=JsonSerializer.Serialize(original))throw new InvalidOperationException("O evento mudou. Atualize a prévia antes de arrastar.");
            if(!double.IsFinite(start)||!double.IsFinite(end)||start<0||end<=start||end>PositionSlider.Maximum+0.000001)throw new FormatException("O intervalo deve ficar dentro do áudio e ter duração positiva.");
            var item=candidate.Events.First(e=>e.Id==original.Id);
            double Clock(double time)
            {
                if(candidate.TimeBase=="timeline")return time;
                var index=id==MasterReviewId?_vocalsTrackIndex:Array.FindIndex(_rows,r=>r.Track.Id==id);
                return index<0?time:_mixer.GetTiming(index).ToSource(time)??throw new FormatException("O trecho precisa ficar dentro dos limites da trilha.");
            }
            var from=Clock(start);var until=Clock(end);
            if(hit.Kind=="lyric"&&item.Kind=="note")
            {
                if(string.IsNullOrWhiteSpace(item.LyricText))throw new FormatException("Vincule a letra antes de editar o tempo da sílaba.");
                foreach(var linked in candidate.Events.Where(e=>e.Kind=="note"&&e.LineIndex==item.LineIndex&&e.WordIndex==item.WordIndex&&e.LyricScope==item.LyricScope&&e.CharacterStart==item.CharacterStart&&e.CharacterLength==item.CharacterLength&&e.LyricText==item.LyricText))
                {linked.LyricStart=from;linked.LyricEnd=until;}
                if(item.LyricScope=="word"&&candidate.Events.FirstOrDefault(e=>e.Kind=="word"&&e.LineIndex==item.LineIndex&&e.WordIndex==item.WordIndex) is {} word){word.Start=from;word.End=until;}
            }
            else{item.Start=from;item.End=until;}
            }
            MusicEventReview.Validate(candidate);
            var after=Apply(candidate);undo.Add(new(id,before,after));if(undo.Count>40)undo.RemoveAt(0);redo.Clear();
            if(_eventEditors.TryGetValue(id,out var editor))editor.SelectScoreEvents(changes.Select(c=>c.Original.Id));
        });
        window.ConfigureEditing((settings,hit,original,value)=>
        {
            Guard();value=value.Trim();if(value.Length==0)throw new FormatException("O evento não pode ficar vazio.");
            var id=original.Kind=="chord"?settings.ChordTrackId:settings.VoiceTrackId;
            var latest=CaptureLeadSheetSource(settings.VoiceTrackId,settings.ChordTrackId).Events.FirstOrDefault(e=>e.Id==original.Id);
            if(latest is null||JsonSerializer.Serialize(latest)!=JsonSerializer.Serialize(original))throw new InvalidOperationException("O evento mudou. Atualize a prévia antes de editar.");
            var before=Read(id).Clone();var candidate=before.Clone();var item=candidate.Events.First(e=>e.Id==hit.EventId);
            if(hit.Kind=="note") {item.Midi=KaraokeAnalysisEditing.ParseNote(value);item.Label=value;}
            else if(hit.Kind=="chord")item.Label=value;
            else if(item.Kind=="word") {item.Label=item.LyricText=item.WordText=value;}
            else
            {
                var old=item.LyricText;item.LyricText=value;
                var word=candidate.Events.FirstOrDefault(e=>e.Kind=="word"&&e.LineIndex==item.LineIndex&&e.WordIndex==item.WordIndex);
                if(word is not null)
                {
                    var start=item.LyricScope is "syllable" or "letter"?item.CharacterStart??0:0;
                    var length=item.LyricScope is "syllable" or "letter"?item.CharacterLength??old.Length:word.Label.Length;
                    if(start<0||length<1||start+length>word.Label.Length||word.Label.Substring(start,length)!=old)
                        throw new FormatException("O vínculo da sílaba mudou. Corrija o vínculo na tabela antes de editar o texto.");
                    word.Label=word.Label[..start]+value+word.Label[(start+length)..];word.WordText=word.LyricText=word.Label;
                    foreach(var linked in candidate.Events.Where(e=>e.Kind=="note"&&e.LineIndex==item.LineIndex&&e.WordIndex==item.WordIndex))
                    {
                        linked.WordText=word.Label;
                        if(linked.Id==item.Id)linked.CharacterLength=value.Length;
                        else if(linked.CharacterStart==start&&linked.LyricText==old){linked.LyricText=value;linked.CharacterLength=value.Length;}
                        else if(linked.CharacterStart>=start+length)linked.CharacterStart+=value.Length-length;
                    }
                }
            }
            var after=Apply(candidate);undo.Add(new(id,before,after));if(undo.Count>40)undo.RemoveAt(0);redo.Clear();
        },forward=>
        {
            Guard();var from=forward?redo:undo;var to=forward?undo:redo;
            if(from.Count==0)throw new InvalidOperationException(forward?"Nada para refazer nesta prévia.":"Nada para desfazer nesta prévia.");
            var entry=from[^1];var expected=forward?entry.Before:entry.After;
            if(Fingerprint(Read(entry.Track))!=Fingerprint(expected))throw new InvalidOperationException("Há alterações posteriores na tabela. Atualize a prévia e use o histórico da mesa para preservar essas alterações.");
            var applied=Apply(forward?entry.After:entry.Before);
            from.RemoveAt(from.Count-1);to.Add(forward?entry with{After=applied}:entry with{Before=applied});
        });
    }
}
