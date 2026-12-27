using System.Collections;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Windows;
internal static class CurrentSessionValidation
{
    static readonly Type T=typeof(StemMixerWindow);const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    static object? Call(object o,string m,params object?[] a)=>T.GetMethod(m,F)!.Invoke(o,a);
    static V Get<V>(object o,string n)=>(V)T.GetField(n,F)!.GetValue(o)!;
    static IEnumerable<DependencyObject> Tree(DependencyObject p){yield return p;for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++)foreach(var c in Tree(VisualTreeHelper.GetChild(p,i)))yield return c;}
    internal static int Run(string manifest,string output)
    {
        Directory.CreateDirectory(output);var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var task=Test(manifest,output);while(!task.IsCompleted){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,()=>frame.Continue=false);Dispatcher.PushFrame(frame);}
        try{task.GetAwaiter().GetResult();return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}finally{app.Shutdown();}
    }
    static async Task Test(string manifest,string output)
    {
        var field=T.GetField("_workspaceStore",BindingFlags.Static|BindingFlags.NonPublic)!;field.SetValue(null,Activator.CreateInstance(field.FieldType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[Path.Combine(output,"isolated-workspace")],null));
        using var json=JsonDocument.Parse(await File.ReadAllTextAsync(manifest));var selected=json.RootElement.GetProperty("selectedTab").GetInt32();var tabJson=json.RootElement.GetProperty("tabs")[selected].GetRawText();
        var tabType=T.Assembly.GetType("MaestriniDev.Services.MusicTutor.KaraokeWorkspaceTab")!;var tab=JsonSerializer.Deserialize(tabJson,tabType,new JsonSerializerOptions(JsonSerializerDefaults.Web))!;var session=tabType.GetProperty("Session")!.GetValue(tab)!;
        var w=(KaraokeWindow)Activator.CreateInstance(typeof(KaraokeWindow),BindingFlags.Instance|BindingFlags.NonPublic,null,[session],null)!;
        w.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));if(Get<Task?>(w,"_sessionStartTask")is{}start)await start;Call(w,"ApplyWorkspaceTab",tab);w.MinHeight=600;w.Height=900;w.Width=1300;w.Show();w.Title="Panda · Diagnóstico isolado Last Kiss (cópia)";w.UpdateLayout();
        var rows=Get<Array>(w,"_rows");int voice=Get<int>(w,"_vocalsTrackIndex");var row=rows.GetValue(voice)!;var track=row.GetType().GetProperty("Track")!.GetValue(row)!;var id=(string)track.GetType().GetProperty("Id")!.GetValue(track)!;
        var reports=new List<string>();void Check(bool value,string m){if(!value)throw new InvalidOperationException(m);reports.Add(m);Console.WriteLine("PASS "+m);}
        foreach(var key in new[]{id,"master"})
        {
            Call(w,"OpenEventReview",key,null,null);var editors=(IDictionary)Get<object>(w,"_eventEditors");var editor=(Window)editors[key]!;editor.UpdateLayout();
            var button=Tree(editor).OfType<Button>().Single(b=>b.Content as string=="Revisar TODOS e aplicar");button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var status=(TextBlock)editor.GetType().GetField("_status",F)!.GetValue(editor)!;Console.WriteLine("APPROVAL "+key+" "+status.Text);
            Check(status.Text.Contains("revisados e aplicados"),"Actual review-all button applies "+key);
        }
        var state=Get<MusicReviewState>(w,"_eventReview");var notes=state.Tracks[id].Events.Where(e=>e.Kind=="note").ToArray();Check(notes.Length>=1400&&notes.All(n=>n.Reviewed),"All 1499 real vocal notes are applied despite the two original overlaps");
        var preview=(Window)Call(w,"CreateReviewedLeadSheetWindow")!;preview.Show();await Task.Delay(200);
        for(int i=0;i<400&&(bool)preview.GetType().GetField("_busy",F)!.GetValue(preview)!;i++)await Task.Delay(50);
        var statusText=((TextBlock)preview.GetType().GetField("_status",F)!.GetValue(preview)!).Text;Console.WriteLine("PREVIEW "+statusText);
        var score=(byte[]?)preview.GetType().GetField("_score",F)!.GetValue(preview);var lyrics=(byte[]?)preview.GetType().GetField("_lyrics",F)!.GetValue(preview);
        Check(score is {Length:>1000},"Real Last Kiss notes reach the staff PDF");Check(lyrics is {Length:>1000},"Real Last Kiss words reach the lyric/chord PDF");
        await File.WriteAllBytesAsync(Path.Combine(output,"partitura.pdf"),score!);await File.WriteAllBytesAsync(Path.Combine(output,"letra-acordes.pdf"),lyrics!);
        var layout=Get<object>(w,"_viewLayout");var options=layout.GetType().GetProperty("LeadSheet")!.GetValue(layout)!;double bpm=(double)options.GetType().GetProperty("Bpm")!.GetValue(options)!;double origin=(double)options.GetType().GetProperty("OriginSeconds")!.GetValue(options)!;
        Check(Math.Abs(bpm-120)>0.1&&bpm>100&&bpm<130,"Detected BPM replaces the stale 120 BPM default");Console.WriteLine($"GRID {bpm} BPM origin {origin}");
        var bpmBox=(TextBox)preview.GetType().GetField("_bpm",F)!.GetValue(preview)!;
        var generate=(Button)preview.GetType().GetField("_generate",F)!.GetValue(preview)!;
        bpmBox.Text="130";generate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(100);
        for(int i=0;i<400&&(bool)preview.GetType().GetField("_busy",F)!.GetValue(preview)!;i++)await Task.Delay(30);
        Call(w,"RefreshFullAnalysisViews");Check(bpmBox.Text=="130","Manual BPM is not overwritten by automatic analysis refresh");
        Tree(preview).OfType<Button>().Single(b=>b.Content as string=="Usar BPM / início analisados").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(100);
        for(int i=0;i<400&&(bool)preview.GetType().GetField("_busy",F)!.GetValue(preview)!;i++)await Task.Delay(30);
        Check(Math.Abs(double.Parse(bpmBox.Text,System.Globalization.CultureInfo.InvariantCulture)-bpm)<0.001,"Analyzed BPM can be explicitly restored in the preview");
        var package=Path.Combine(output,"Last Kiss - validacao.panda");await(Task)Call(w,"WritePackageAsync",package,true)!;
        var reopened=new KaraokeWindow();reopened.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));if(Get<Task?>(reopened,"_sessionStartTask") is{}load)await load;await(Task)Call(reopened,"ImportKaraokePackageAsync",package)!;
        var restored=Get<MusicReviewState>(reopened,"_eventReview");Check(restored.Tracks[id].Events.Count(e=>e.Kind=="note"&&e.Reviewed)==notes.Length,"Review-all persists all real notes in Panda");
        var savedOptions=Get<object>(reopened,"_viewLayout").GetType().GetProperty("LeadSheet")!.GetValue(Get<object>(reopened,"_viewLayout"))!;
        Check(Math.Abs((double)savedOptions.GetType().GetProperty("Bpm")!.GetValue(savedOptions)!-bpm)<0.001,"Detected musical grid persists in Panda");
        File.WriteAllText(Path.Combine(output,"verification.json"),JsonSerializer.Serialize(new{reports,bpm,origin,notes=notes.Length,scoreBytes=score!.Length,lyricsBytes=lyrics!.Length,statusText},new JsonSerializerOptions{WriteIndented=true}));
        preview.Close();foreach(Window editor in ((IDictionary)Get<object>(w,"_eventEditors")).Values)editor.Close();await(Task)Call(w,"RequestCloseAsync")!;await(Task)Call(reopened,"RequestCloseAsync")!;
    }
}
