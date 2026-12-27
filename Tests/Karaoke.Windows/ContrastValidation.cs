using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
internal static class ContrastValidation
{
    internal static int Run()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var w=new Window{Title="Panda · Verificação de contraste",Width=1080,Height=800};
        w.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml",UriKind.Relative)});
        w.Style=(Style)w.Resources["NativeWindowStyle"];
        var root=new StackPanel{Margin=new Thickness(20)};w.Content=root;
        root.Children.Add(new TextBlock{Text="Panda · Contraste de textos e controles",FontSize=22});
        root.Children.Add(new CheckBox{Content="Analisar todos os instrumentos",IsChecked=true});
        root.Children.Add(new CheckBox{Content="Etapa em execução · controle desabilitado",IsEnabled=false,IsChecked=true});
        root.Children.Add(new RadioButton{Content="Precisão alta",IsChecked=true});
        var combo=new ComboBox{ItemsSource=new[]{"SwiftF0 · voz","Basic Pitch · notas","Chordino · acordes"},SelectedIndex=0,Width=300,HorizontalAlignment=HorizontalAlignment.Left};root.Children.Add(combo);
        root.Children.Add(new TextBox{Text="Resumo e registro das análises: texto claro em fundo escuro.",IsReadOnly=true});
        var tabs=new TabControl{Height=90};tabs.Items.Add(new TabItem{Header=new TextBlock{Text="Notas e sílabas"},Content=new TextBlock{Text="Conteúdo da aba · leitura revisada"}});tabs.Items.Add(new TabItem{Header="Acordes"});root.Children.Add(tabs);
        root.Children.Add(new Expander{Header="Forma de onda e notas",IsExpanded=true,Content=new TextBlock{Text="Notas, acordes e batidas sincronizados."}});
        var grid=new DataGrid{AutoGenerateColumns=true,ItemsSource=new[]{new{Nota="F4",Inicio=0.1,Revisado=true},new{Nota="G4",Inicio=0.4,Revisado=false}},Height=120,AlternationCount=2};root.Children.Add(grid);grid.SelectedIndex=0;
        root.Children.Add(new ListBox{ItemsSource=new[]{"Trilha: piano","Trilha: voz"},SelectedIndex=0,Height=70});
        root.Children.Add(new Button{Content="Analisar música inteira",HorizontalAlignment=HorizontalAlignment.Left});
        var disabled=new Button{Content="Aguardando análise",IsEnabled=false,HorizontalAlignment=HorizontalAlignment.Left};root.Children.Add(disabled);
        w.Show();w.UpdateLayout();
        var issues=Scan(w);var path=Path.Combine(AppContext.BaseDirectory,"contrast-report.json");File.WriteAllText(path,JsonSerializer.Serialize(issues,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine("CONTRAST "+path+" issues="+issues.Count);
        if(Environment.GetEnvironmentVariable("PANDA_KEEP_VALIDATION_OPEN")=="1")
        {
            w.Closed+=(_,_)=>app.Shutdown();var timer=new DispatcherTimer{Interval=TimeSpan.FromMinutes(6)};timer.Tick+=(_,_)=>app.Shutdown();timer.Start();app.Run();
        }
        else{w.Close();app.Shutdown();}
        return issues.Count==0?0:1;
    }
    internal static List<object> Scan(DependencyObject root)
    {
        var issues=new List<object>();
        double L(Color c){double V(byte b){var s=b/255.0;return s<=0.04045?s/12.92:Math.Pow((s+0.055)/1.055,2.4);}return 0.2126*V(c.R)+0.7152*V(c.G)+0.0722*V(c.B);}
        SolidColorBrush? Background(DependencyObject? d)
        {
            while(d is not null)
            {
                // Inspect painted template borders/panels, not an unused default Control.Background.
                var b=d switch{Border border=>border.Background,Panel panel=>panel.Background,ComboBox combo=>combo.Background,Window window=>window.Background,_=>null};
                if(b is SolidColorBrush {Color.A:255} solid)return solid;
                if(b is GradientBrush gradient && gradient.GradientStops.Count>0 && gradient.GradientStops.All(stop=>stop.Color.A==255))
                {var stops=gradient.GradientStops;return new SolidColorBrush(Color.FromRgb((byte)stops.Average(s=>s.Color.R),(byte)stops.Average(s=>s.Color.G),(byte)stops.Average(s=>s.Color.B)));}
                d=VisualTreeHelper.GetParent(d);
            }
            return null;
        }
        void Walk(DependencyObject d)
        {
            if(d is TextBlock{IsVisible:true,Foreground:SolidColorBrush fg} t && !string.IsNullOrWhiteSpace(t.Text)&&Background(d) is {} bg)
            {
                var ratio=(Math.Max(L(fg.Color),L(bg.Color))+0.05)/(Math.Min(L(fg.Color),L(bg.Color))+0.05);
                if(ratio<4.5)issues.Add(new{text=t.Text.Length>100?t.Text[..100]:t.Text,foreground=fg.Color.ToString(),background=bg.Color.ToString(),ratio});
            }
            for(var i=0;i<VisualTreeHelper.GetChildrenCount(d);i++)Walk(VisualTreeHelper.GetChild(d,i));
        }
        Walk(root);return issues;
    }
}
