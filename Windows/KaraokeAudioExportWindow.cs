using System.Windows;
using System.Windows.Controls;

namespace MaestriniDev.Windows;

internal sealed class KaraokeAudioExportWindow : Window
{
    private readonly List<CheckBox> _tracks = [];
    private readonly ComboBox _format = new() { ItemsSource = new[] { "MP3", "WAV (24 bits)" }, SelectedIndex = 0, Margin = new Thickness(0, 6, 0, 12) };
    private readonly CheckBox _levels = new() { Content = "Aplicar volumes, panorama e master da mesa", IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
    private readonly CheckBox _normalize = new() { Content = "Normalizar pico em -1 dBFS", IsChecked = true, Margin = new Thickness(0, 4, 0, 12) };
    internal int[] SelectedTracks => _tracks.Select((box, i) => (box, i)).Where(x => x.box.IsChecked == true).Select(x => x.i).ToArray();
    internal string Extension => _format.SelectedIndex == 0 ? ".mp3" : ".wav";
    internal bool ApplyLevels => _levels.IsChecked == true;
    internal bool Normalize => _normalize.IsChecked == true;

    internal KaraokeAudioExportWindow(IEnumerable<string> tracks, bool combine)
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml", UriKind.Relative) });
        Style = (Style)Resources["NativeWindowStyle"];
        Title = combine ? "Combinar faixas de áudio" : "Exportar faixas de áudio";
        Width = 500; Height = 550; MinWidth = 420; MinHeight = 430;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new Thickness(20) };
        Content = root;
        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        footer.Children.Add(_format);
        footer.Children.Add(_levels);
        footer.Children.Add(_normalize);
        footer.Children.Add(new TextBlock
        {
            Text = "Preserva cortes, fades e deslocamentos. As faixas marcadas serão incluídas mesmo se estiverem mudas ou desativadas na mesa.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12)
        });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancelar", IsCancel = true, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
        var accept = new Button { Content = "Escolher destino…", IsDefault = true, Padding = new Thickness(12, 6, 12, 6) };
        accept.Click += (_, _) => { if (SelectedTracks.Length > 0) DialogResult = true; };
        actions.Children.Add(cancel); actions.Children.Add(accept); footer.Children.Add(actions);
        var header = new TextBlock
        {
            Text = combine ? "Marque as faixas para somar em um único arquivo (ex.: piano + baixo)." : "Marque as faixas para salvar um arquivo por instrumento.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12)
        };
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        var list = new StackPanel();
        var i = 0;
        foreach (var name in tracks)
        {
            var box = new CheckBox { Content = $"{++i}. {name}", IsChecked = !combine, Margin = new Thickness(0, 5, 0, 5) };
            box.Checked += (_, _) => accept.IsEnabled = SelectedTracks.Length > 0;
            box.Unchecked += (_, _) => accept.IsEnabled = SelectedTracks.Length > 0;
            _tracks.Add(box); list.Children.Add(box);
        }
        accept.IsEnabled = SelectedTracks.Length > 0;
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
    }
}
