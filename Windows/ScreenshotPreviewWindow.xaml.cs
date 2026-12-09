using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MaestriniDev.Windows;

public partial class ScreenshotPreviewWindow : Window
{
    private readonly BitmapSource _bitmap;
    private readonly Action<BitmapSource> _onEdit;
    private readonly Action<BitmapSource> _onCopy;
    private readonly Action<BitmapSource> _onSave;
    private readonly DispatcherTimer _autoCloseTimer;

    public ScreenshotPreviewWindow(
        BitmapSource bitmap,
        string sourceLabel,
        int durationSeconds,
        Action<BitmapSource> onEdit,
        Action<BitmapSource> onCopy,
        Action<BitmapSource> onSave)
    {
        InitializeComponent();

        _bitmap = bitmap;
        _onEdit = onEdit;
        _onCopy = onCopy;
        _onSave = onSave;

        PreviewImage.Source = bitmap;
        SourceLabelText.Text = string.IsNullOrWhiteSpace(sourceLabel) ? "Captura de Tela" : sourceLabel;
        DimensionsText.Text = $"{bitmap.PixelWidth} × {bitmap.PixelHeight} px";

        _autoCloseTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Math.Clamp(durationSeconds, 2, 30))
        };
        _autoCloseTimer.Tick += (_, _) =>
        {
            _autoCloseTimer.Stop();
            Close();
        };

        Loaded += (_, _) =>
        {
            PositionBottomRight();
            _autoCloseTimer.Start();
        };
        MouseEnter += (_, _) => _autoCloseTimer.Stop();
        MouseLeave += (_, _) => _autoCloseTimer.Start();
        Closed += (_, _) => _autoCloseTimer.Stop();
    }

    private void PositionBottomRight()
    {
        var workArea = SystemParameters.WorkArea;
        Left = Math.Max(workArea.Left, workArea.Right - ActualWidth - 12);
        Top = Math.Max(workArea.Top, workArea.Bottom - ActualHeight - 12);
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        _autoCloseTimer.Stop();
        Close();
        _onEdit(_bitmap);
    }

    private void Preview_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        Edit_Click(sender, e);
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        _onCopy(_bitmap);
        DimensionsText.Text = "Copiado para a área de transferência";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _onSave(_bitmap);
        DimensionsText.Text = "Salvo em Capturas de tela";
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        _autoCloseTimer.Stop();
        Close();
    }
}

