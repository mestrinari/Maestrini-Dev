using MaestriniDev.Services.MusicTutor;
namespace MaestriniDev.Windows;
internal sealed partial class ReviewedLeadSheetWindow
{
    private Action<ReviewedLeadSheetOptions,LeadPreviewHit,MusicReviewEvent,double,double>? _editTiming;
    internal void ConfigureTimingEditing(Action<ReviewedLeadSheetOptions,LeadPreviewHit,MusicReviewEvent,double,double> edit)=>_editTiming=edit;
    private async Task EditTimingAsync(LeadPreviewHit hit,MusicReviewEvent displayed,double start,double end,bool snap,string edge="move")
    {
        if(_playbackOptions is null||_editTiming is null)return;
        if(!double.IsFinite(start)||!double.IsFinite(end)||start<0||end<=start)throw new FormatException("Informe um intervalo de tempo válido.");
        if(edge is not("move" or "start" or "end"))throw new FormatException("Ajuste temporal inválido.");
        if(edge=="start")end=hit.Kind=="lyric"&&displayed.Kind=="note"?displayed.LyricEnd??hit.End:displayed.End;
        if(edge=="end")start=hit.Kind=="lyric"&&displayed.Kind=="note"?displayed.LyricStart??hit.Start:displayed.Start;
        var options=_playbackOptions;
        if(snap)
        {
            var step=60/options.Bpm*4/options.Subdivision;
            double Q(double t)=>Math.Max(0,options.OriginSeconds+Math.Round((t-options.OriginSeconds)/step,MidpointRounding.AwayFromZero)*step);
            if(edge!="end")start=Q(start);if(edge!="start")end=Q(end);
            if(end<=start)throw new FormatException("O início deve ser anterior ao fim do evento.");
        }
        var arrangement=_arrangement;var simplified=arrangement is not null&&!_showOriginal;var applied=_arrangementApplied;
        var original=simplified?arrangement!.OriginalEvents.FirstOrDefault(e=>e.Id==displayed.Id||"notation-lyric:"+e.Id==displayed.Id)??throw new InvalidOperationException("A referência original da sílaba mudou. Atualize a prévia."):displayed;
        _editTiming(options,hit with{EventId=original.Id},original,start,end);
        if(simplified)
        {
            var source=_source(options.VoiceTrackId,options.ChordTrackId);
            _arrangement=LeadSheetSimplifier.Simplify(source,options,arrangement!.Settings);_showOriginal=false;_arrangementApplied=applied;
            if(applied)_applyArrangement?.Invoke(_arrangement,_arrangement.Options);
        }
        _generation++;await GenerateAsync();
    }
}
