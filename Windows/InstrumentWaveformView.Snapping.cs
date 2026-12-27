using System.Windows.Controls;
using System.Windows.Input;
using MaestriniDev.Services.MusicTutor;
namespace MaestriniDev.Windows;
public sealed partial class InstrumentWaveformView
{
    private readonly CheckBox _beatGrid=new(){Content="Linhas de batida",IsChecked=true,ToolTip="Grade visual independente dos eventos de batida e do zoom."};
    private readonly TextBlock _rhythmInfo=new(){FontSize=10,VerticalAlignment=System.Windows.VerticalAlignment.Center};
    private readonly CheckBox _snapRhythm=new(){Content="Encaixar no ritmo",IsChecked=true,ToolTip="Grade do BPM e limites de acordes. Alt: movimento livre."};
    private readonly CheckBox _snapLyrics=new(){Content="Encaixar voz/letra",IsChecked=true,ToolTip="Encaixa notas nos limites de palavras/sílabas e palavras nas notas. Alt: movimento livre."};
    private readonly ComboBox _snapDivision=new(){Width=85,ItemsSource=new[]{"1 tempo","½ tempo","¼ tempo","⅓ tempo"},SelectedIndex=2};
    private Func<(double Bpm,double Origin)>? _snapTiming;
    private (double Bpm,double Origin)? _gestureGrid;
    private double[]? _gestureLyrics;
    private void BeginSnapGesture(){_gestureGrid=_snapTiming?.Invoke()??(120,0);_gestureLyrics=_lyricTargets?.Invoke().ToArray();}
    private void EndSnapGesture(){_gestureGrid=null;_gestureLyrics=null;}
    private Func<IEnumerable<double>>? _lyricTargets;
    private Func<IEnumerable<(string Text,double Start,double End)>>? _syllableTargets;
    internal void ConfigureSyllables(Func<IEnumerable<(string Text,double Start,double End)>> targets){_syllableTargets=targets;Schedule();}
    internal void ConfigureSnap(Func<(double Bpm,double Origin)> timing,Func<IEnumerable<double>>? lyrics=null){_snapTiming=timing;_lyricTargets=lyrics;}
    private void DrawTimeRuler()
    {
        var grid=_snapTiming?.Invoke()??(120d,0d);var bpm=double.IsFinite(grid.Bpm)&&grid.Bpm>=20?grid.Bpm:120;
        _rhythmInfo.Text=$"{bpm:0.##} BPM";
        _snapRhythm.ToolTip=$"{bpm:0.##} BPM · referência {grid.Origin:0.###} s · Alt: arrastar livremente";
        var left=_scroll.HorizontalOffset;var right=left+Math.Max(400,_scroll.ViewportWidth);var secondsPerPixel=Duration/Math.Max(1,_plot.Width);
        var interval=new[]{0.1,0.25,0.5,1,2,5,10,30,60}.FirstOrDefault(s=>s/secondsPerPixel>=65,60);
        for(var t=Math.Ceiling(left*secondsPerPixel/interval)*interval;t<=Math.Min(Duration,right*secondsPerPixel);t+=interval)
        {
            var x=t/Duration*_plot.Width;
            var line=new System.Windows.Shapes.Line{X1=x,X2=x,Y1=18,Y2=_plot.Height,Stroke=System.Windows.Media.Brushes.SlateGray,Opacity=0.25,IsHitTestVisible=false};_plot.Children.Add(line);
            var label=new TextBlock{Text=TimeSpan.FromSeconds(t).ToString(@"mm\:ss\.f"),Foreground=System.Windows.Media.Brushes.White,FontSize=10,IsHitTestVisible=false};Canvas.SetLeft(label,x+2);Canvas.SetTop(label,1);_plot.Children.Add(label);
        }
        var beat=60/bpm;if(_beatGrid.IsChecked!=true)return;
        var stride=Math.Max(1,(int)Math.Ceiling(5*secondsPerPixel/beat));
        var first=(long)Math.Ceiling((left*secondsPerPixel-grid.Origin)/beat/stride)*stride;
        for(var i=first;grid.Origin+i*beat<=Math.Min(Duration,right*secondsPerPixel);i+=stride)
        {
            var t=grid.Origin+i*beat;if(t<0)continue;var x=t/Duration*_plot.Width;
            _plot.Children.Add(new System.Windows.Shapes.Line{X1=x,X2=x,Y1=18,Y2=_plot.Height,Stroke=System.Windows.Media.Brushes.DeepSkyBlue,Opacity=0.55,StrokeThickness=1,Tag="beat-grid",IsHitTestVisible=false});
        }
    }
    internal double SnapTime(string id,double time,bool bypass=false)
    {
        if(bypass||(Keyboard.Modifiers&ModifierKeys.Alt)!=0||!double.IsFinite(time))return time;
        var item=_events.FirstOrDefault(e=>e.Id==id);if(item is null)return time;
        var grid=_gestureGrid??_snapTiming?.Invoke()??(120d,0d);var bpm=grid.Bpm;
        var beat=double.IsFinite(bpm)&&bpm>=20&&bpm<=400?60/bpm:0.5;
        var tolerance=Math.Clamp(10*Duration/Math.Max(1,_plot.Width),0.025,Math.Min(0.2,beat/3));
        var targets=new List<double>();
        if(_snapLyrics.IsChecked==true&&item.Kind=="note")targets.AddRange(_gestureLyrics??_lyricTargets?.Invoke()??_events.Where(e=>e.Kind=="word").SelectMany(e=>new[]{e.Start,e.End}));
        if(_snapLyrics.IsChecked==true&&item.Kind=="word")targets.AddRange(_events.Where(e=>e.Kind=="note").SelectMany(e=>new[]{e.Start,e.End}));
        if(_snapRhythm.IsChecked==true&&item.Kind=="chord")targets.AddRange(_events.Where(e=>e.Kind=="chord"&&e.Id!=id).SelectMany(e=>new[]{e.Start,e.End}));
        var nearest=targets.Where(double.IsFinite).Select(t=>(double?)t).MinBy(t=>Math.Abs(t!.Value-time))??double.NaN;
        if(double.IsFinite(nearest)&&Math.Abs(nearest-time)<=tolerance)return Math.Max(0,nearest);
        if(_snapRhythm.IsChecked!=true)return time;
        var step=beat*new[]{1d,0.5,0.25,1d/3}[Math.Max(0,_snapDivision.SelectedIndex)];
        return Math.Max(0,grid.Origin+Math.Round((time-grid.Origin)/step,MidpointRounding.AwayFromZero)*step);
    }
}
