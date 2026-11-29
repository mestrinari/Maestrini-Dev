using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MaestriniDev.Windows;

// Called by the editor dispatcher. A shared session permits one export at a time.
internal sealed class ImagePngExport(Action? beforeRender = null)
{
    private Task<bool>? _pending;

    public bool IsRunning => _pending is { IsCompleted: false };

    public Task<bool> WriteAsync(string path, ImageDocument document, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled<bool>(cancellationToken);
        if (IsRunning)
            return Task.FromResult(false);

        var snapshot = document.Clone();
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try
            {
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    beforeRender?.Invoke();
                    Write(path, snapshot, cancellationToken);
                }
                finally
                {
                    Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
                }

                completion.SetResult(true);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                completion.SetCanceled(cancellationToken);
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
        }) { IsBackground = true };

        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return _pending = completion.Task;
    }

    private static void Write(string path, ImageDocument snapshot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ImageFiles.CheckDimensions(snapshot.Width, snapshot.Height);

        var bitmaps = new Dictionary<string, BitmapSource>();
        BitmapSource GetBitmap(string key)
        {
            if (!bitmaps.TryGetValue(key, out var bitmap))
                bitmaps[key] = bitmap = ImageFiles.Decode(snapshot.Assets[key]);
            return bitmap;
        }

        var rendered = ImageRenderer.Render(snapshot, GetBitmap, snapshot.IncludeOverlay,
            cancellationToken: cancellationToken);
        ImageFiles.AtomicWrite(path, stream => ImageFiles.WritePng(rendered, stream), cancellationToken);
    }
}
