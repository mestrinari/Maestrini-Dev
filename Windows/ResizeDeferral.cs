using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MaestriniDev.Windows;

// Freeze the content's layout during a native window resize; commit its new size once.
internal sealed class ResizeDeferral
{
    private static readonly DependencyProperty AttachedProperty = DependencyProperty.RegisterAttached("Deferral", typeof(ResizeDeferral), typeof(ResizeDeferral));
    private readonly Window _window;
    private HwndSource? _source;
    private FrameworkElement? _content;
    private double _width, _height;
    private Image? _preview;
    static ResizeDeferral()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, e) =>
        { if (sender is Window window && ReferenceEquals(e.OriginalSource, window)) Attach(window); }));
    }
    private HorizontalAlignment _horizontal;
    private VerticalAlignment _vertical;
    internal bool Active { get; private set; }
    internal static bool IsActive(Window? window) => window?.GetValue(AttachedProperty) is ResizeDeferral { Active: true };
    internal static void Attach(Window window)
    {
        if (window.GetValue(AttachedProperty) is ResizeDeferral) return;
        window.SetValue(AttachedProperty, new ResizeDeferral(window));
    }
    private ResizeDeferral(Window window)
    {
        _window = window;
        void Hook()
        {
            if (_source is not null) return;
            _source = PresentationSource.FromVisual(window) as HwndSource;
            _source?.AddHook(Message);
        }
        window.SourceInitialized += (_, _) => Hook(); window.Loaded += (_, _) => Hook();
        window.Closed += (_, _) => { _source?.RemoveHook(Message); End(); };
        Hook();
    }
    private IntPtr Message(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0231) Begin(); // WM_ENTERSIZEMOVE
        if (message == 0x0232) End();   // WM_EXITSIZEMOVE
        return IntPtr.Zero;
    }
    internal void Begin()
    {
        if (Active || _window.Content is not FrameworkElement content || content.ActualWidth <= 0 || content.ActualHeight <= 0) return;
        // Detach the expensive visual tree, rather than repeatedly measuring even a fixed-size tree.
        // The window resizes a static preview until WM_EXITSIZEMOVE.
        BitmapSource? bitmap = null;
        try
        {
            var scale = Math.Min(1, 1600 / Math.Max(content.ActualWidth, content.ActualHeight));
            var target = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(content.ActualWidth * scale)), Math.Max(1, (int)Math.Ceiling(content.ActualHeight * scale)), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            target.Render(content); target.Freeze(); bitmap = target;
        }
        catch (InvalidOperationException) { /* Fixed-size detached preview remains usable without a bitmap. */ }
        Active = true; _content = content; _width = content.Width; _height = content.Height;
        _horizontal = content.HorizontalAlignment; _vertical = content.VerticalAlignment;
        content.SetCurrentValue(FrameworkElement.WidthProperty, content.ActualWidth);
        content.SetCurrentValue(FrameworkElement.HeightProperty, content.ActualHeight);
        content.SetCurrentValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        content.SetCurrentValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
        _preview = new Image { Source = bitmap, Width = content.ActualWidth, Height = content.ActualHeight, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        _window.Content = _preview;
    }
    internal void End()
    {
        if (!Active) return;
        Active = false;
        if (_content is { } content)
        {
            content.SetCurrentValue(FrameworkElement.WidthProperty, _width); content.SetCurrentValue(FrameworkElement.HeightProperty, _height);
            content.SetCurrentValue(FrameworkElement.HorizontalAlignmentProperty, _horizontal); content.SetCurrentValue(FrameworkElement.VerticalAlignmentProperty, _vertical);
            if (ReferenceEquals(_window.Content, _preview)) _window.Content = content;
            content.InvalidateMeasure();
        }
        _content = null; _preview = null;
    }
}
