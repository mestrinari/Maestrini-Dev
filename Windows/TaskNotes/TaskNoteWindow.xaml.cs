using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using MaestriniDev.Models;
using MaestriniDev.Services;
using Microsoft.Win32;

namespace MaestriniDev.Windows.TaskNotes;

public partial class TaskNoteWindow : Window
{
    private readonly TaskNotePreferencesStore _preferencesStore;
    private readonly DispatcherTimer _autosaveTimer = new() { Interval = TimeSpan.FromMilliseconds(850) };
    private TaskNoteSession _session;
    private TaskNoteWindowPreferences _preferences;
    private bool _applyingPreferences;
    private bool _isCompact;
    private bool _autosaveEnabled = true;
    private bool _isClosed;
    private Task<bool>? _closeTask;
    private Task<bool>? _manualSaveTask;
    private Task<bool>? _reloadTask;
    private Task<bool>? _markdownExportTask;
    private bool _closeApproved;

    public TaskNoteSession Session => _session;
    public TaskNotePreferencesStore PreferencesStore => _preferencesStore;
    public bool IsCompactMode => _isCompact;

    public bool AutosaveEnabled
    {
        get => _autosaveEnabled;
        set
        {
            _autosaveEnabled = value;
            if (!value) _autosaveTimer.Stop();
        }
    }

    public static Action<TaskNoteWindow>? OpenNotesManagerHandler { get; set; }
        = window => TaskNotesListWindow.ShowManager(window, window.Session.Store, window.PreferencesStore);

    public TaskNoteWindow()
        : this(TaskNoteSession.CreateNew(), null)
    {
    }

    public TaskNoteWindow(TaskNoteSession session, TaskNotePreferencesStore? preferencesStore = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        _preferencesStore = preferencesStore ?? new TaskNotePreferencesStore();
        _preferences = _preferencesStore.Load(_session.Document.Id);

        InitializeComponent();
        WireComponentEvents();
        RegisterKeyboardShortcuts();

        _autosaveTimer.Tick += AutosaveTimer_Tick;
        LocationChanged += OnWindowBoundsChanged;
        SizeChanged += OnWindowBoundsChanged;
        Loaded += OnWindowLoaded;
        Closing += OnWindowClosing;
        Closed += OnWindowClosed;

        BindSessionInternal(_session, applySavedPreferences: true);
    }

    public static TaskNoteWindow OpenNew(TaskNoteStore? store = null, TaskNotePreferencesStore? preferencesStore = null, string title = "Nova nota de tarefa")
    {
        var session = TaskNoteSession.CreateNew(store, title);
        var window = new TaskNoteWindow(session, preferencesStore);
        window.Show();
        window.Activate();
        return window;
    }

    public static TaskNoteWindow OpenFromFile(string path, TaskNoteStore? store = null, TaskNotePreferencesStore? preferencesStore = null) =>
        ShowSession(TaskNoteSession.OpenShared(path, store), preferencesStore);

    internal static TaskNoteWindow OpenSavedFromFile(Guid id, string path, TaskNoteStore store) =>
        ShowSession(TaskNoteSession.OpenShared(path, store, expectedId: id), preferencesStore: null);

    private static TaskNoteWindow ShowSession(TaskNoteSession session, TaskNotePreferencesStore? preferencesStore)
    {
        var existingWindow = Application.Current?.Windows
            .OfType<TaskNoteWindow>()
            .FirstOrDefault(w => ReferenceEquals(w.Session, session));

        if (existingWindow != null)
        {
            if (existingWindow.WindowState == WindowState.Minimized)
                existingWindow.WindowState = WindowState.Normal;
            existingWindow.Activate();
            return existingWindow;
        }

        var window = new TaskNoteWindow(session, preferencesStore);
        window.Show();
        window.Activate();
        return window;
    }

    public static TaskNoteWindow OpenFromTextConversion(string? suggestedTitle, string originalContent, TaskNoteStore? store = null, TaskNotePreferencesStore? preferencesStore = null)
    {
        var session = TaskNoteSession.CreateFromTextDocument(store, suggestedTitle, originalContent);
        var window = new TaskNoteWindow(session, preferencesStore);
        window.Show();
        window.Activate();
        return window;
    }

