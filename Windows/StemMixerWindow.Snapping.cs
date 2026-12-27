using MaestriniDev.Services.MusicTutor;
namespace MaestriniDev.Windows;
public partial class StemMixerWindow
{
    private (double Bpm,double Origin) ReviewSnapGrid(string id,string timeBase)
    {
        var options=_viewLayout.LeadSheet;
        var bpm=options?.Bpm??120;var origin=options?.OriginSeconds??0;
        var index=id==MasterReviewId?_vocalsTrackIndex:Array.FindIndex(_rows,r=>r.Track.Id==id);
        if(timeBase!="timeline"&&index>=0){var timing=_mixer.GetTiming(index);origin+=timing.Start-timing.Offset;}
        return(bpm,origin);
    }
    private IEnumerable<double> ReviewLyricBoundaries(string id,string timeBase)
    {
        if(_karaokeDoc is null)return [];
        return _karaokeDoc.Lines.SelectMany(l=>l.Words).SelectMany(w=>new[]{w.Start,w.End})
            .Select(t=>LyricToReview(id,t,timeBase)).Where(t=>t.HasValue).Select(t=>t!.Value).Concat(ReviewSyllables(id,timeBase).SelectMany(s=>new[]{s.Start,s.End})).ToArray();
    }
    private IEnumerable<(string Text,double Start,double End)> ReviewSyllables(string id,string timeBase)
    {
        if(_karaokeDoc is null)return [];
        var review=_eventEditors.TryGetValue(id,out var editor)?editor.GetOverlayDraft():_eventReview.Drafts.GetValueOrDefault(id)??_eventReview.Tracks.GetValueOrDefault(id);
        var manual=review?.Events.Where(e=>e.Kind=="note"&&e.LyricStart is not null&&e.LyricEnd is not null&&e.LyricScope is "syllable" or "letter").DistinctBy(e=>(e.LineIndex,e.WordIndex,e.CharacterStart,e.CharacterLength)).ToArray()??[];
        var entries=_karaokeDoc.Lines.SelectMany((line,li)=>line.Words.SelectMany((word,wi)=>(word.Syllables??[]).Where(s=>!manual.Any(e=>e.LineIndex==li&&e.WordIndex==wi&&e.CharacterStart==s.CharacterStart&&e.CharacterLength==s.CharacterLength)).Select(s=>(s.Text,Start:LyricToReview(id,s.Start,timeBase),End:LyricToReview(id,s.End,timeBase))))).Where(s=>s.Start.HasValue&&s.End>s.Start).Select(s=>(s.Text,s.Start!.Value,s.End!.Value)).ToList();
        if(review is not null)foreach(var note in manual)
        {
            var copy=note.Clone();copy.Start=note.LyricStart!.Value;copy.End=note.LyricEnd!.Value;var range=ReviewedTimelineRange(review,copy);
            if(range.Start is not double start||range.End is not double end)continue;
            if(timeBase!="timeline"){var index=id==MasterReviewId?_vocalsTrackIndex:Array.FindIndex(_rows,r=>r.Track.Id==id);if(index>=0){var timing=_mixer.GetTiming(index);start+=timing.Start-timing.Offset;end+=timing.Start-timing.Offset;}}
            entries.Add((note.LyricText,start,end));
        }
        return entries.OrderBy(e=>e.Item2).ToArray();
    }
    private void ConfigureWaveSnap(string id,InstrumentWaveformView view,string timeBase)
    {
        view.ConfigureSnap(()=>ReviewSnapGrid(id,timeBase),()=>ReviewLyricBoundaries(id,timeBase));
        view.ConfigureSyllables(()=>ReviewSyllables(id,timeBase));
        view.BoundaryChanged+=(eventId,edge,time)=>{OpenEventReview(id,null,eventId);if(_eventEditors.TryGetValue(id,out var editor)){var review=editor.Result;var converted=time;if(timeBase=="timeline"&&review.TimeBase!="timeline"){var index=id==MasterReviewId?_vocalsTrackIndex:Array.FindIndex(_rows,r=>r.Track.Id==id);if(index>=0){var source=_mixer.GetTiming(index).ToSource(time);if(source is null)return;converted=source.Value;}}editor.AdjustBoundary(eventId,edge,converted);}};
    }
}
