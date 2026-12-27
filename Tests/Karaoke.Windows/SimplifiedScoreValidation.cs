using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Windows;
internal static class SimplifiedScoreValidation
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;static readonly Type T=typeof(StemMixerWindow);
    static object? Call(object o,string m,params object?[] args)=>T.GetMethod(m,F)!.Invoke(o,args);
    static V Get<V>(object o,string n)=>(V)T.GetField(n,F)!.GetValue(o)!;
    static V Field<V>(Window o,string n)=>(V)o.GetType().GetField(n,F)!.GetValue(o)!;
    internal static int Run(string path,string output)
    {
        Directory.CreateDirectory(output);var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var task=Test(path,output);while(!task.IsCompleted){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,()=>frame.Continue=false);Dispatcher.PushFrame(frame);}
        try{task.GetAwaiter().GetResult();return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}finally{app.Shutdown();}
    }
    static async Task Wait(Window preview)
    {
        await Task.Delay(150);for(var i=0;i<500&&(Field<bool>(preview,"_busy")||Field<bool>(preview,"_simplifying"));i++)await Task.Delay(30);await Task.Delay(100);
    }
    static async Task Test(string path,string output)
    {
        var store=T.GetField("_workspaceStore",BindingFlags.Static|BindingFlags.NonPublic)!;store.SetValue(null,Activator.CreateInstance(store.FieldType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[Path.Combine(output,"workspace")],null));
        var w=new KaraokeWindow{MinHeight=600,Height=950};w.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));if(Get<Task?>(w,"_sessionStartTask")is{}task)await task;
        await(Task)Call(w,"ImportKaraokePackageAsync",path)!;w.Show();w.Title="Panda · Teste isolado de simplificação";
        var preview=(Window)Call(w,"CreateReviewedLeadSheetWindow")!;preview.Show();await Wait(preview);
        var reports=new List<string>();void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message+" · "+Field<TextBlock>(preview,"_simplifyInfo").Text+" · "+Field<TextBlock>(preview,"_status").Text);reports.Add(message);Console.WriteLine("PASS "+message);}
        var originalReview=JsonSerializer.Serialize(Get<MusicReviewState>(w,"_eventReview").Tracks);
        var originalPdf=Field<byte[]>(preview,"_score");await File.WriteAllBytesAsync(Path.Combine(output,"original.pdf"),originalPdf);
        var playbackSources=Field<Dictionary<string,MusicReviewEvent>>(preview,"_playbackSources");var anchor=playbackSources.Values.Where(e=>e.Kind=="note"&&e.Start>4).OrderBy(e=>e.Start).First();
        preview.GetType().GetMethod("TryPinAnchor",F)!.Invoke(preview,[anchor.Id]);
        await(Task)preview.GetType().GetMethod("PreviewSimplificationAsync",F)!.Invoke(preview,null)!;await Wait(preview);
        var arrangement=preview.GetType().GetField("_arrangement",F)!.GetValue(preview)!;
        Check(arrangement is not null,"Simplification produces a preview for the real reviewed song");
        var stats=arrangement!.GetType().GetProperty("Stats")!.GetValue(arrangement)!;int original=(int)stats.GetType().GetProperty("OriginalNotes")!.GetValue(stats)!;int reduced=(int)stats.GetType().GetProperty("SimplifiedNotes")!.GetValue(stats)!;
        Console.WriteLine($"NOTES {original} -> {reduced}");Check(reduced==original,"Real quantization retains every reviewed note");
        var layout=Get<object>(w,"_viewLayout");Check(layout.GetType().GetProperty("ScoreArrangement")!.GetValue(layout)is null,"Preview is not applied or persisted as an active arrangement before confirmation");
        Check(JsonSerializer.Serialize(Get<MusicReviewState>(w,"_eventReview").Tracks)==originalReview,"Preview leaves original track reviews untouched");
        var score=Field<byte[]?>(preview,"_score");Check(score is {Length:>500},"Simplified version renders a staff PDF");
        await File.WriteAllBytesAsync(Path.Combine(output,"simplificada.pdf"),score!);await File.WriteAllBytesAsync(Path.Combine(output,"letra-acordes.pdf"),Field<byte[]>(preview,"_lyrics"));
        int Pages(byte[] pdf)=>int.Parse(Regex.Match(Encoding.ASCII.GetString(pdf),@"/Count (\d+)").Groups[1].Value);
        Check(Pages(score!)>0,"Real Book quantization renders with every source note retained");
        var build=preview.GetType().GetMethod("BuildCurrent",F)!.Invoke(preview,null)!;
        var bars=(System.Collections.IEnumerable)build.GetType().GetProperty("Bars")!.GetValue(build)!;bool pinned=false,pickup=false;var displayedIds=new HashSet<string>();var tuplets=0;
        foreach(var bar in bars){var number=(int)bar!.GetType().GetProperty("Number")!.GetValue(bar)!;pickup|=number<=0;foreach(var symbol in (System.Collections.IEnumerable)bar.GetType().GetProperty("Symbols")!.GetValue(bar)!){var id=(string)symbol!.GetType().GetProperty("SourceId")!.GetValue(symbol)!;if(symbol.GetType().GetProperty("Midi")!.GetValue(symbol)is not null)displayedIds.Add(id);if((bool)symbol.GetType().GetProperty("Triplet")!.GetValue(symbol)!)tuplets++;if(id!=anchor.Id)continue;var tick=(int)symbol.GetType().GetProperty("Tick")!.GetValue(symbol)!;var seconds=(double)build.GetType().GetMethod("SecondsAt",F)!.Invoke(build,[tick])!;if(Math.Abs(seconds-anchor.Start)<0.00001&&number==1)pinned=true;}}
        Check(displayedIds.Count==original&&tuplets==0,"Every real vocal note remains in the rendered score without artificial triplets");
        Check(pinned&&pickup,"Chosen real note is exactly on beat one and preceding material survives as pickup");
        var minimum=Field<TextBox>(preview,"_minimumBeats");var previousMinimum=minimum.Text;minimum.Text="0.75";preview.GetType().GetMethod("UpdateSimplificationState",F)!.Invoke(preview,null);Check(!Field<Button>(preview,"_applySimplified").IsEnabled,"Changing simplification settings requires a new preview before apply");minimum.Text=previousMinimum;preview.GetType().GetMethod("UpdateSimplificationState",F)!.Invoke(preview,null);
        var apply=Field<Button>(preview,"_applySimplified");Check(apply.IsEnabled,"Apply is enabled only after the simplified PDF preview succeeds");apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(layout.GetType().GetProperty("ScoreArrangement")!.GetValue(layout)is not null,"Explicit apply activates the notation arrangement");
        Check(JsonSerializer.Serialize(Get<MusicReviewState>(w,"_eventReview").Tracks)==originalReview,"Applying notation never overwrites the original musical analysis");
        var hitCollections=(Array)preview.GetType().GetField("_previewHits",F)!.GetValue(preview)!;
        var realHits=((System.Collections.IEnumerable)hitCollections.GetValue(0)!).Cast<object>().ToArray();
        var sources=Field<Dictionary<string,MusicReviewEvent>>(preview,"_playbackSources");
        var timingHit=realHits.First(h=>(string)h.GetType().GetProperty("Kind")!.GetValue(h)! == "note"&&(string)h.GetType().GetProperty("EventId")!.GetValue(h)! != anchor.Id);
        var timingId=(string)timingHit.GetType().GetProperty("EventId")!.GetValue(timingHit)!;var timingSource=sources[timingId];
        var rawBefore=Get<MusicReviewState>(w,"_eventReview").Tracks.Values.SelectMany(t=>t.Events).Single(e=>e.Id==timingId).Clone();
        await(Task)preview.GetType().GetMethod("EditTimingAsync",F)!.Invoke(preview,[timingHit,timingSource,timingSource.Start+0.26,timingSource.End+0.26,true,"move"])!;await Wait(preview);
        Check(!Field<bool>(preview,"_showOriginal")&&Field<bool>(preview,"_arrangementApplied")&&Get<MusicReviewState>(w,"_eventReview").Tracks.Values.SelectMany(t=>t.Events).Single(e=>e.Id==timingId).Start!=rawBefore.Start,"An applied simplified score accepts timing edits and retains its notation version");
        Field<Button>(preview,"_undoScore").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Wait(preview);
        Check(Math.Abs(Get<MusicReviewState>(w,"_eventReview").Tracks.Values.SelectMany(t=>t.Events).Single(e=>e.Id==timingId).Start-rawBefore.Start)<0.000001&&!Field<bool>(preview,"_showOriginal"),"Undo restores real note timing while keeping the simplified view active");
        var package=Path.Combine(output,"Last Kiss - partitura simplificada.panda");await(Task)Call(w,"WritePackageAsync",package,true)!;
        var reopened=new KaraokeWindow();reopened.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));if(Get<Task?>(reopened,"_sessionStartTask")is{}loading)await loading;await(Task)Call(reopened,"ImportKaraokePackageAsync",package)!;
        var saved=Get<object>(reopened,"_viewLayout").GetType().GetProperty("ScoreArrangement")!.GetValue(Get<object>(reopened,"_viewLayout"));
        Check(saved is not null&&((MusicReviewEvent[])saved.GetType().GetProperty("OriginalEvents")!.GetValue(saved)!).Length>original,"Panda retains the active simplified version plus the complete original snapshot");
        reopened.Show();var restored=(Window)Call(reopened,"CreateReviewedLeadSheetWindow")!;restored.Show();await Wait(restored);
        Check(!Field<bool>(restored,"_showOriginal")&&Field<bool>(restored,"_arrangementApplied")&&Field<byte[]?>(restored,"_score")is {Length:>500},"Reopening Panda automatically restores the applied simplified preview");
        File.WriteAllText(Path.Combine(output,"verification.json"),JsonSerializer.Serialize(new{reports,original,reduced,originalPages=Pages(originalPdf),simplifiedPages=Pages(score!),anchorId=anchor.Id,anchorTime=anchor.Start,package},new JsonSerializerOptions{WriteIndented=true}));
        restored.Close();preview.Close();await(Task)Call(w,"RequestCloseAsync")!;await(Task)Call(reopened,"RequestCloseAsync")!;
    }
}
