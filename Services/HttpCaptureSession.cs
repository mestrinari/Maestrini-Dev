using System.Diagnostics;

namespace MaestriniDev.Services;

internal sealed class HttpCaptureSession
{
    public sealed record Request(Guid Id, bool HasBody)
    {
        public Stopwatch Clock { get; } = Stopwatch.StartNew();
    }

    private readonly object _gate = new();
    private readonly HashSet<Request> _pending = [];
    private bool _closed;

    public Request? Begin(Func<Guid> record, bool hasBody)
    {
        lock (_gate)
        {
            if (_closed) return null;
            var request = new Request(record(), hasBody);
            _pending.Add(request);
            return request;
        }
    }

    public void Update(Request request, bool complete, Action record)
    {
        lock (_gate)
        {
            if (!_pending.Contains(request)) return;
            record();
            if (complete) _pending.Remove(request);
        }
    }

    public void WhileOpen(Action record)
    {
        lock (_gate)
        {
            if (!_closed) record();
        }
    }

    public void Close(Action<Request> closeRequest)
    {
        lock (_gate)
        {
            _closed = true;
            foreach (var request in _pending) closeRequest(request);
            _pending.Clear();
        }
    }
}
