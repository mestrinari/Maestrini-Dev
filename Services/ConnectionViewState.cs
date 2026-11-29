namespace MaestriniDev.Services;

// Owned by the Flow UI thread. A generation separates results captured before and after Clear.
internal sealed class ConnectionViewState
{
    private NetworkConnection[] _latest = [];
    public NetworkConnection[] Visible { get; private set; } = [];
    public long Generation { get; private set; }
    public bool Paused { get; private set; }

    public bool Publish(long generation, NetworkConnection[] rows)
    {
        if (generation != Generation) return false;
        _latest = rows;
        if (Paused) return false;
        Visible = rows;
        return true;
    }

    public void SetPaused(bool paused)
    {
        Paused = paused;
        if (!paused) Visible = _latest;
    }

    public void Clear()
    {
        Generation++;
        _latest = [];
        Visible = [];
    }
}
