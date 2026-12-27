using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Windows;

internal static class RealModelValidation
{
    private static readonly Type Mixer=typeof(StemMixerWindow);
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    private static object? Call(object obj,string name,params object?[] args)=>Mixer.GetMethod(name,Flags)!.Invoke(obj,args);
    private static T Get<T>(object obj,string name)=>(T)Mixer.GetField(name,Flags)!.GetValue(obj)!;
    internal static int Run(string package,string output)
    {
        Directory.CreateDirectory(output);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var job=RunAsync(package,output);
        while(!job.IsCompleted){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,()=>frame.Continue=false);Dispatcher.PushFrame(frame);}
        try{job.GetAwaiter().GetResult();return 0;}catch(Exception error){File.WriteAllText(Path.Combine(output,"fatal.txt"),error.ToString());Console.Error.WriteLine(error);return 1;}
        finally{app.Shutdown();}
    }
    private static async Task RunAsync(string package,string output)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(80));var token=timeout.Token;
        var storeField=Mixer.GetField("_workspaceStore",BindingFlags.Static|BindingFlags.NonPublic)!;
        storeField.SetValue(null,Activator.CreateInstance(storeField.FieldType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[Path.Combine(output,"workspace")],null));
        var window=new KaraokeWindow{Title="Panda · Validação real dos modelos",Width=1350,Height=950,MinHeight=600};
        window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Console.WriteLine("HEALTH music start "+DateTimeOffset.Now);
        var health=await WslMusicAnalysisService.RunHealthCheckAsync(token);File.WriteAllText(Path.Combine(output,"music-health.json"),JsonSerializer.Serialize(health));Console.WriteLine("HEALTH music "+JsonSerializer.Serialize(health));
        var lyricsHealth=await WslLyricsService.RunHealthCheckAsync(token);File.WriteAllText(Path.Combine(output,"lyrics-health.json"),JsonSerializer.Serialize(lyricsHealth));Console.WriteLine("HEALTH lyrics "+JsonSerializer.Serialize(lyricsHealth));
        await (Task)Call(window,"ImportKaraokePackageAsync",package)!;
        Console.WriteLine("IMPORT "+((TextBlock)window.FindName("KaraokeStatusText")).Text);
        window.MinHeight=600;window.Height=950;
        if(Get<Array>(window,"_rows").Length==0)throw new InvalidOperationException("Import did not load tracks: "+((TextBlock)window.FindName("KaraokeStatusText")).Text);
        window.Show();
        var rows=Get<Array>(window,"_rows");var vocals=Get<int>(window,"_vocalsTrackIndex");
        var row=rows.GetValue(vocals)!;var track=row.GetType().GetProperty("Track")!.GetValue(row)!;
        var voiceId=(string)track.GetType().GetProperty("Id")!.GetValue(track)!;
        var voiceReview=new TrackEventReview{TrackId=voiceId,TimeBase="source",Edited=true,Events=[new(){Id="live-manual-note",Kind="note",Label="F4",Start=0.1,End=0.3,Reviewed=true,LyricText="controle"}]};
        var chordReview=new TrackEventReview{TrackId="master",TimeBase="timeline",Edited=true,Events=[new(){Id="live-manual-chord",Kind="chord",Label="F#m",Start=0,End=1,Reviewed=true}]};
        Call(window,"CommitEventReview",voiceReview);Call(window,"CommitEventReview",chordReview);
        Call(window,"OpenEventReview",voiceId,null,"live-manual-note");
        // Run recognition on the whole supplied vocal audio instead of accepting the imported transcription cache.
        Mixer.GetField("_karaokeDoc",Flags)!.SetValue(window,null);
        Mixer.GetField("_maestroSummary",Flags)!.SetValue(window,null);
        var generation=Get<int>(window,"_packageLoadGeneration");
        var steps=((IEnumerable)Call(window,"BuildFullAnalysisSteps",true,true,true,true,true,true,generation)!).Cast<object>().ToArray();
        var report=new List<object>();bool correctedLyrics=false;string? lyricCheck=null;
        foreach(var step in steps)
        {
            token.ThrowIfCancellationRequested();var name=(string)step.GetType().GetProperty("Name")!.GetValue(step)!;
            Console.WriteLine("START "+name+" "+DateTimeOffset.Now);var watch=Stopwatch.StartNew();
            try
            {
                var run=step.GetType().GetProperty("Run")!.GetValue(step) as Delegate;
                var task=(Task<string>)run!.DynamicInvoke(token)!;var message=await task;
                Console.WriteLine("OK "+name+" "+watch.Elapsed+" "+message);report.Add(new{name,completed=true,seconds=watch.Elapsed.TotalSeconds,message});
            }
            catch(Exception error){Console.WriteLine("FAILED "+name+" "+error);report.Add(new{name,completed=false,seconds=watch.Elapsed.TotalSeconds,error=error.ToString()});}
            if(!correctedLyrics&&Get<KaraokeLyricsDocument?>(window,"_karaokeDoc") is {} doc&&doc.Lines.Count>0)
            {
                var lines=doc.Lines.ToArray();var line=lines[0];var words=line.Words.ToArray();
                if(words.Length>0){words[0]=words[0] with{Text="revisão-manual"};lines[0]=line with{Words=words,Text=string.Join(" ",words.Select(w=>w.Text))};lyricCheck="revisão-manual";
                    Get<MusicReviewState>(window,"_eventReview").OriginalLyrics??=doc;Call(window,"ApplyKaraokeDocument",doc with{Lines=lines},"Correção manual de controle preservada.");correctedLyrics=true;}
            }
            var state=Get<MusicReviewState>(window,"_eventReview");
            if(state.Tracks[voiceId].Events.Single(e=>e.Id=="live-manual-note").Label!="F4"||state.Tracks["master"].Events.Single(e=>e.Id=="live-manual-chord").Label!="F#m")throw new InvalidOperationException("Manual corrections lost during "+name);
            File.WriteAllText(Path.Combine(output,"stages.json"),JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
            await Task.Delay(150,token);
        }
        Call(window,"RefreshFullAnalysisViews");
        var before=Get<MusicReviewState>(window,"_eventReview");var histories=Get<IDictionary>(window,"_instrumentHistory").Count;
        var pitchRuns=before.RawVoiceRuns.Count;var harmonyRuns=before.OriginalHarmonyRuns.Count;
        var summary=Get<object?>(window,"_maestroSummary");
        var ui=new{tracks=rows.Length,instrumentHistories=histories,rawVoiceRuns=pitchRuns,harmonyRuns,
            maestroVisible=((TextBlock)window.FindName("MaestroSummaryStyle")).Text.Length>0,
            chordsVisible=((ListBox)window.FindName("KaraokeChordList")).Items.Count>0,
            lyricsGenerated=correctedLyrics};
        File.WriteAllText(Path.Combine(output,"screen-state.json"),JsonSerializer.Serialize(ui));Console.WriteLine("UI "+JsonSerializer.Serialize(ui));
        var saved=Path.Combine(output,"validacao-real.panda");await (Task)Call(window,"WritePackageAsync",saved,true)!;
        var reopened=new KaraokeWindow{Width=1350,Height=950,MinHeight=600};reopened.Show();
        await (Task)Call(reopened,"ImportKaraokePackageAsync",saved)!;
        var after=Get<MusicReviewState>(reopened,"_eventReview");var docAfter=Get<KaraokeLyricsDocument?>(reopened,"_karaokeDoc");
        void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);Console.WriteLine("VERIFIED "+message);}
        Check(after.Tracks[voiceId].Events.Any(e=>e.Id=="live-manual-note"&&e.Label=="F4"&&e.Reviewed),"manual note round trip");
        Check(after.Tracks["master"].Events.Any(e=>e.Id=="live-manual-chord"&&e.Label=="F#m"&&e.Reviewed),"manual chord round trip");
        Check(lyricCheck is not null&&docAfter!.Lines[0].Words[0].Text==lyricCheck,"manual lyric round trip");
        Check(Get<IDictionary>(reopened,"_instrumentHistory").Count==histories&&histories==rows.Length,"all instrument histories round trip");
        Check(after.RawVoiceRuns.Count==pitchRuns&&pitchRuns>0,"raw voice round trip");
        Check(after.OriginalHarmonyRuns.Count==harmonyRuns&&harmonyRuns>0,"harmony history round trip");
        Check(Get<object?>(reopened,"_songParts") is not null,"structure round trip");
        Check(summary is not null&&Get<object?>(reopened,"_maestroSummary") is not null,"Maestro round trip");
        File.WriteAllText(Path.Combine(output,"verified.txt"),"Real full-song models ran; manual notes, chords, lyrics, histories, structure and Maestro survived package reload.");
        Console.WriteLine("COMPLETE "+saved);
        if(Environment.GetEnvironmentVariable("PANDA_KEEP_VALIDATION_OPEN")=="1"){Console.WriteLine("READY_FOR_VISUAL_REVIEW");await Task.Delay(TimeSpan.FromMinutes(12));}
        await (Task)Call(window,"RequestCloseAsync")!;await (Task)Call(reopened,"RequestCloseAsync")!;
    }
}
