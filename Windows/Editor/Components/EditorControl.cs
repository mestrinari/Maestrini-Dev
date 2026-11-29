using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Automation;

namespace MaestriniDev.Windows.Editor.Components;

public class EditorControl : UserControl
{
    private static ResourceDictionary? _sharedEditorTheme;
    private bool _resizeChromeInstalled;

    public EditorControl()
    {
        EnsureEditorTheme();
        Loaded += (_, _) => InstallResizeChrome();
    }

    private void EnsureEditorTheme()
    {
        if (TryFindResource("EditorCardStyle") != null) return;
        _sharedEditorTheme ??= (ResourceDictionary)Application.LoadComponent(
            new Uri("/Maestrini Dev;component/resources/imageeditortheme.xaml", UriKind.Relative));
        if (Application.Current != null)
            Application.Current.Resources.MergedDictionaries.Add(_sharedEditorTheme);
        else
            Resources.MergedDictionaries.Add(_sharedEditorTheme);
    }

    private bool IsResizablePropertyCard =>
        this is not (EditorToolbar or EditorFooter or EditorCanvas or EditorSteps or EditorTools or EditorSidebar);

    private void InstallResizeChrome()
    {
        if (_resizeChromeInstalled || !IsResizablePropertyCard || Content is not Border card) return;
        _resizeChromeInstalled = true;
        Content = null;
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition());
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (this is EditorCanvas)
            layout.Children.Add(card);
        else
            layout.Children.Add(new ScrollViewer
            {
                Content = card, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            });
        var grip = new Thumb
        {
            Height = 16, MinWidth = 40, HorizontalAlignment = HorizontalAlignment.Stretch,
            Cursor = Cursors.SizeNWSE, Focusable = true,
            Background = new SolidColorBrush(Color.FromRgb(35, 52, 75)),
            ToolTip = "Arraste para ajustar largura e altura. Duplo clique para restaurar. Setas também redimensionam."
        };
        AutomationProperties.SetName(grip, "Redimensionar painel");
        void Resize(double dx, double dy)
        {
            var available = (Parent as FrameworkElement)?.ActualWidth ?? 1600;
            Width = Math.Clamp(ActualWidth + dx, Math.Min(160, available), Math.Max(160, available));
            Height = Math.Clamp(ActualHeight + dy, this is EditorCanvas ? 180 : 64, 1800);
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
        }
        grip.DragDelta += (_, e) => Resize(e.HorizontalChange, e.VerticalChange);
        grip.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
            Resize(e.Key == Key.Left ? -16 : e.Key == Key.Right ? 16 : 0,
                e.Key == Key.Up ? -16 : e.Key == Key.Down ? 16 : 0);
            e.Handled = true;
        };
        grip.PreviewMouseDoubleClick += (_, e) =>
        {
            Width = Height = double.NaN;
            HorizontalAlignment = HorizontalAlignment.Stretch;
            VerticalAlignment = VerticalAlignment.Stretch;
            e.Handled = true;
        };
        Grid.SetRow(grip, 1);
        layout.Children.Add(grip);
        var label = new TextBlock
        {
            Text = "↘ Redimensionar", FontSize = 10, Foreground = Brushes.LightSteelBlue,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 6, 0),
            IsHitTestVisible = false
        };
        Grid.SetRow(label, 1);
        layout.Children.Add(label);
        Content = layout;
    }

    private MaestriniDev.Windows.Page1Window? Editor =>
        (Window.GetWindow(this) as MaestriniDev.Windows.Page1Window)
        ?? (Window.GetWindow(this) as MaestriniDev.Windows.FloatingCanvasWindow)?.GetEditor();

    private MaestriniDev.Windows.FloatingCanvasWindow? FloatingCanvas =>
        Window.GetWindow(this) as MaestriniDev.Windows.FloatingCanvasWindow;

    protected void Action_Click(object sender, RoutedEventArgs e)
    {
        if (FloatingCanvas != null) FloatingCanvas.Action_Click(sender, e);
        else Editor?.Action_Click(sender, e);
    }

    protected void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (Editor != null) Editor.Tool_Click(sender, e);
        else FloatingCanvas?.Tool_Click(sender, e);
    }

    protected void Steps_SelectionChanged(object sender, SelectionChangedEventArgs e) => Editor?.Steps_SelectionChanged(sender, e);
    protected void Items_SelectionChanged(object sender, SelectionChangedEventArgs e) => Editor?.Items_SelectionChanged(sender, e);
    protected void ItemStep_SelectionChanged(object sender, SelectionChangedEventArgs e) => Editor?.ItemStep_SelectionChanged(sender, e);
    protected void Overlay_Click(object sender, RoutedEventArgs e) => Editor?.Overlay_Click(sender, e);
    protected void PreviewOverlay_Click(object sender, RoutedEventArgs e) => Editor?.PreviewOverlay_Click(sender, e);

    protected void Surface_DragOver(object sender, DragEventArgs e)
    {
        if (FloatingCanvas != null) FloatingCanvas.HandleSurfaceDragOver(e);
        else Editor?.Surface_DragOver(sender, e);
    }

    protected void Surface_Drop(object sender, DragEventArgs e)
    {
        if (FloatingCanvas != null) FloatingCanvas.HandleSurfaceDrop(e);
        else Editor?.Surface_Drop(sender, e);
    }

    protected void Surface_Down(object sender, MouseButtonEventArgs e)
    {
        if (FloatingCanvas != null) FloatingCanvas.HandleSurfaceDown(e);
        else Editor?.Surface_Down(sender, e);
    }

    protected void Surface_Move(object sender, MouseEventArgs e)
    {
        if (FloatingCanvas != null) FloatingCanvas.HandleSurfaceMove(e);
        else Editor?.Surface_Move(sender, e);
    }

    protected void Surface_Up(object sender, MouseButtonEventArgs e)
    {
        if (FloatingCanvas != null) FloatingCanvas.HandleSurfaceUp(e);
        else Editor?.Surface_Up(sender, e);
    }

    protected void Surface_LostCapture(object sender, MouseEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender))
            return;

        if (FloatingCanvas != null) FloatingCanvas.HandleSurfaceLostCapture(e);
        else Editor?.Surface_LostCapture(sender, e);
    }

    protected void Viewport_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (FloatingCanvas != null) FloatingCanvas.HandleViewportSizeChanged(e);
        else Editor?.Viewport_SizeChanged(sender, e);
    }

    protected static void UpdateColorSwatch(Border swatch, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            swatch.Background = Brushes.Transparent;
            return;
        }
        try
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(text.Trim()));
            brush.Freeze();
            swatch.Background = brush;
        }
        catch
        {
            // Keep the previous swatch brush while the user is typing an incomplete hex code.
        }
    }

    protected void Panel_Down(object sender, MouseButtonEventArgs e) => Editor?.Panel_Down(sender, e);
    protected void Panel_Move(object sender, MouseEventArgs e) => Editor?.Panel_Move(sender, e);
    protected void Panel_Drop(object sender, DragEventArgs e) => Editor?.Panel_Drop(sender, e);
}
