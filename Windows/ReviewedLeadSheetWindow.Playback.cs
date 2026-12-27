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
    private readonly CheckBox _follow = new() { Content="Acompanhar reprodução", IsChecked=true };
    private Action<ReviewedLeadSheetOptions,LeadPreviewHit,MusicReviewEvent,string>? _edit;
    private Action<bool>? _history;
    private readonly Button _undoScore=new(){Content="Desfazer edição"}, _redoScore=new(){Content="Refazer edição"};
    internal void ConfigureEditing(Action<ReviewedLeadSheetOptions,LeadPreviewHit,MusicReviewEvent,string> edit, Action<bool> history)
    {
        _edit=edit;_history=history;
        var controls=(WrapPanel)((DockPanel)Content).Children[0];
        controls.Children.Add(new TextBlock{Text="Duplo clique / F2 para editar",VerticalAlignment=System.Windows.VerticalAlignment.Center});
        controls.Children.Add(_undoScore);controls.Children.Add(_redoScore);
        _undoScore.Click+=async (_,_)=>await NavigateScoreHistory(false);
        _redoScore.Click+=async (_,_)=>await NavigateScoreHistory(true);
    }
    private async Task NavigateScoreHistory(bool redo)
    {
        if(_busy)return;
        try { _history?.Invoke(redo); await GenerateAsync(); }
        catch(Exception error) when(error is FormatException or InvalidOperationException){_status.Text=error.Message;}
    }
    private string _lastPlaybackMessage="";
    internal void ConfigurePlayback(Func<double> position,Action<ReviewedLeadSheetOptions,LeadPreviewHit,MusicReviewEvent> seek)
    {
        _position=position;_seek=seek;
        ((WrapPanel)((DockPanel)Content).Children[0]).Children.Add(_follow);
        _playbackTimer.Tick+=(_,_)=>UpdatePlayback();_playbackTimer.Start();
    }
    private (double Start,double End) PlaybackRange(LeadPreviewHit hit)
    {
        if(!_playbackSources.TryGetValue(hit.EventId,out var source))return(hit.Start,hit.End);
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
            if(root.TryGetProperty("op",out var command)&&command.GetString() is "undo" or "redo") { if (_arrangement is not null && !_showOriginal) throw new InvalidOperationException("Volte à versão original para editar seus eventos. A simplificada é uma versão separada da partitura."); await NavigateScoreHistory(command.GetString()=="redo");return;}
            var key=root.GetProperty("key").GetInt32();
            if(index!=_tabs.SelectedIndex||key<0||key>=_previewHits[index].Count||_playbackOptions is null)return;
            var hit=_previewHits[index][key];
            if(_playbackSources.TryGetValue(hit.EventId,out var source))
            {
                if(root.TryGetProperty("op",out var op) && op.GetString()=="edit")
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
