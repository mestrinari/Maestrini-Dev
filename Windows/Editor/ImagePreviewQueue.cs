using System;
using System.Windows.Threading;

namespace MaestriniDev.Windows;

internal sealed class ImagePreviewQueue : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly Action<bool> _paint;
    private bool _redrawContent;
    private bool _disposed;

    public ImagePreviewQueue(Dispatcher dispatcher, Action<bool> paint, TimeSpan? interval = null)
    {
        _paint = paint;
        _timer = new DispatcherTimer(DispatcherPriority.Render, dispatcher)
        {
            Interval = interval ?? TimeSpan.FromMilliseconds(16)
        };
        _timer.Tick += Paint;
    }

    public void Request(bool redrawContent)
    {
        if (_disposed)
            return;

        _redrawContent |= redrawContent;
        if (!_timer.IsEnabled)
            _timer.Start();
    }

    public void Cancel()
    {
        _timer.Stop();
        _redrawContent = false;
    }

    private void Paint(object? sender, EventArgs e)
    {
        bool redrawContent = _redrawContent;
        Cancel();
        _paint(redrawContent);
    }

    public void Dispose()
    {
        _disposed = true;
        Cancel();
        _timer.Tick -= Paint;
    }
}
