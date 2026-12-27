using MaestriniDev.Services.MusicTutor;
namespace MaestriniDev.Windows;
internal sealed partial class ReviewedLeadSheetWindow
{
    private readonly HashSet<string> _scoreSelection=[];
    private Action<ReviewedLeadSheetOptions,IReadOnlyList<LeadTimingChange>>? _editTimingBatch;
    internal void ConfigureBatchTimingEditing(Action<ReviewedLeadSheetOptions,IReadOnlyList<LeadTimingChange>> edit)=>_editTimingBatch=edit;
    private Action<ReviewedLeadSheetOptions,LeadPreviewHit,MusicReviewEvent,double,double>? _editTiming;
    internal void ConfigureTimingEditing(Action<ReviewedLeadSheetOptions,LeadPreviewHit,MusicReviewEvent,double,double> edit)=>_editTiming=edit;
    private async Task EditTimingAsync(LeadPreviewHit hit,MusicReviewEvent displayed,double start,double end,bool snap,string edge="move")
    {
        if(_playbackOptions is null||(_editTiming is null&&_editTimingBatch is null))return;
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
        if(_editTimingBatch is not null)_editTimingBatch(options,[new(hit with{EventId=original.Id},original,start,end)]);else _editTiming?.Invoke(options,hit with{EventId=original.Id},original,start,end);
        if(simplified)
        {
            var source=_source(options.VoiceTrackId,options.ChordTrackId);
            _arrangement=LeadSheetSimplifier.Simplify(source,options,arrangement!.Settings);_showOriginal=false;_arrangementApplied=applied;
            if(applied)_applyArrangement?.Invoke(_arrangement,_arrangement.Options);
        }
        _generation++;await GenerateAsync();
    }
    private async Task EditTimingGroupAsync(int[] keys,int anchorKey,double requestedDelta,bool snap)
    {
        if(_playbackOptions is null||_editTimingBatch is null)return;
        var hits=_previewHits[_tabs.SelectedIndex];
        if(keys.Length==0||keys.Length>10000||anchorKey<0||anchorKey>=hits.Count||!keys.Contains(anchorKey)||!double.IsFinite(requestedDelta))throw new FormatException("Seleção temporal inválida.");
        var chosen=keys.Distinct().Select(k=>k>=0&&k<hits.Count?hits[k]:throw new FormatException("Evento selecionado inválido.")).DistinctBy(h=>(h.Kind,h.EventId)).ToArray();
        if(chosen.Any(h=>h.Kind is not("note" or "lyric")))throw new FormatException("Selecione notas e sílabas para mover em grupo.");
        var options=_playbackOptions;var arrangement=_arrangement;var simplified=arrangement is not null&&!_showOriginal;var applied=_arrangementApplied;
        double Start(LeadPreviewHit h,MusicReviewEvent source)=>h.Kind=="lyric"&&source.Kind=="note"?source.LyricStart??h.Start:source.Start;
        double End(LeadPreviewHit h,MusicReviewEvent source)=>h.Kind=="lyric"&&source.Kind=="note"?source.LyricEnd??h.End:source.End;
        var anchor=hits[anchorKey];var anchorStart=Start(anchor,_playbackSources[anchor.EventId]);var delta=requestedDelta;
        if(snap){var step=60/options.Bpm*4/options.Subdivision;delta=options.OriginSeconds+Math.Round((anchorStart+delta-options.OriginSeconds)/step,MidpointRounding.AwayFromZero)*step-anchorStart;}
        var changes=new List<LeadTimingChange>();
        foreach(var h in chosen)
        {
            if(!_playbackSources.TryGetValue(h.EventId,out var displayed))throw new InvalidOperationException("A seleção mudou. Atualize a prévia.");
            var original=simplified?arrangement!.OriginalEvents.FirstOrDefault(e=>e.Id==displayed.Id||"notation-lyric:"+e.Id==displayed.Id)??throw new InvalidOperationException("Referência original não encontrada."):displayed;
            var start=Start(h,displayed)+delta;var end=End(h,displayed)+delta;
            if(start<0||!double.IsFinite(start)||!double.IsFinite(end)||end<=start)throw new FormatException("O grupo ultrapassa o início do áudio. Nenhum evento foi alterado.");
            changes.Add(new(h with{EventId=original.Id},original,start,end));
        }
        _editTimingBatch(options,changes);
        if(simplified){_arrangement=LeadSheetSimplifier.Simplify(_source(options.VoiceTrackId,options.ChordTrackId),options,arrangement!.Settings);_showOriginal=false;_arrangementApplied=applied;if(applied)_applyArrangement?.Invoke(_arrangement,_arrangement.Options);}
        _generation++;await GenerateAsync();
    }

}
