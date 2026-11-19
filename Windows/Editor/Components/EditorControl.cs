using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MaestriniDev.Windows.Editor.Components;

public class EditorControl : UserControl
{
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
        if (FloatingCanvas != null) FloatingCanvas.HandleSurfaceLostCapture(e);
        else Editor?.Surface_LostCapture(sender, e);
    }

    protected void Viewport_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (FloatingCanvas != null) FloatingCanvas.HandleViewportSizeChanged(e);
        else Editor?.Viewport_SizeChanged(sender, e);
    }

    protected void Panel_Down(object sender, MouseButtonEventArgs e) => Editor?.Panel_Down(sender, e);
    protected void Panel_Move(object sender, MouseEventArgs e) => Editor?.Panel_Move(sender, e);
    protected void Panel_Drop(object sender, DragEventArgs e) => Editor?.Panel_Drop(sender, e);
}