    public void BindSession(TaskNoteSession session, bool applySavedPreferences = true)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (ReferenceEquals(_session, session)) return;

        _autosaveTimer.Stop();
        _session.Changed -= OnSessionChanged;
        _session.DetachView(this);

        BindSessionInternal(session, applySavedPreferences);
    }

    private void BindSessionInternal(TaskNoteSession session, bool applySavedPreferences)
    {
        _session = session;
        _session.AttachView(this);
        _session.Changed += OnSessionChanged;

        HeaderComponent.BindSession(_session);
        ToolbarComponent.BindSession(_session);
        ChecklistComponent.BindSession(_session);
        AnnotationsComponent.BindSession(_session);
        ImagesComponent.FocusedStepIdProvider = () => ChecklistComponent.SelectedItemId;
        ImagesComponent.BindSession(_session);
        ExecutionLogComponent.BindSession(_session);

        if (applySavedPreferences)
        {
            _preferences = _preferencesStore.Load(_session.Document.Id);
            ApplyPreferences(_preferences);
        }

        RefreshWindowChrome();
    }

    private void WireComponentEvents()
    {
        HeaderComponent.PinToggleRequested += (_, _) => ToggleTopmost();
        HeaderComponent.CompactToggleRequested += (_, _) => ToggleCompactMode();
        HeaderComponent.CloseRequested += (_, _) => Close();
        HeaderComponent.CommandRequested += (_, command) => ExecuteCommand(command);
        ToolbarComponent.SaveRequested += async (_, _) => await SaveNowAsync();
        ToolbarComponent.OverwriteRequested += async (_, _) => await SaveNowAsync(forceOverwrite: true);
        ToolbarComponent.ReloadRequested += async (_, _) => await ReloadNoteAsync();
    }

    private void RegisterKeyboardShortcuts()
    {
        void AddShortcut(Key key, ModifierKeys modifiers, Action action)
        {
            var cmd = new RoutedCommand();
            CommandBindings.Add(new CommandBinding(cmd, (_, _) => action()));
            InputBindings.Add(new KeyBinding(cmd, key, modifiers));
        }

        AddShortcut(Key.S, ModifierKeys.Control, async () => await SaveNowAsync());
        AddShortcut(Key.S, ModifierKeys.Control | ModifierKeys.Shift, async () => await SaveAsDialogAsync());
        AddShortcut(Key.N, ModifierKeys.Control, () => OpenNew(_session.Store, _preferencesStore));
        AddShortcut(Key.O, ModifierKeys.Control, () => OpenNoteDialog());
        AddShortcut(Key.E, ModifierKeys.Control, () => ToggleCompactMode());
        AddShortcut(Key.M, ModifierKeys.Control, async () => await ExportMarkdownDialogAsync());
        AddShortcut(Key.L, ModifierKeys.Control, () => OpenNotesManagerHandler?.Invoke(this));
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;

        if (e.Key == Key.Z)
        {
            if (_session.Undo(this)) e.Handled = true;
        }
        else if (e.Key == Key.Y)
        {
            if (_session.Redo(this)) e.Handled = true;
        }
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        ApplyPreferences(_preferences);
        ContextMenu = HeaderComponent.BuildOptionsMenu();
        RefreshWindowChrome();
    }

    public void ApplyPreferences(TaskNoteWindowPreferences preferences, Rect? virtualScreenOverride = null, Rect? workAreaOverride = null)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        _applyingPreferences = true;
        try
        {
            _preferences = TaskNotePreferencesStore.Sanitize(preferences with { NoteId = _session.Document.Id });
            var bounds = TaskNotePreferencesStore.RestoreBoundsWithinScreen(_preferences, virtualScreenOverride, workAreaOverride);

            Left = bounds.Left;
            Top = bounds.Top;
            Width = bounds.Width;
            Height = bounds.Height;
            Opacity = _preferences.Opacity;
            Topmost = _preferences.IsTopmost;

            ApplyCompactLayout(_preferences.IsCompact, resizeWindow: false);
            HeaderComponent.UpdateWindowVisualState(Topmost, _isCompact);
        }
        finally
        {
            _applyingPreferences = false;
        }
    }

    public void ToggleCompactMode() => SetCompactMode(!_isCompact);

    public void SetCompactMode(bool compact)
    {
        if (_isCompact == compact) return;

        // Record current window size for the mode we are leaving before switching.
        CaptureCurrentSizeIntoPreferences();
        ApplyCompactLayout(compact, resizeWindow: true);
        PersistPreferences();
        RefreshWindowChrome();
    }

    private void ApplyCompactLayout(bool compact, bool resizeWindow)
    {
        _isCompact = compact;
        _preferences = _preferences with { IsCompact = compact };

        if (compact)
        {
            ChecklistSplitter.Visibility = Visibility.Collapsed;
            AnnotationsComponent.Visibility = Visibility.Collapsed;
            AnnotationsSplitter.Visibility = Visibility.Collapsed;
            ImagesComponent.Visibility = Visibility.Collapsed;
            ImagesSplitter.Visibility = Visibility.Collapsed;
            ExecutionLogComponent.Visibility = Visibility.Collapsed;

            ChecklistRowDefinition.Height = new GridLength(1, GridUnitType.Star);
            ChecklistRowDefinition.MinHeight = 120;
            Splitter1RowDefinition.Height = new GridLength(0);
            AnnotationsRowDefinition.Height = new GridLength(0);
            AnnotationsRowDefinition.MinHeight = 0;
            Splitter2RowDefinition.Height = new GridLength(0);
            ImagesRowDefinition.Height = new GridLength(0);
            ImagesRowDefinition.MinHeight = 0;
            Splitter3RowDefinition.Height = new GridLength(0);
            ExecutionLogRowDefinition.Height = new GridLength(0);
            ExecutionLogRowDefinition.MinHeight = 0;

            if (resizeWindow)
            {
                _applyingPreferences = true;
                try
                {
                    var targetBounds = TaskNotePreferencesStore.RestoreBoundsWithinScreen(_preferences);
                    Width = targetBounds.Width;
                    Height = targetBounds.Height;
                    Left = targetBounds.Left;
                    Top = targetBounds.Top;
                }
                finally { _applyingPreferences = false; }
            }
        }
        else
        {
            ChecklistSplitter.Visibility = Visibility.Visible;
            AnnotationsComponent.Visibility = Visibility.Visible;
            AnnotationsSplitter.Visibility = Visibility.Visible;
            ImagesComponent.Visibility = Visibility.Visible;
            ImagesSplitter.Visibility = Visibility.Visible;
            ExecutionLogComponent.Visibility = Visibility.Visible;

            ChecklistRowDefinition.Height = new GridLength(1.35, GridUnitType.Star);
            ChecklistRowDefinition.MinHeight = 120;
            Splitter1RowDefinition.Height = new GridLength(8);
            AnnotationsRowDefinition.Height = new GridLength(0.95, GridUnitType.Star);
            AnnotationsRowDefinition.MinHeight = 95;
            Splitter2RowDefinition.Height = new GridLength(8);
            ImagesRowDefinition.Height = new GridLength(0.9, GridUnitType.Star);
            ImagesRowDefinition.MinHeight = 95;
            Splitter3RowDefinition.Height = new GridLength(8);
            ExecutionLogRowDefinition.Height = new GridLength(0.75, GridUnitType.Star);
            ExecutionLogRowDefinition.MinHeight = 80;

            if (resizeWindow)
            {
                _applyingPreferences = true;
                try
                {
                    var targetBounds = TaskNotePreferencesStore.RestoreBoundsWithinScreen(_preferences);
                    Width = targetBounds.Width;
                    Height = targetBounds.Height;
                    Left = targetBounds.Left;
                    Top = targetBounds.Top;
                }
                finally { _applyingPreferences = false; }
            }
        }

        HeaderComponent.UpdateWindowVisualState(Topmost, _isCompact);
    }

    public void ToggleTopmost() => SetWindowTopmost(!Topmost);

    public void SetWindowTopmost(bool topmost)
    {
        Topmost = topmost;
        _preferences = _preferences with { IsTopmost = topmost };
        HeaderComponent.UpdateWindowVisualState(Topmost, _isCompact);
        PersistPreferences();
    }

    public void SetWindowOpacity(double opacity)
    {
        var clamped = Math.Clamp(opacity, TaskNotePreferencesStore.MinOpacity, TaskNotePreferencesStore.MaxOpacity);
        Opacity = clamped;
        _preferences = _preferences with { Opacity = clamped };
        PersistPreferences();
    }

    private void OnWindowBoundsChanged(object? sender, EventArgs e)
    {
        if (_applyingPreferences || !IsLoaded || WindowState != WindowState.Normal)
            return;
        if (WindowPip.IsActive(this))
            return;

        CaptureCurrentSizeIntoPreferences();
        PersistPreferences();
    }

    private void CaptureCurrentSizeIntoPreferences()
    {
        if (!double.IsFinite(Width) || !double.IsFinite(Height)) return;
        var currentW = ActualWidth > 0 ? ActualWidth : Width;
        var currentH = ActualHeight > 0 ? ActualHeight : Height;

        _preferences = _isCompact
            ? _preferences with
            {
                Left = Left,
                Top = Top,
                Width = currentW,
                Height = currentH,
                CompactWidth = currentW,
                CompactHeight = currentH
            }
            : _preferences with
            {
                Left = Left,
                Top = Top,
                Width = currentW,
                Height = currentH,
                ExpandedWidth = currentW,
                ExpandedHeight = currentH
            };
    }

    private void PersistPreferences()
    {
        try
        {
            _preferencesStore.Save(_preferences with { NoteId = _session.Document.Id });
        }
        catch
        {
            // Keep UI responsive even if local preferences file is temporarily locked.
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(HandleSessionChangedOnUiThread);
            return;
        }
        HandleSessionChangedOnUiThread();
    }

    private void HandleSessionChangedOnUiThread()
    {
        if (_isClosed) return;
        RefreshWindowChrome();

        if (_closeTask == null &&
            _manualSaveTask is not { IsCompleted: false } &&
            _reloadTask is not { IsCompleted: false } &&
            _autosaveEnabled &&
            _session.IsDirty &&
            !_session.IsSaving &&
            !_session.HasExternalConflict &&
            _session.SaveState != TaskNoteSaveState.Failed)
        {
            _autosaveTimer.Stop();
            _autosaveTimer.Start();
        }
    }

    private async void AutosaveTimer_Tick(object? sender, EventArgs e)
    {
        _autosaveTimer.Stop();
        if (_isClosed || _closeTask != null || _manualSaveTask is { IsCompleted: false } ||
            _reloadTask is { IsCompleted: false } || !_autosaveEnabled || !_session.IsDirty || _session.IsSaving)
            return;

        await _session.SaveAsync(source: this);
    }

    public Task<bool> SaveNowAsync(bool forceOverwrite = false) =>
        StartManualSave(path: null, forceOverwrite);

    public Task<bool> SaveAsDialogAsync()
    {
        if (_isClosed || _closeTask != null || _manualSaveTask is { IsCompleted: false })
            return Task.FromResult(false);

        _autosaveTimer.Stop();
        var suggestedName = SanitizeFileName(_session.Document.Title) + TaskNoteStore.FileExtension;
        var dialog = new SaveFileDialog
        {
            Title = "Salvar Nota de Tarefa (.manote)",
            Filter = "Nota de Tarefa (*.manote)|*.manote|Todos os arquivos (*.*)|*.*",
            DefaultExt = TaskNoteStore.FileExtension,
            AddExtension = true,
            FileName = suggestedName,
            InitialDirectory = _session.FilePath != null
                ? Path.GetDirectoryName(_session.FilePath)
                : _session.Store.DirectoryPath
        };

        if (dialog.ShowDialog(this) == true)
            return StartManualSave(dialog.FileName, forceOverwrite: true);

        HandleSessionChangedOnUiThread();
        return Task.FromResult(false);
    }

    private Task<bool> StartManualSave(string? path, bool forceOverwrite)
    {
        if (_isClosed || _closeTask != null)
            return Task.FromResult(false);

        if (_manualSaveTask is { IsCompleted: false } running)
            return running;

        _autosaveTimer.Stop();
        return _manualSaveTask = CompleteManualSaveAsync(path, forceOverwrite);
    }

    private async Task<bool> CompleteManualSaveAsync(string? path, bool forceOverwrite)
    {
        var session = _session;
        string? failure = null;
        try
        {
            var saved = await session.SaveAsync(path, forceOverwrite, source: this).ConfigureAwait(false);
            if (!saved)
                failure = session.LastSaveError ?? "A gravação não foi concluída.";
            return saved;
        }
        catch (Exception error)
        {
            failure = error.Message;
            return false;
        }
        finally
        {
            await Dispatcher.InvokeAsync(() =>
            {
                _manualSaveTask = null;
                if (_isClosed)
                    return;

                HandleSessionChangedOnUiThread();
                if (failure != null && _closeTask == null && ReferenceEquals(_session, session))
                {
                    FooterStatusText.Text = $"Falha ao salvar: {failure}";
                    if (path != null)
                        MessageBox.Show(this, $"Não foi possível salvar a nota de tarefa.\n{failure}",
                            "Nota de Tarefa", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }).Task.ConfigureAwait(false);
        }
    }

    internal Task<bool> ReloadNoteAsync()
    {
        if (_isClosed || _closeTask != null)
            return Task.FromResult(false);

        if (_reloadTask is { IsCompleted: false } reading)
            return reading;

        _autosaveTimer.Stop();
        return _reloadTask = CompleteReloadAsync(_session);
    }

    private async Task<bool> CompleteReloadAsync(TaskNoteSession session)
    {
        string? failure = null;
        try
        {
            var reloaded = await session.ReloadFromDiskAsync(this).ConfigureAwait(false);
            if (!reloaded)
                failure = "A nota mudou durante a leitura. Suas edições foram preservadas.";
            return reloaded;
        }
        catch (Exception error)
        {
            failure = $"Não foi possível recarregar a nota: {error.Message}";
            return false;
        }
        finally
        {
            await Dispatcher.InvokeAsync(() =>
            {
                _reloadTask = null;
                if (_isClosed || !ReferenceEquals(_session, session))
                    return;

                HandleSessionChangedOnUiThread();
                if (failure != null && _closeTask == null)
                    FooterStatusText.Text = failure;
            }).Task.ConfigureAwait(false);
        }
    }

    public void OpenNoteDialog()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Abrir Nota de Tarefa (.manote)",
            Filter = "Nota de Tarefa (*.manote)|*.manote|Todos os arquivos (*.*)|*.*",
            DefaultExt = TaskNoteStore.FileExtension,
            InitialDirectory = _session.FilePath != null
                ? Path.GetDirectoryName(_session.FilePath)
                : _session.Store.DirectoryPath
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            OpenFromFile(dialog.FileName, _session.Store, _preferencesStore);
        }
        catch (Exception error)
        {
            MessageBox.Show(this, $"Não foi possível abrir o arquivo .manote.\n{error.Message}",
                "Nota de Tarefa", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public Task<bool> ExportMarkdownDialogAsync()
    {
        if (_isClosed || _closeTask != null || _markdownExportTask is { IsCompleted: false })
            return Task.FromResult(false);

        var suggestedName = SanitizeFileName(_session.Document.Title) + ".md";
        var dialog = new SaveFileDialog
        {
            Title = "Exportar Nota de Tarefa para Markdown",
            Filter = "Markdown (*.md)|*.md|Todos os arquivos (*.*)|*.*",
            DefaultExt = ".md",
            AddExtension = true,
            FileName = suggestedName
        };

        return dialog.ShowDialog(this) == true
            ? ExportMarkdownAsync(dialog.FileName)
            : Task.FromResult(false);
    }

    internal Task<bool> ExportMarkdownAsync(string path)
    {
        if (_isClosed || _closeTask != null || _markdownExportTask is { IsCompleted: false })
            return Task.FromResult(false);

        return _markdownExportTask = CompleteMarkdownExportAsync(path, _session);
    }

    private async Task<bool> CompleteMarkdownExportAsync(string path, TaskNoteSession session)
    {
        string? failure = null;
        try
        {
            await session.Store.ExportMarkdownToFileAsync(path, session.Document).ConfigureAwait(false);
            return true;
        }
        catch (Exception error)
        {
            failure = error.Message;
            return false;
        }
        finally
        {
            await Dispatcher.InvokeAsync(() =>
            {
                _markdownExportTask = null;
                if (_isClosed || !ReferenceEquals(_session, session))
                    return;
                if (failure == null)
                {
                    FooterStatusText.Text = $"Exportado para Markdown: {Path.GetFileName(path)}";
                }
                else
                {
                    MessageBox.Show(this, $"Não foi possível exportar para Markdown.\n{failure}",
                        "Exportar Markdown", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }).Task.ConfigureAwait(false);
        }
    }

    public TaskNoteWindow DuplicateWindow()
    {
        var secondWindow = new TaskNoteWindow(_session, _preferencesStore)
        {
            Left = Math.Min(SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width, Left + 32),
            Top = Math.Min(SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height, Top + 32)
        };
        secondWindow.Show();
        secondWindow.Activate();
        return secondWindow;
    }

    public void ExecuteCommand(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return;

        if (command.StartsWith("opacity:", StringComparison.Ordinal) &&
            int.TryParse(command["opacity:".Length..], out var pct))
        {
            SetWindowOpacity(pct / 100.0);
            return;
        }

        switch (command)
        {
            case "new-note": OpenNew(_session.Store, _preferencesStore); break;
            case "open-note": OpenNoteDialog(); break;
            case "notes-list": OpenNotesManagerHandler?.Invoke(this); break;
            case "save": _ = SaveNowAsync(); break;
            case "save-as": _ = SaveAsDialogAsync(); break;
            case "export-markdown": _ = ExportMarkdownDialogAsync(); break;
            case "open-image-editor":
                try
                {
                    var imgId = _session.Document.Images.FirstOrDefault()?.Id;
                    TaskNoteImageBridge.OpenInImageEditor(_session, imgId, focusedStepId: ChecklistComponent.SelectedItemId);
                }
                catch (Exception error)
                {
                    MessageBox.Show(this, error.Message, "Editor de Imagem", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                break;
            case "open-floating-canvas":
                try
                {
                    var imgId = _session.Document.Images.FirstOrDefault()?.Id;
                    TaskNoteImageBridge.OpenInFloatingCanvas(_session, imgId, focusedStepId: ChecklistComponent.SelectedItemId);
                }
                catch (Exception error)
                {
                    MessageBox.Show(this, error.Message, "Canvas Flutuante", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                break;
            case "link-image":
                ImagesComponent.LinkExistingImageDialog();
                break;
            case "undo": _session.Undo(this); break;
            case "redo": _session.Redo(this); break;
            case "status:todo": _session.SetStatus(TaskNoteStatus.Todo, this); break;
            case "status:in_progress": _session.SetStatus(TaskNoteStatus.InProgress, this); break;
            case "status:completed": _session.SetStatus(TaskNoteStatus.Completed, this); break;
            case "toggle-compact": ToggleCompactMode(); break;
            case "toggle-topmost": ToggleTopmost(); break;
            case "duplicate-window": DuplicateWindow(); break;
            case "toggle-pip": WindowPip.SetActive(this, !WindowPip.IsActive(this)); break;
            case "close": Close(); break;
        }
    }

    private void RefreshWindowChrome()
    {
        var doc = _session.Document;
        var dirtyPrefix = _session.IsDirty ? "● " : "";
        Title = $"{dirtyPrefix}{doc.Title} — Maestrini Dev · Nota de Tarefa";

        var fileLabel = _session.FilePath != null
            ? Path.GetFileName(_session.FilePath)
            : "Nota local (.manote)";

        var sharedSuffix = _session.AttachedViewCount > 1
            ? $" · Sincronizada ({_session.AttachedViewCount} janelas)"
            : "";

        FooterStatusText.Text = _session.SaveState == TaskNoteSaveState.Failed &&
            !string.IsNullOrWhiteSpace(_session.LastSaveError)
                ? $"Falha ao salvar: {_session.LastSaveError}"
                : $"{fileLabel} · {_session.SaveStateText}{sharedSuffix}";
        FooterModeText.Text = _isCompact
            ? "Modo Compacto · Ctrl+E para expandir"
            : "Modo Expandido · Ctrl+S para salvar";
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (WindowState != WindowState.Normal) return;
        Width = Math.Max(MinWidth, Width + e.HorizontalChange);
        Height = Math.Max(MinHeight, Height + e.VerticalChange);
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (e.Cancel)
            return;

        if (_closeApproved || (_closeTask == null && _manualSaveTask is not { IsCompleted: false } &&
            _reloadTask is not { IsCompleted: false } && _markdownExportTask is not { IsCompleted: false } &&
            _session.CanCloseWithoutFlush()))
        {
            _autosaveTimer.Stop();
            if (!WindowPip.IsActive(this) && WindowState == WindowState.Normal)
            {
                CaptureCurrentSizeIntoPreferences();
                PersistPreferences();
            }

            return;
        }

        e.Cancel = true;
        if (_closeTask == null)
        {
            _autosaveTimer.Stop();
            _closeTask = FinishClosingAsync();
        }
    }

    internal Task<bool> RequestCloseAsync()
    {
        if (_isClosed)
            return Task.FromResult(true);

        if (_closeTask == null)
            Close();

        return _closeTask ?? Task.FromResult(_isClosed);
    }

    private async Task<bool> FinishClosingAsync()
    {
        // WPF must finish canceling the first Close before the second one can run.
        await System.Windows.Threading.Dispatcher.Yield();
        if (_isClosed)
            return true;

        var wasEnabled = IsEnabled;
        IsEnabled = false;
        try
        {
            if (_manualSaveTask is { } manualSave)
                await manualSave;
            if (_reloadTask is { } reload)
                await reload;
            if (_markdownExportTask is { } export)
                await export;

            var saved = await _session.FlushOnCloseAsync(this);
            if (_isClosed)
                return true;

            if (!saved && _session.RecoveryWriteFailed)
            {
                MessageBox.Show(this, "A nota e o rascunho de recuperação não puderam ser gravados. A janela permanecerá aberta para preservar suas alterações.",
                    "Falha ao salvar a nota", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            _closeApproved = true;
            Close();
            return _isClosed;
        }
        catch (Exception error)
        {
            if (!_isClosed)
                MessageBox.Show(this, "Não foi possível concluir o fechamento. " + error.Message,
                    "Falha ao fechar a nota", MessageBoxButton.OK, MessageBoxImage.Error);
            return _isClosed;
        }
        finally
        {
            _closeTask = null;
            if (!_isClosed)
            {
                _closeApproved = false;
                IsEnabled = wasEnabled;
                HandleSessionChangedOnUiThread();
            }
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        _autosaveTimer.Stop();
        _session.Changed -= OnSessionChanged;
        HeaderComponent.UnbindSession();
        ToolbarComponent.UnbindSession();
        ChecklistComponent.UnbindSession();
        AnnotationsComponent.UnbindSession();
        ImagesComponent.UnbindSession();
        ExecutionLogComponent.UnbindSession();
        _session.DetachView(this);
    }

    private static string SanitizeFileName(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "Nota de Tarefa";
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(title.Trim().Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "Nota de Tarefa" : cleaned;
    }
}

