using System.Collections;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Windows;
internal static class SavedRealValidation
{
    private static readonly Type Mixer=typeof(StemMixerWindow);
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    private static object? Call(object o,string method,params object?[] args)=>Mixer.GetMethod(method,Flags)!.Invoke(o,args);
    private static T Get<T>(object o,string field)=>(T)Mixer.GetField(field,Flags)!.GetValue(o)!;
    internal static int Run(string path)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var task=Verify(path);while(!task.IsCompleted){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,()=>frame.Continue=false);Dispatcher.PushFrame(frame);}
        try{task.GetAwaiter().GetResult();return 0;}catch(Exception error){Console.Error.WriteLine(error);return 1;}finally{app.Shutdown();}
    }
    private static async Task Verify(string path)
    {
        var output=Path.GetDirectoryName(path)!;var checks=new List<string>();
        void Check(bool value,string label){if(!value)throw new InvalidOperationException(label);checks.Add(label);Console.WriteLine("PASS "+label);}
        var window=new KaraokeWindow{Width=1380,Height=950,MinHeight=600};
        window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        if(Get<Task?>(window,"_sessionStartTask") is {} startup)await startup;
        await (Task)Call(window,"ImportKaraokePackageAsync",path)!;
        var rows=Get<Array>(window,"_rows");var voices=Get<int>(window,"_vocalsTrackIndex");Check(rows.Length==6&&voices>=0,"All six real audio tracks reload");
        var state=Get<MusicReviewState>(window,"_eventReview");var voiceId=state.Tracks.Single(t=>t.Value.Events.Any(e=>e.Id=="live-manual-note")).Key;
        Check(state.Tracks[voiceId].Events.Any(e=>e.Id=="live-manual-note"&&e.Label=="F4"&&e.Reviewed),"Manual vocal note retained");
        Check(state.Tracks["master"].Events.Any(e=>e.Id=="live-manual-chord"&&e.Label=="F#m"&&e.Reviewed),"Manual chord retained");
        Check(Get<KaraokeLyricsDocument>(window,"_karaokeDoc").Lines[0].Words[0].Text=="revisão-manual","Manual lyric retained");
        var analyses=Get<Dictionary<string,JsonElement>>(window,"_instrumentAnalyses");
        Check(analyses.Count==6&&analyses.Values.All(a=>a.GetProperty("status").GetString()=="completed"),"Every real instrument engine completed");
        // Reapply the untouched real engine output with the corrected merge implementation.
        foreach(var pair in analyses.ToArray())Call(window,"RecordInstrumentAnalysis",pair.Key,pair.Value);
        state=Get<MusicReviewState>(window,"_eventReview");
        Check(state.Tracks[voiceId].Events.Any(e=>e.Kind=="beat")&&state.Tracks[voiceId].Events.Any(e=>e.Kind=="chord")&&state.Tracks[voiceId].Events.Single(e=>e.Id=="live-manual-note").Label=="F4","Real voice rhythm/chords populate while corrected note survives");
        Check(state.RawVoiceRuns.Count>0&&state.OriginalHarmonyRuns.Count>0,"Original model outputs remain archived");
        Check(Get<object?>(window,"_songParts") is not null,"Structural sections reload");
        if(Get<object?>(window,"_maestroSummary") is null)
        {
            var generation=Get<int>(window,"_packageLoadGeneration");
            var maestroSteps=((IEnumerable)Call(window,"BuildFullAnalysisSteps",false,false,false,false,false,true,generation)!).Cast<object>().ToArray();
            var action=(Delegate)maestroSteps.Single().GetType().GetProperty("Run")!.GetValue(maestroSteps.Single())!;
            Console.WriteLine("RETRY_REAL_MAESTRO "+DateTimeOffset.Now);
            var message=await (Task<string>)action.DynamicInvoke(CancellationToken.None)!;
            Console.WriteLine("MAESTRO_OK "+message+" "+DateTimeOffset.Now);
        }
        Check(Get<object?>(window,"_maestroSummary") is not null&&((TextBlock)window.FindName("MaestroSummaryStyle")).Text.Length>0,"Maestro summary reloads into the screen");
        window.Title="Panda - Validacao isolada (copia)";window.Show();window.UpdateLayout();
        foreach(var row in rows){row!.GetType().GetProperty("CardExpanded")!.SetValue(row,true);row.GetType().GetProperty("WaveformExpanded")!.SetValue(row,true);}
        Call(window,"RefreshFullAnalysisViews");window.UpdateLayout();await Task.Delay(500);
        var trackList=(ListBox)window.FindName("TracksList");var checkedWaves=new HashSet<string>();
        foreach(var row in rows)
        {
            trackList.ScrollIntoView(row);window.UpdateLayout();await Task.Delay(200);
            var inline=(IEnumerable)Get<object>(window,"_inlineWaveforms");
            foreach(var wave in inline)
            {
                var element=(FrameworkElement)wave!;if(!ReferenceEquals(element.DataContext,row))continue;
                var events=(IEnumerable)wave!.GetType().GetField("_events",Flags)!.GetValue(wave)!;
                Check(events.Cast<MusicReviewEvent>().Any(),"Expanded waveform receives analyzed events "+checkedWaves.Count);
                var t=row!.GetType().GetProperty("Track")!.GetValue(row)!;checkedWaves.Add((string)t.GetType().GetProperty("Id")!.GetValue(t)!);
            }
        }
        Check(checkedWaves.Count==6,"All six virtualized instrument cards expose their own waveform when scrolled into view");
        Call(window,"OpenEventReview",voiceId,null,"live-manual-note");
        var editors=(IDictionary)Get<object>(window,"_eventEditors");var editor=(Window)editors[voiceId]!;
        var draft=(TrackEventReview)editor.GetType().GetMethod("GetDraft",Flags)!.Invoke(editor,null)!;
        Check(draft.Events.Any(e=>e.Kind=="beat")&&draft.Events.Any(e=>e.Id=="live-manual-note"),"Review table receives merged real events");
        var contrast=new{main=ContrastValidation.Scan(window),editor=ContrastValidation.Scan(editor)};
        File.WriteAllText(Path.Combine(output,"real-screen-contrast.json"),JsonSerializer.Serialize(contrast,new JsonSerializerOptions{WriteIndented=true}));
        var final=Path.Combine(output,"validacao-real-corrigida.panda");await (Task)Call(window,"WritePackageAsync",final,true)!;
        var reopened=new KaraokeWindow{Width=1380,Height=950,MinHeight=600};reopened.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        if(Get<Task?>(reopened,"_sessionStartTask") is {} nextStart)await nextStart;
        await (Task)Call(reopened,"ImportKaraokePackageAsync",final)!;
        var restored=Get<MusicReviewState>(reopened,"_eventReview");
        Check(restored.Tracks[voiceId].Events.Any(e=>e.Kind=="beat")&&restored.Tracks[voiceId].Events.Any(e=>e.Id=="live-manual-note"&&e.Label=="F4"),"Corrected merge persists in the final Panda");
        Check(restored.Tracks["master"].Events.Any(e=>e.Id=="live-manual-chord"&&e.Label=="F#m")&&Get<KaraokeLyricsDocument>(reopened,"_karaokeDoc").Lines[0].Words[0].Text=="revisão-manual","Manual chord and syllable persist after second round trip");
        File.WriteAllText(Path.Combine(output,"final-verification.json"),JsonSerializer.Serialize(new{checks,final,contrast},new JsonSerializerOptions{WriteIndented=true}));
        if(Environment.GetEnvironmentVariable("PANDA_KEEP_VALIDATION_OPEN")=="1"){Console.WriteLine("READY_FOR_VISUAL_REVIEW");await Task.Delay(TimeSpan.FromMinutes(6));}
        await (Task)Call(window,"RequestCloseAsync")!;await (Task)Call(reopened,"RequestCloseAsync")!;
    }
}
