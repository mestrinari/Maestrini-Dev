using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MaestriniDev.Windows;

// All word cells in a phrase share a chord lane, including the cells without a chord.
internal static class ChordLyricPresentation
{
    private static readonly Brush ChordText = new SolidColorBrush(Color.FromRgb(255, 211, 105));
    private static readonly Brush ChordBackground = new SolidColorBrush(Color.FromRgb(61, 46, 21));
    private static readonly Brush WordText = new SolidColorBrush(Color.FromRgb(226, 238, 255));
    private static readonly Brush WordBackground = new SolidColorBrush(Color.FromRgb(19, 38, 61));
    private static readonly Brush ActiveBackground = new SolidColorBrush(Color.FromRgb(32, 76, 117));
    internal static WrapPanel Row()
    {
        var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 10) }; Grid.SetIsSharedSizeScope(row, true); return row;
    }
    internal static FrameworkElement Legend()
    {
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        row.Children.Add(new TextBlock { Text = "ACORDES acima", Foreground = ChordText, FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(4) });
        row.Children.Add(new TextBlock { Text = "LETRA abaixo", Foreground = WordText, FontSize = 11, Margin = new Thickness(12, 4, 4, 4) }); return row;
    }
    internal static (Grid Cell, Button Lyric) Cell(string word, IEnumerable<(string Label, double Time)> chords, Action<double> seekChord, Action seekWord)
    {
        var cell = new Grid { Margin = new Thickness(2, 0, 2, 0) };
        cell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 34, SharedSizeGroup = "ChordLane" });
        cell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 32, SharedSizeGroup = "LyricLane" });
        var harmony = new WrapPanel { MinHeight = 34, VerticalAlignment = VerticalAlignment.Bottom }; cell.Children.Add(harmony);
        foreach (var chord in chords)
        {
            var button = new Button { Content = chord.Label, Foreground = ChordText, Background = ChordBackground, BorderBrush = ChordText, BorderThickness = new Thickness(0, 0, 0, 1),
                FontFamily = new FontFamily("Consolas"), FontSize = 13, FontWeight = FontWeights.Bold, Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(0, 2, 3, 4), MinHeight = 25,
                ToolTip = $"Acorde {chord.Label} · {chord.Time:0.00} s" };
            button.Click += (_, _) => seekChord(chord.Time); harmony.Children.Add(button);
        }
        var lyric = new Button { Content = word, Foreground = WordText, Background = WordBackground, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 2), FontSize = 17, MinHeight = 32,
            FontWeight = FontWeights.Medium, Padding = new Thickness(5, 3, 5, 3), Margin = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Tag = false };
        lyric.Click += (_, _) => seekWord(); Grid.SetRow(lyric, 1); cell.Children.Add(lyric); return (cell, lyric);
    }
    internal static void Highlight(Button lyric, bool active)
    {
        if (lyric.Tag is bool previous && previous == active) return; lyric.Tag = active;
        lyric.Foreground = WordText;
        lyric.Background = active ? ActiveBackground : WordBackground; lyric.BorderBrush = active ? Brushes.DeepSkyBlue : Brushes.Transparent;
    }
}
