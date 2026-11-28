using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace MaestriniDev.Services;

// Owned by the clipboard listener's STA dispatcher.
internal sealed class ClipboardCaptureQueue : IDisposable
{
    private const int ClipboardBusy = unchecked((int)0x800401D0); // CLIPBRD_E_CANT_OPEN
    private const int MaxAttempts = 3;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _retry;
    private readonly Func<bool, (string Text, string Origin)?> _read;
    private readonly Action<string, string> _publish;
    private DispatcherOperation? _scheduled;
    private int _version;
    private int _attempts;
    private bool _cut;
    private bool _disposed;

    public ClipboardCaptureQueue(
        Dispatcher dispatcher,
        Func<bool, (string Text, string Origin)?> read,
        Action<string, string> publish,
        TimeSpan? retryInterval = null)
    {
        _dispatcher = dispatcher;
        _read = read;
        _publish = publish;
        _retry = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = retryInterval ?? TimeSpan.FromMilliseconds(40)
        };
        _retry.Tick += Retry;
    }

    public void Signal(bool cut)
    {
        if (_disposed)
            return;

        _version++;
        _attempts = 0;
        _cut = cut;
        _retry.Stop();
        _scheduled ??= _dispatcher.BeginInvoke(DispatcherPriority.Background, () => Capture(allowRetry: true));
    }

    public void FinishPending()
    {
        if (_scheduled is null && !_retry.IsEnabled)
            return;

        _scheduled?.Abort();
        Capture(allowRetry: false);
    }

    private void Retry(object? sender, EventArgs e) => Capture(allowRetry: true);

    private void Capture(bool allowRetry)
    {
        if (_disposed)
            return;

        _scheduled = null;
        _retry.Stop();
        var version = _version;
        _attempts++;

        (string Text, string Origin)? capture;
        try
        {
            capture = _read(_cut);
        }
        catch (Exception error)
        {
            if (error is ExternalException { ErrorCode: ClipboardBusy })
            {
                if (allowRetry && !_disposed && version == _version && _attempts < MaxAttempts)
                    _retry.Start();
            }
            else
            {
                Trace.TraceWarning("Falha ao ler o Clipboard ({0}).", error.GetType().Name);
            }

            return;
        }

        if (!_disposed && version == _version && capture is { } result)
            _publish(result.Text, result.Origin);
    }

    public void Dispose()
    {
        _disposed = true;
        _scheduled?.Abort();
        _scheduled = null;
        _retry.Stop();
        _retry.Tick -= Retry;
    }
}
