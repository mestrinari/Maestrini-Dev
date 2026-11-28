using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MaestriniDev.Services;

internal sealed class ClipboardHistoryWriter(
    ClipboardJsonFile<List<ClipboardCacheItem>> file,
    Action warningChanged)
{
    private readonly object _sync = new();
    private List<ClipboardCacheItem>? _pending;
    private List<ClipboardCacheItem>? _failed;
    private Task? _worker;
    private bool _completed;

    // Each snapshot owns its items. New snapshots can replace ones still waiting for disk.
    public void Schedule(List<ClipboardCacheItem> snapshot)
    {
        lock (_sync)
        {
            if (_completed)
                return;

            _pending = snapshot;
            _worker ??= Task.Run(Drain);
        }
    }

    public void Complete()
    {
        Task? worker;
        lock (_sync)
        {
            if (_completed)
                return;

            _completed = true;
            worker = _worker;
        }

        worker?.GetAwaiter().GetResult();

        // Give the most recent snapshot one final attempt after a disk error.
        if (_failed is { } failed)
        {
            _failed = null;
            Save(failed);
        }
    }

    private void Drain()
    {
        while (true)
        {
            List<ClipboardCacheItem> snapshot;
            lock (_sync)
            {
                if (_pending is null)
                {
                    _worker = null;
                    return;
                }

                snapshot = _pending;
                _pending = null;
            }

            _failed = Save(snapshot) ? null : snapshot;
        }
    }

    private bool Save(List<ClipboardCacheItem> snapshot)
    {
        var earlierWarning = file.Warning;
        var saved = file.Save(snapshot);
        if (file.Warning != earlierWarning)
            warningChanged();

        return saved;
    }
}
