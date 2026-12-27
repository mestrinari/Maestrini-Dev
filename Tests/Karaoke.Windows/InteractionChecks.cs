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
        settingsWindow.Show();
        var combos=FindVisualChildren<ComboBox>(settingsWindow).ToArray();
        var instrumentCombo=combos.First(c=>c.Items.Cast<object>().Any(i=>i?.ToString()=="piano_transcription"));
        var applyButton=FindVisualChildren<Button>(settingsWindow).First(b=>b.Content?.ToString()=="Aplicar configurações");
        var pianoStatusBlock=FindVisualChildren<TextBlock>(settingsWindow).First(t=>t.Name=="PianoPreflightStatus");
        instrumentCombo.SelectedItem="piano_transcription";
        applyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        settingsWindow.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);
        Check(settingsWindow.DialogResult is null && pianoStatusBlock.Text.Contains("audio-piano"),
            "Piano preflight blocks applying unavailable piano_transcription and surfaces audio-piano diagnostic");
        instrumentCombo.SelectedItem="basic_pitch";
        applyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        settingsWindow.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);
        Check(settingsWindow.IsLoaded==false||settingsWindow.DialogResult==true||((KaraokeDetectionSettings)settingsType.GetProperty("Result",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)!.GetValue(settingsWindow)!).InstrumentNoteEngine=="basic_pitch",
            "Basic Pitch can still be applied when piano motor is unavailable");
        if(settingsWindow.IsLoaded)settingsWindow.Close();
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
