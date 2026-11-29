using System.IO;

namespace MaestriniDev.Services.PetAi;

internal sealed class WhisperFactoryCache<TFactory> : IDisposable where TFactory : class, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private TFactory? _factory;
    private WhisperLocalModel? _cachedModel;
    private int _disposeRequested;

    public async Task<TResult> UseAsync<TResult>(
        string modelPath, Func<string, TFactory> load,
        Func<TFactory, string, CancellationToken, Task<TResult>> use, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var loadedNewFactory = false;
        try
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();
            var model = WhisperLocalModel.Read(modelPath);
            if (_factory is null || _cachedModel is not { } cached || !cached.IsSameFileVersion(model))
            {
                ClearFactory();
                cancellationToken.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                var loaded = load(model.FullPath);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ThrowIfDisposed();
                    VerifyLoadedVersion(model);
                }
                catch
                {
                    loaded.Dispose();
                    throw;
                }

                _factory = loaded;
                _cachedModel = model;
                loadedNewFactory = true;
            }

            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfDisposed();
            var result = await use(_factory, model.FullPath, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (loadedNewFactory && cancellationToken.IsCancellationRequested)
        {
            ClearFactory();
            throw;
        }
        finally
        {
            _gate.Release();
            if (IsDisposing)
                ClearFactoryWhenIdle();
        }
    }

    public void Dispose()
    {
        // Pending callers still need the gate to wake, observe disposal and exit.
        if (Interlocked.Exchange(ref _disposeRequested, 1) == 0)
            ClearFactoryWhenIdle();
    }

    private bool IsDisposing => Volatile.Read(ref _disposeRequested) != 0;

    private static void VerifyLoadedVersion(WhisperLocalModel model)
    {
        const string message = "O arquivo do modelo Whisper mudou ou ficou indisponível durante a carga. Tente transcrever novamente.";
        WhisperLocalModel current;
        try { current = WhisperLocalModel.Read(model.FullPath); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new IOException(message, error);
        }

        if (!model.IsSameFileVersion(current))
            throw new IOException(message);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(IsDisposing, this);

    private void ClearFactoryWhenIdle()
    {
        if (!_gate.Wait(0))
            return;

        try { ClearFactory(); }
        finally { _gate.Release(); }
    }

    private void ClearFactory()
    {
        var factory = _factory;
        _factory = null;
        _cachedModel = null;
        factory?.Dispose();
    }
}
