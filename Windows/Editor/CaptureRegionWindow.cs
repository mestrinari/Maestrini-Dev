using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace MaestriniDev.Windows;

internal sealed class CaptureRegionWindow : Window
{
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    private readonly BitmapSource _source;
    private readonly Canvas _overlay = new();
    private Point? _start;
    public BitmapSource? Result { get; private set; }
    public CaptureRegionWindow(BitmapSource source, Rect bounds)
    {
        _source = source; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = false; Background = Brushes.Black; Cursor = Cursors.Cross;
        var grid = new Grid(); grid.Children.Add(new Image { Source = source, Stretch = Stretch.Fill }); grid.Children.Add(_overlay);
        grid.Children.Add(new TextBlock { Text = "Arraste para capturar uma região · Enter: tela inteira · Esc: cancelar", Foreground = Brushes.White, Background = Brushes.Black, Padding = new Thickness(16), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false }); Content = grid;
        SourceInitialized += (_, _) => SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), (int)bounds.X, (int)bounds.Y, (int)bounds.Width, (int)bounds.Height, 0x0040);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) DialogResult = false; if (e.Key == Key.Enter) { Result = _source; DialogResult = true; } };
        grid.MouseLeftButtonDown += (_, e) => { _start = e.GetPosition(grid); grid.CaptureMouse(); };
        grid.MouseMove += (_, e) =>
        {
            if (_start == null) return; var rect = new Rect(_start.Value, e.GetPosition(grid)); _overlay.Children.Clear();
            var outline = new Rectangle { Width = rect.Width, Height = rect.Height, Stroke = Brushes.DeepSkyBlue, StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(35, 0, 120, 255)) }; Canvas.SetLeft(outline, rect.X); Canvas.SetTop(outline, rect.Y); _overlay.Children.Add(outline);
        };
        grid.MouseLeftButtonUp += (_, e) =>
        {
            if (_start == null) return; grid.ReleaseMouseCapture(); var rect = new Rect(_start.Value, e.GetPosition(grid)); _start = null;
            int x = Math.Clamp((int)(rect.X * source.PixelWidth / grid.ActualWidth), 0, source.PixelWidth - 1), y = Math.Clamp((int)(rect.Y * source.PixelHeight / grid.ActualHeight), 0, source.PixelHeight - 1);
            int w = Math.Clamp((int)(rect.Width * source.PixelWidth / grid.ActualWidth), 1, source.PixelWidth - x), h = Math.Clamp((int)(rect.Height * source.PixelHeight / grid.ActualHeight), 1, source.PixelHeight - y);
            if (w < 2 || h < 2) return; Result = new CroppedBitmap(source, new Int32Rect(x, y, w, h)); Result.Freeze(); DialogResult = true;
        };
    }
}
