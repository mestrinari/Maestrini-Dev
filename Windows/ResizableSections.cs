using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace MaestriniDev.Windows;

internal static class ResizableSections
{
    internal static double? Height(Expander expander) => expander.Content is Grid grid && double.IsFinite(grid.Height) ? grid.Height : null;
    internal static void RestoreHeight(Expander expander, double height)
    { if (expander.Content is Grid grid && double.IsFinite(height)) grid.Height = Math.Clamp(height, 65, 1800); }

    internal static Expander Wrap(string title, FrameworkElement content, double height, bool expanded = true)
    {
        var expander = new Expander { Header = title, IsExpanded = expanded, Margin = new Thickness(0, 3, 0, 3) };
        var body = new Grid { Height = height, MinHeight = 65, ClipToBounds = true };
        body.RowDefinitions.Add(new RowDefinition()); body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
        content.Height = double.NaN;
        body.Children.Add(content);
        var thumb = new Thumb { Height = 6, Background = new SolidColorBrush(Color.FromRgb(53, 73, 101)), Cursor = Cursors.SizeNS,
            ToolTip = "Arraste para ajustar a altura. O conteúdo é atualizado ao soltar." };
        Grid.SetRow(thumb, 1); body.Children.Add(thumb);
        double proposed = height;
        var preview = new ToolTip { PlacementTarget = thumb, StaysOpen = true };
        thumb.DragStarted += (_, _) => { proposed = body.ActualHeight; preview.IsOpen = true; };
        thumb.DragDelta += (_, e) => { proposed = Math.Clamp(proposed + e.VerticalChange, 65, 1800); preview.Content = $"Altura: {proposed:0} px"; };
        thumb.DragCompleted += (_, e) => { preview.IsOpen = false; if (!e.Canceled) body.Height = proposed; };
        expander.Content = body; return expander;
    }
    internal static void Enable(Expander expander, double height)
    {
        if (expander.Content is not FrameworkElement content || content.Tag is SectionMarker) return;
        expander.Content = null;
        var wrapped = Wrap(expander.Header?.ToString() ?? "Painel", content, height, expander.IsExpanded);
        var body = (FrameworkElement)wrapped.Content; wrapped.Content = null; body.Tag = new SectionMarker();
        expander.Content = body;
    }
    private sealed class SectionMarker;
}
