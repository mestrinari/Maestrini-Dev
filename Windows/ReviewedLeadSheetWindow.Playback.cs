using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
namespace MaestriniDev.Windows;
internal sealed partial class ReviewedLeadSheetWindow
{
    private List<string>[] _previewPages = [[],[]];
    private List<LeadPreviewHit>[] _previewHits = [[],[]];
    private Dictionary<string,MusicReviewEvent> _playbackSources = [];
    private ReviewedLeadSheetOptions? _playbackOptions;
    private Func<double>? _position;
    private Action<ReviewedLeadSheetOptions,LeadPreviewHit,MusicReviewEvent>? _seek;
    private readonly DispatcherTimer _playbackTimer = new(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(60) };
    private readonly TextBlock _scoreTime=new(){Text="00:00.000",VerticalAlignment=System.Windows.VerticalAlignment.Center};
    private readonly CheckBox _follow = new() { Content="Acompanhar reprodução", IsChecked=true };
    private Action<ReviewedLeadSheetOptions,LeadPreviewHit,MusicReviewEvent,string>? _edit;
    private Action<bool>? _history;
    private readonly Button _undoScore=new(){Content="Desfazer edição"}, _redoScore=new(){Content="Refazer edição"};
    internal void ConfigureEditing(Action<ReviewedLeadSheetOptions,LeadPreviewHit,MusicReviewEvent,string> edit, Action<bool> history)
    {
        _edit=edit;_history=history;
        var controls=(WrapPanel)((DockPanel)Content).Children[0];
        controls.Children.Add(new TextBlock{Text="Ctrl: selecionar · Shift: intervalo · arraste o grupo · bordas ajustam início/fim · Alt: livre · duplo clique/F2: texto",VerticalAlignment=System.Windows.VerticalAlignment.Center});
        controls.Children.Add(_undoScore);controls.Children.Add(_redoScore);
        _undoScore.Click+=async (_,_)=>await NavigateScoreHistory(false);
        _redoScore.Click+=async (_,_)=>await NavigateScoreHistory(true);
    }
    private async Task NavigateScoreHistory(bool redo)
    {
        if(_busy)return;
        try
        {
            var arrangement=_arrangement;var simplified=arrangement is not null&&!_showOriginal;var applied=_arrangementApplied;
            _history?.Invoke(redo);
            if(simplified&&_playbackOptions is {} options){_arrangement=LeadSheetSimplifier.Simplify(_source(options.VoiceTrackId,options.ChordTrackId),options,arrangement!.Settings);_showOriginal=false;_arrangementApplied=applied;if(applied)_applyArrangement?.Invoke(_arrangement,_arrangement.Options);}
            await GenerateAsync();
        }
        catch(Exception error) when(error is FormatException or InvalidOperationException){_status.Text=error.Message;}
    }
    private string _lastPlaybackMessage="";
    internal void ConfigurePlayback(Func<double> position,Action<ReviewedLeadSheetOptions,LeadPreviewHit,MusicReviewEvent> seek)
    {
        _position=position;_seek=seek;
        ((WrapPanel)((DockPanel)Content).Children[0]).Children.Add(_follow);
        ((WrapPanel)((DockPanel)Content).Children[0]).Children.Add(_scoreTime);
        _playbackTimer.Tick+=(_,_)=>UpdatePlayback();_playbackTimer.Start();
    }
    private (double Start,double End) PlaybackRange(LeadPreviewHit hit)
    {
        if(!_playbackSources.TryGetValue(hit.EventId,out var source))return(hit.Start,hit.End);
        if(hit.Kind=="lyric"&&source.Kind=="note"&&source.LyricStart is double lyricStart&&source.LyricEnd is double lyricEnd)return(lyricStart,lyricEnd);
        // Preserve exact source endpoints while retaining separate hit areas for tied note fragments.
        var peers=_previewHits[_tabs.SelectedIndex].Where(h=>h.EventId==hit.EventId&&h.Kind==hit.Kind).ToArray();
        var first=peers.Min(h=>h.Start);var last=peers.Max(h=>h.End);
        return (Math.Abs(hit.Start-first)<0.00001?Math.Max(_playbackOptions?.OriginSeconds ?? 0,source.Start):Math.Clamp(hit.Start,source.Start,source.End),
            Math.Abs(hit.End-last)<0.00001?source.End:Math.Clamp(hit.End,source.Start,source.End));
    }
    private void UpdatePlayback()
    {
        if(_closed||_busy||!IsVisible||SelectedPdf is null||_position is null)return;
        var time=_position();var index=_tabs.SelectedIndex;
        _scoreTime.Text=TimeSpan.FromSeconds(Math.Max(0,time)).ToString(@"mm\:ss\.fff")+$" · {_playbackOptions?.Bpm:0.##} BPM";
        var keys=_previewHits[index].Select((h,i)=>(h,i)).Where(v=>{var r=PlaybackRange(v.h);return time>=r.Start&&time<r.End;}).ToArray();
        var follow=keys.OrderBy(v=>v.h.Kind=="note"?0:v.h.Kind=="lyric"?1:2).Select(v=>v.i).DefaultIfEmpty(-1).First();
        var message=JsonSerializer.Serialize(new{keys=keys.Select(v=>v.i).ToArray(),follow,scroll=_follow.IsChecked==true});
        if(message==_lastPlaybackMessage)return;_lastPlaybackMessage=message;
        _views[index]?.CoreWebView2?.PostWebMessageAsJson(message);
    }
    private async void HandlePreviewClick(WebView2 view,CoreWebView2WebMessageReceivedEventArgs e)
    {
        if(_closed||_busy||SelectedPdf is null||!e.Source.StartsWith(Origin,StringComparison.OrdinalIgnoreCase))return;
        try
        {
            using var json=JsonDocument.Parse(e.WebMessageAsJson);var root=json.RootElement;
            if(root.GetProperty("generation").GetInt32()!=_generation)return;
            var index=Array.IndexOf(_views,view);
            if(index!=_tabs.SelectedIndex)return;
            if(root.TryGetProperty("op",out var command)&&command.GetString() is "undo" or "redo") { await NavigateScoreHistory(command.GetString()=="redo");return;}
            if(root.TryGetProperty("op",out var selectionOp)&&selectionOp.GetString()=="selection")
            {
                _scoreSelection.Clear();foreach(var element in root.GetProperty("keys").EnumerateArray().Take(10000)){var selected=element.GetInt32();if(selected>=0&&selected<_previewHits[index].Count){var h=_previewHits[index][selected];_scoreSelection.Add(h.Kind+":"+h.EventId);}}return;
            }
            if(root.TryGetProperty("op",out var batchOp)&&batchOp.GetString()=="time-group")
            {
                await EditTimingGroupAsync(root.GetProperty("keys").EnumerateArray().Take(10001).Select(k=>k.GetInt32()).ToArray(),root.GetProperty("key").GetInt32(),root.GetProperty("delta").GetDouble(),!root.TryGetProperty("snap",out var groupSnap)||groupSnap.GetBoolean());return;
            }
            var key=root.GetProperty("key").GetInt32();
            if(index!=_tabs.SelectedIndex||key<0||key>=_previewHits[index].Count||_playbackOptions is null)return;
            var hit=_previewHits[index][key];
            if(_playbackSources.TryGetValue(hit.EventId,out var source))
            {
                if(root.TryGetProperty("op",out var timingOp)&&timingOp.GetString()=="time")
                {
                    await EditTimingAsync(hit,source,root.GetProperty("start").GetDouble(),root.GetProperty("end").GetDouble(),!root.TryGetProperty("snap",out var snap)||snap.GetBoolean(),root.TryGetProperty("edge",out var edge)?edge.GetString()??"move":"move");
                }
                else if(root.TryGetProperty("op",out var op) && op.GetString()=="edit")
                {
                    if (_arrangement is not null && !_showOriginal) throw new InvalidOperationException("Compare com o original para editar as notas da análise; depois gere uma nova simplificação.");
                    var value=root.GetProperty("value").GetString() ?? "";
                    if(value.Length>500)throw new FormatException("Use até 500 caracteres por evento.");
                    _edit?.Invoke(_playbackOptions,hit,source,value);
                    await GenerateAsync();
                }
                else
                {
                    if (source.Kind == "note") _selectedPreviewNote = source.Id;
                    var navigation = _arrangement is not null && !_showOriginal ? _arrangement.OriginalEvents.FirstOrDefault(item => item.Id == source.Id || "notation-lyric:" + item.Id == source.Id) ?? source : source;
                    _seek?.Invoke(_playbackOptions,hit with { EventId = navigation.Id, Start = PlaybackRange(hit).Start },navigation);
                }
            }
            _lastPlaybackMessage="";UpdatePlayback();
        }
        catch(Exception error) when(error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException){_status.Text=error.Message;}
    }
}
