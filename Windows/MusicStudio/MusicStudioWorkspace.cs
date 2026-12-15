using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using MaestriniDev.Services;

namespace MaestriniDev.Windows.MusicStudio;

public sealed class MusicStudioWorkspace
{
    private readonly Window? _cubeWindow;
    private readonly GuitarTutorWindow _host;
    private readonly Dictionary<MusicStudioModule, MusicModulePipWindow> _windows = [];
    private bool _shuttingDown;

    internal GuitarTutorWindow Host => _host;
    public event EventHandler? WorkspaceStateChanged;

    public MusicStudioWorkspace(Window? cubeWindow = null)
    {
        _cubeWindow = cubeWindow;
        _host = GuitarTutorWindow.CreateDetachedStudioHost();
        _host.DialogOwnerResolver = ResolveDialogOwner;
        _host.ModuleFocusRequested += OnHostModuleFocusRequested;
        _host.StudioStateChanged += OnHostStudioStateChanged;
    }

    private void OnHostModuleFocusRequested(MusicStudioModule module) => OpenOrFocus(module);

    private void OnHostStudioStateChanged(object? sender, EventArgs e)
    {
        SyncAllStatusBars();
        WorkspaceStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncAllStatusBars()
    {
        var audioName = _host.StudioActiveAudioName;
        var status = _host.StudioStatusText;
        var isIdle = _host.StudioIsIdle;
        foreach (var window in _windows.Values)
            window.SyncStatus(audioName, status, isIdle);
    }

    private Window? ResolveDialogOwner()
    {
        var active = _windows.Values.FirstOrDefault(w => w.IsVisible && w.IsActive);
        if (active is not null)
            return active;

        var visible = _windows.Values.FirstOrDefault(w => w.IsVisible);
        if (visible is not null)
            return visible;

        return _cubeWindow is { IsLoaded: true, IsVisible: true } ? _cubeWindow : null;
    }

    public MusicModulePipWindow OpenOrFocus(MusicStudioModule module, bool? startInPip = null)
    {
        if (!_windows.TryGetValue(module, out var window))
        {
            var descriptor = MusicStudioModules.Get(module);
            var content = _host.DetachModuleContent(module);
            window = new MusicModulePipWindow(descriptor, _host, content, FocusCubeWindow);
            window.VisibilityStateChanged += (_, _) => WorkspaceStateChanged?.Invoke(this, EventArgs.Empty);
            PositionNewWindow(window, _windows.Count);
            _windows[module] = window;
        }

        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;

        window.Show();
        window.Activate();
        window.SyncStatus(_host.StudioActiveAudioName, _host.StudioStatusText, _host.StudioIsIdle);

        if (startInPip.HasValue)
            window.SetPipMode(startInPip.Value);

        WorkspaceStateChanged?.Invoke(this, EventArgs.Empty);
        return window;
    }

    public bool IsModuleVisible(MusicStudioModule module) =>
        _windows.TryGetValue(module, out var window) && window.IsVisible;

    public void SetAllVisibleModulesPip(bool active)
    {
        foreach (var window in _windows.Values.Where(w => w.IsVisible))
            window.SetPipMode(active);
    }

    public void ArrangeVisibleGrid()
    {
        var visible = _windows.Values.Where(w => w.IsVisible).ToArray();
        if (visible.Length == 0)
            return;

        var area = SystemParameters.WorkArea;
        var count = visible.Length;
        var columns = count == 1 ? 1 : count <= 4 ? 2 : 3;
        var rows = (int)Math.Ceiling(count / (double)columns);

        var cellWidth = Math.Max(280, (area.Width - 16) / columns);
        var cellHeight = Math.Max(220, (area.Height - 16) / rows);

        for (var i = 0; i < count; i++)
        {
            var window = visible[i];
            if (WindowPip.IsActive(window))
                WindowPip.SetActive(window, false);

            var col = i % columns;
            var row = i / columns;
            window.WindowState = WindowState.Normal;
            window.Left = area.Left + 8 + col * cellWidth;
            window.Top = area.Top + 8 + row * cellHeight;
            window.Width = Math.Max(window.MinWidth, cellWidth - 8);
            window.Height = Math.Max(window.MinHeight, cellHeight - 8);
        }
    }

    public void OpenPresetKit(params MusicStudioModule[] modules)
    {
        foreach (var module in modules)
            OpenOrFocus(module);

        ArrangeVisibleGrid();
    }

    public void HideAllModules()
    {
        foreach (var window in _windows.Values.Where(w => w.IsVisible))
            window.Hide();

        WorkspaceStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public static void OpenFullClassicWindow()
    {
        var existing = Application.Current.Windows
            .OfType<GuitarTutorWindow>()
            .FirstOrDefault(w => !w.IsDetachedStudioHost);

        if (existing is not null)
        {
            if (existing.WindowState == WindowState.Minimized)
                existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }

        var full = new GuitarTutorWindow();
        full.Show();
        full.Activate();
    }

    private void FocusCubeWindow()
    {
        if (_cubeWindow is null)
            return;

        if (_cubeWindow.WindowState == WindowState.Minimized)
            _cubeWindow.WindowState = WindowState.Normal;
        _cubeWindow.Activate();
    }

    private void PositionNewWindow(Window window, int index)
    {
        var area = SystemParameters.WorkArea;
        var offset = (index % 6) * 28;
        var baseLeft = _cubeWindow is { IsLoaded: true } && _cubeWindow.Left + _cubeWindow.ActualWidth + window.Width + 16 <= area.Right
            ? _cubeWindow.Left + _cubeWindow.ActualWidth + 12
            : area.Left + 24;

        window.Left = Math.Clamp(baseLeft + offset, area.Left, Math.Max(area.Left, area.Right - window.Width));
        window.Top = Math.Clamp(area.Top + 24 + offset, area.Top, Math.Max(area.Top, area.Bottom - window.Height));
    }

    public async Task<bool> ShutdownAsync()
    {
        if (_shuttingDown)
            return true;

        _shuttingDown = true;
        _host.ModuleFocusRequested -= OnHostModuleFocusRequested;
        _host.StudioStateChanged -= OnHostStudioStateChanged;
        _host.DialogOwnerResolver = null;

        foreach (var window in _windows.Values.ToArray())
            window.ForceCloseForExit();

        _windows.Clear();
        return await _host.ShutdownDetachedHostAsync();
    }
}

