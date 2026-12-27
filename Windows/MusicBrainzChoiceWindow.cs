using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MaestriniDev.Windows;

internal sealed class MusicBrainzChoiceWindow<T> : Window where T : class
{
    private readonly ListBox _items;
    internal T? Selected => _items.SelectedItem as T;

    internal MusicBrainzChoiceWindow(string title, string explanation, IReadOnlyList<T> items)
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml", UriKind.Relative) });
        Style = (Style)Resources["NativeWindowStyle"];
        Title = title; Width = 760; Height = 440; MinWidth = 550; MinHeight = 330;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new Thickness(18) }; Content = root;
        var heading = new TextBlock { Text = explanation, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(heading, Dock.Top); root.Children.Add(heading);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom); root.Children.Add(actions);
        var cancel = new Button { Content = "Cancelar", IsCancel = true, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
        var accept = new Button { Content = "Usar seleção", IsDefault = true, IsEnabled = false, Padding = new Thickness(12, 6, 12, 6) };
        actions.Children.Add(cancel); actions.Children.Add(accept);
        _items = new ListBox { ItemsSource = items, DisplayMemberPath = "Display", HorizontalContentAlignment = HorizontalAlignment.Stretch };
        ScrollViewer.SetHorizontalScrollBarVisibility(_items, ScrollBarVisibility.Auto);
        root.Children.Add(_items);
        _items.SelectionChanged += (_, _) => accept.IsEnabled = Selected is not null;
        accept.Click += (_, _) => { if (Selected is not null) DialogResult = true; };
        _items.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && Selected is not null && e.OriginalSource is DependencyObject source
                && ItemsControl.ContainerFromElement(_items, source) is ListBoxItem) DialogResult = true;
        };
    }
}
