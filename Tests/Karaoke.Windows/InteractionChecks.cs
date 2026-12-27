using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Windows;
internal static class InteractionChecks
{
    const BindingFlags F=BindingFlags.NonPublic|BindingFlags.Instance;
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    internal static void Run()
    {
        var assembly=typeof(StemMixerWindow).Assembly;
        var box=new TextBox{Text="1.25"};NumericFieldKeyboard.SetStep(box,0.01);var window=new Window{Content=box,Width=200,Height=100};window.Show();box.Focus();
        var input=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window)!,0,Key.Up){RoutedEvent=Keyboard.PreviewKeyDownEvent};box.RaiseEvent(input);Check(box.Text=="1.26"&&input.Handled,"Up increments a numeric field by its configured precision");
        input=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window)!,0,Key.Down){RoutedEvent=Keyboard.PreviewKeyDownEvent};box.RaiseEvent(input);Check(box.Text=="1.25","Down decrements without floating point residue");
        box.Text="abc";box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window)!,0,Key.Up){RoutedEvent=Keyboard.PreviewKeyDownEvent});Check(box.Text=="abc","Arrow keys leave invalid and textual input untouched");window.Close();
        var graph=new InstrumentWaveformView();var type=typeof(InstrumentWaveformView);
        type.GetMethod("SetEvents",F)!.Invoke(graph,[new[]{new MusicReviewEvent{Id="n",Kind="note",Label="C4",Start=0,End=1},new MusicReviewEvent{Id="c",Kind="chord",Label="C",Start=1,End=2},new MusicReviewEvent{Id="other",Kind="chord",Label="G",Start=2.04,End=3}}]);
        type.GetMethod("ConfigureSnap",F)!.Invoke(graph,[new Func<(double,double)>(()=>(120,0.1)),new Func<IEnumerable<double>>(()=>new[]{0.43,0.68})]);
        double Snap(string id,double time,bool bypass=false)=>(double)type.GetMethod("SnapTime",F)!.Invoke(graph,[id,time,bypass])!;
        Check(Math.Abs(Snap("n",0.45)-0.43)<1e-9,"Dragging a voice note snaps to a timed lyric boundary");
        Check(Math.Abs(Snap("c",1.31)-1.35)<1e-9,"Chords snap to the BPM subdivision relative to the downbeat");
        Check(Math.Abs(Snap("c",2.03)-2.04)<1e-9,"Adjacent chord boundaries magnetically join without a gap");
        Check(Snap("n",0.45,true)==0.45,"Free movement bypasses both rhythm and lyric snapping");
        var state=type.GetMethod("CaptureView",F)!.Invoke(graph,null)!;var clone=JsonSerializer.Deserialize(JsonSerializer.Serialize(state),state.GetType())!;
        Check((bool)clone.GetType().GetProperty("SnapRhythm")!.GetValue(clone)!&&(bool)clone.GetType().GetProperty("SnapLyrics")!.GetValue(clone)!,"Snap preferences round trip in the persisted waveform layout");
        var plot=(Canvas)type.GetField("_plot",F)!.GetValue(graph)!;plot.Width=400;plot.Height=200;
        type.GetMethod("SetEvents",F)!.Invoke(graph,[new[]{new MusicReviewEvent{Id="long-wave",Kind="note",Label="C4",Start=0,End=180}}]);
        type.GetMethod("DrawTimeRuler",F)!.Invoke(graph,null);
        Check(plot.Children.OfType<System.Windows.Shapes.Line>().Any(l=>l.Tag as string=="beat-grid"),"Beat grid remains visible at full-song zoom instead of disappearing");
        var alignment=assembly.GetType("MaestriniDev.Services.MusicTutor.KaraokeSyllableAlignment")!;
        var word=new KaraokeWord("cantar",0,0.8,Syllables:new[]{new KaraokeSyllable("can",0,0.2,0,3),new KaraokeSyllable("tar",0.4,0.8,3,3)});
        var doc=new KaraokeLyricsDocument("1","pt","test","ctc",1,new[]{new KaraokeLine(0,0.8,"cantar",new[]{word})},Array.Empty<string>());
        var original=doc with{Lines=new[]{doc.Lines[0] with{Words=new[]{word with{Syllables=null}}}}};alignment.GetMethod("ValidateAugmentation",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[original,doc]);
        var bad=doc with{Lines=new[]{doc.Lines[0] with{Words=new[]{word with{Syllables=new[]{new KaraokeSyllable("can",0.2,0.2,0,3),new KaraokeSyllable("tar",0.4,0.8,3,3)}}}}}};
        var recovered=(KaraokeLyricsDocument)alignment.GetMethod("PrepareAugmentation",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[doc,bad])!;
        Check(recovered.Lines[0].Words[0].Syllables!.SequenceEqual(word.Syllables!)&&recovered.Warnings.Count>0,"A zero-duration syllable proposal preserves prior valid syllables instead of aborting the alignment");
        var note=new MusicReviewEvent{Kind="note",Label="C4",Start=0.45,End=0.65};var bound=(bool)alignment.GetMethod("Suggest",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[note,doc,0.45,0.65])!;
        Check(bound&&note.LyricScope=="syllable"&&note.LyricText=="tar"&&note.CharacterStart==3&&!note.Reviewed,"Audio-time syllable suggestions bind the correct character range and require review");
        var real=Path.Combine("bin","InteractionValidation","syllables-real");
        if(File.Exists(Path.Combine(real,"result.json")))
        {
            var source=JsonSerializer.Deserialize<KaraokeLyricsDocument>(File.ReadAllText(Path.Combine(real,"lyrics.json")))!;var result=JsonSerializer.Deserialize<KaraokeLyricsDocument>(File.ReadAllText(Path.Combine(real,"result.json")))!;
            alignment.GetMethod("ValidateAugmentation",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[source,result]);Check(result.Lines.Sum(l=>l.Words.Sum(w=>w.Syllables?.Count??0))>0,"Real installed CTC model aligns syllables and preserves every original word and timestamp");
        }

        // F12 UI: preflight do motor de piano em KaraokeDetectionSettingsWindow
        var settingsType=assembly.GetType("MaestriniDev.Windows.KaraokeDetectionSettingsWindow")!;
        var probeDelegate=new Func<CancellationToken,Task<(bool Available,string Message)>>(_=>Task.FromResult((false,"Motor de piano indisponível no WSL (venv audio-piano): falta piano_transcription_inference")));
        var settingsWindow=(Window)Activator.CreateInstance(settingsType,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public,null,[new KaraokeDetectionSettings(),probeDelegate],null)!;
        var blockedPiano=false;
        settingsWindow.Loaded+=(_,_)=>
        {
            var combos=FindVisualChildren<ComboBox>(settingsWindow).ToArray();
            var instrumentCombo=combos.First(c=>c.Items.Cast<object>().Any(i=>i?.ToString()=="piano_transcription"));
            var applyButton=FindVisualChildren<Button>(settingsWindow).First(b=>b.Content?.ToString()=="Aplicar configurações");
            var pianoStatusBlock=FindVisualChildren<TextBlock>(settingsWindow).First(t=>t.Name=="PianoPreflightStatus");
            instrumentCombo.SelectedItem="piano_transcription";
            applyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            settingsWindow.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);
            blockedPiano=settingsWindow.DialogResult is null && pianoStatusBlock.Text.Contains("audio-piano");
            instrumentCombo.SelectedItem="basic_pitch";
            applyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        var dialogResult=settingsWindow.ShowDialog();
        Check(blockedPiano,"Piano preflight blocks applying unavailable piano_transcription and surfaces audio-piano diagnostic");
        Check(dialogResult==true && ((KaraokeDetectionSettings)settingsType.GetProperty("Result",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)!.GetValue(settingsWindow)!).InstrumentNoteEngine=="basic_pitch",
            "Basic Pitch can still be applied when piano motor is unavailable");

        // Opções de melodia única + encaixe na letra em KaraokeDetectionSettingsWindow
        var monoSettingsWin=(Window)Activator.CreateInstance(settingsType,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public,null,[new KaraokeDetectionSettings(),probeDelegate],null)!;
        monoSettingsWin.Loaded+=(_,_)=>
        {
            FindVisualChildren<ComboBox>(monoSettingsWin).First(box=>box.Name=="AnalysisPresetBox").SelectedIndex=3;
            var fitCheck=FindVisualChildren<CheckBox>(monoSettingsWin).First(c=>c.Name=="VocalFitLyricsCheck");
            var monoCheck=FindVisualChildren<CheckBox>(monoSettingsWin).First(c=>c.Name=="VocalMonophonicCheck");
            fitCheck.IsChecked=false;
            monoCheck.IsChecked=false;
            fitCheck.IsChecked=true;
            Check(monoCheck.IsChecked==true,"Checking VocalFitLyricsCheck automatically enables VocalMonophonicCheck");
            FindVisualChildren<Button>(monoSettingsWin).First(b=>b.Content?.ToString()=="Aplicar configurações").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        var monoDialogOk=monoSettingsWin.ShowDialog()==true;
        var monoResult=(KaraokeDetectionSettings)settingsType.GetProperty("Result",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)!.GetValue(monoSettingsWin)!;
        Check(monoDialogOk && monoResult.VocalMonophonicNoOverlap && monoResult.FitVocalNotesToLyrics
            && monoResult.VocalMinHz == 140 && monoResult.VocalMaxHz == 1600 && monoResult.UseSecondaryVocalEngine,
            "Analysis precision dialog applies and persists the high voice preset with lyric fit");

        // Ferramenta de 1 clique no MusicEventReviewWindow + Desfazer
        var reviewType=assembly.GetType("MaestriniDev.Windows.MusicEventReviewWindow")!;
        var fitLyricsDoc=new KaraokeLyricsDocument("1.0","pt","test","ctc",2.0,[new KaraokeLine(0.0,1.0,"cantar",[new KaraokeWord("cantar",0.0,1.0)])],[]);
        var overlapReview=new TrackEventReview{TrackId="v1",TimeBase="source",Events=
        [
            new MusicReviewEvent{Id="n1",Kind="note",Label="C4",Midi=60,Start=0.0,End=1.0,Confidence=0.95},
            new MusicReviewEvent{Id="n2",Kind="note",Label="E4",Midi=64,Start=0.0,End=1.0,Confidence=0.45}
        ]};
        var reviewWin=(Window)Activator.CreateInstance(reviewType,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public,null,
            ["Voz",overlapReview,fitLyricsDoc,"{}",0d,(Func<double,double?>)(t=>t),(Func<string,Window,CancellationToken,Task<TrackEventReview?>>)((_,_,_)=>Task.FromResult<TrackEventReview?>(null)),Array.Empty<TrackEventReview>(),null,null,null],null)!;
        reviewWin.Show();
        var afterFitCount=(int)reviewType.GetMethod("ApplyMonophonicLyricFit",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(reviewWin,[true])!;
        var fittedDraft=(TrackEventReview)reviewType.GetMethod("GetDraft",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(reviewWin,null)!;
        Check(afterFitCount==1 && fittedDraft.Events.Count(e=>e.Kind=="note")==1 && fittedDraft.Events.Single(e=>e.Kind=="note").LyricText=="cantar",
            "MusicEventReviewWindow.ApplyMonophonicLyricFit removes simultaneous harmony and binds note to lyric");
        var voiceTable = (DataGrid)reviewType.GetField("_grid", F)!.GetValue(reviewWin)!;
        voiceTable.SelectedItem = voiceTable.Items.OfType<MusicReviewEvent>().Single();
        FindVisualChildren<Button>(reviewWin).First(button => Equals(button.Content, "+1 oitava"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var raised = ((TrackEventReview)reviewType.GetMethod("GetDraft", F)!.Invoke(reviewWin, null)!).Events.Single();
        Check(raised.Label == "C5" && raised.Midi == 72 && raised.LyricText == "cantar" && raised.Start == 0 && raised.End == 1,
            "Octave button shifts selected notes without changing timing or lyric links");
        reviewType.GetMethod("UndoEdit", F)!.Invoke(reviewWin, null);
        reviewType.GetMethod("UndoEdit",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(reviewWin,null);
        var undoneDraft=(TrackEventReview)reviewType.GetMethod("GetDraft",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(reviewWin,null)!;
        Check(undoneDraft.Events.Count(e=>e.Kind=="note")==2,"MusicEventReviewWindow UndoEdit restores original overlapping notes");
        reviewWin.Close();

        // Seleção manual de faixa vocal + object pooling do gráfico vocal
        var tempWavDir=Directory.CreateTempSubdirectory("panda-vocal-select-");
        try
        {
            var customWav=Path.Combine(tempWavDir.FullName,"estudio-take1.wav");
            using(var w=new NAudio.Wave.WaveFileWriter(customWav,new NAudio.Wave.WaveFormat(44100,16,1)))
                w.Write(new byte[44100*2],0,44100*2);
            var customSession=typeof(StemMixerWindow).GetMethod("CreateWavSession",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[new[]{customWav}])!;
            var customWin=(KaraokeWindow)Activator.CreateInstance(typeof(KaraokeWindow),BindingFlags.Instance|BindingFlags.NonPublic,null,[customSession],null)!;
            customWin.Show();
            customWin.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);
            typeof(StemMixerWindow).GetField("_packageLoading",F)!.SetValue(customWin,false);
            var vocalBox=(ComboBox)customWin.FindName("KaraokeVocalTrackBox");
            var recognizeBtn=(MenuItem)customWin.FindName("KaraokeRecognizeButton");
            var learnBtn=(Button)customWin.FindName("KaraokeLearnPitchButton");
            var vocalsIdxField=typeof(StemMixerWindow).GetField("_vocalsTrackIndex",F)!;
            Check((int)vocalsIdxField.GetValue(customWin)! == -1 && !recognizeBtn.IsEnabled && !learnBtn.IsEnabled,
                "WAV without vocal name starts in instrumental mode until a vocal track is chosen");
            vocalBox.SelectedValue=0;
            Check((int)vocalsIdxField.GetValue(customWin)! == 0 && recognizeBtn.IsEnabled && learnBtn.IsEnabled,
                "Selecting a track in KaraokeVocalTrackBox enables lyrics and pitch actions");
            vocalBox.SelectedValue=-1;
            Check((int)vocalsIdxField.GetValue(customWin)! == -1 && !recognizeBtn.IsEnabled,
                "Switching KaraokeVocalTrackBox back to None restores instrumental mode");

            vocalBox.SelectedValue=0;
            var pitchRef=new VocalPitchReference("1.0","test",2.0,0.1,
                Enumerable.Range(0,15).Select(i=>new VocalPitchPoint(i*0.1+0.05,220.0+i*5.0,57.0+i*0.3,0.9)).ToArray());
            typeof(StemMixerWindow).GetField("_vocalPitchRef",F)!.SetValue(customWin,pitchRef);
            typeof(StemMixerWindow).GetMethod("InvalidatePitchCanvas",F)!.Invoke(customWin,null);
            var pitchCanvas=(Canvas)customWin.FindName("KaraokePitchCanvas");
            pitchCanvas.Width=600;pitchCanvas.Height=260;
            customWin.UpdateLayout();
            var drawMethod=typeof(StemMixerWindow).GetMethod("DrawPitchCanvas",F)!;
            drawMethod.Invoke(customWin,[0.5d]);
            var countFirst=pitchCanvas.Children.Count;
            var firstCurve=pitchCanvas.Children.OfType<System.Windows.Shapes.Polyline>().FirstOrDefault();
            drawMethod.Invoke(customWin,[0.5d]);
            drawMethod.Invoke(customWin,[0.8d]);
            var secondCurve=pitchCanvas.Children.OfType<System.Windows.Shapes.Polyline>().FirstOrDefault();
            Check(countFirst>0 && pitchCanvas.Children.Count==countFirst && ReferenceEquals(firstCurve,secondCurve),
                "DrawPitchCanvas reuses pooled visual elements instead of clearing and reallocating every 33ms");
            customWin.Close();
            if(typeof(StemMixerWindow).GetField("_mixer",F)!.GetValue(customWin) is IDisposable disp)disp.Dispose();
        }
        finally{try{tempWavDir.Delete(recursive:true);}catch(IOException){}}

        // GC seguro de áudios órfãos do workspace
        var gcDir=Directory.CreateTempSubdirectory("panda-ws-gc-");
        try
        {
            var storeType=assembly.GetType("MaestriniDev.Services.MusicTutor.KaraokeWorkspaceStore")!;
            var store=Activator.CreateInstance(storeType,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public,null,[gcDir.FullName],null)!;
            var keepHex=new string('a',64);var orphanHex=new string('b',64);
            var keepDir=Directory.CreateDirectory(Path.Combine(gcDir.FullName,"audio",keepHex));
            var orphanDir=Directory.CreateDirectory(Path.Combine(gcDir.FullName,"audio",orphanHex));
            var keepWav=Path.Combine(keepDir.FullName,"source.wav");File.WriteAllBytes(keepWav,[1,2,3,4]);
            File.WriteAllBytes(Path.Combine(orphanDir.FullName,"source.wav"),[5,6,7,8]);
            File.WriteAllText(Path.Combine(gcDir.FullName,"workspace.json"),JsonSerializer.Serialize(new{version=1,tabs=new[]{new{session=new{tracks=new[]{new{path=keepWav}}}}}}));
            var pruned=(int)storeType.GetMethod("PruneUnreferencedAudio",F)!.Invoke(store,[TimeSpan.Zero])!;
            Check(pruned==1 && Directory.Exists(keepDir.FullName) && !Directory.Exists(orphanDir.FullName),
                "KaraokeWorkspaceStore.PruneUnreferencedAudio deletes orphaned audio hashes and keeps referenced ones");
        }
        finally{try{gcDir.Delete(recursive:true);}catch(IOException){}}
    }
    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
        {
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is T match)yield return match;
            foreach(var nested in FindVisualChildren<T>(child))yield return nested;
        }
    }
}
