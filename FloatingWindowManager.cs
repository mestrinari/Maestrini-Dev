using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Painel3DDesktop;

public sealed class FloatingWindowManager
{
    private readonly Dictionary<Guid, Window> _windows = new();

    public Guid Open(Func<Window> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        var window = factory();
        var id = Guid.NewGuid();

        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        window.Closed += (_, _) => _windows.Remove(id);

        _windows.Add(id, window);
        window.Show();
        window.Activate();

        return id;
    }

    public bool Activate(Guid id)
    {
        if (!_windows.TryGetValue(id, out var window))
            return false;

        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;

        window.Activate();
        return true;
    }

    public bool Close(Guid id)
    {
        if (!_windows.TryGetValue(id, out var window))
            return false;

        window.Close();
        return true;
    }

    public IReadOnlyList<Guid> OpenWindowIds => _windows.Keys.ToList();
}
