using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MaestriniDev.Models;
using MaestriniDev.Services;
using Microsoft.Win32;

namespace MaestriniDev.Windows.TaskNotes;

public partial class TaskNotesListWindow : Window
{
    private readonly TaskNoteStore _store;
    private readonly TaskNotePreferencesStore? _preferencesStore;
    private readonly CancellationTokenSource _loadLifetime = new();
    private readonly Dictionary<Window, TaskNoteSession> _trackedWindows = [];
    private readonly Dictionary<TaskNoteSession, (EventHandler Handler, string? Path)> _trackedSessions = [];
    private IReadOnlyList<TaskNoteStoredEntry> _diskNotes = [];
    private IReadOnlyList<TaskNoteStoredEntry> _allNotes = [];
    private Task? _refreshTask;
    private DispatcherOperation? _liveRefresh;
    private long _refreshRevision;
    private string? _loadError;
    private bool _closed;
    private bool _markdownExporting;
    private bool _rebuildingList;
    private bool _listPublished;
    private IReadOnlyList<TaskNoteUnreadableEntry> _unreadable = [];
    private Guid? _selectedNoteId;

    public TaskNotesListWindow()
        : this(new TaskNoteStore(), null)
    {
    }

    public TaskNotesListWindow(TaskNoteStore store, TaskNotePreferencesStore? preferencesStore = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _preferencesStore = preferencesStore;

        InitializeComponent();
        Loaded += (_, _) => _ = RefreshNotesAsync();
        Activated += (_, _) => _ = RefreshNotesAsync();
        Closed += OnManagerClosed;
    }

    public static TaskNotesListWindow ShowManager(Window? owner = null, TaskNoteStore? store = null, TaskNotePreferencesStore? preferencesStore = null)
    {
        var window = new TaskNotesListWindow(store ?? new TaskNoteStore(), preferencesStore);
        if (owner is { IsLoaded: true })
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        window.Show();
        window.Activate();
        return window;
    }

    /// <summary>
    /// Pure filtering helper used both by the UI and automated tests to filter notes by search text and status.
    /// </summary>
    public static IReadOnlyList<TaskNoteStoredEntry> FilterEntries(
        IEnumerable<TaskNoteStoredEntry> entries,
        string? searchQuery = null,
        TaskNoteStatus? statusFilter = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var query = searchQuery?.Trim();

        return entries
            .Where(entry =>
            {
                var doc = entry.Document;
                if (statusFilter.HasValue && doc.Status != statusFilter.Value)
                    return false;

                if (string.IsNullOrWhiteSpace(query))
                    return true;

                return doc.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || doc.Description.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || doc.Notes.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || doc.Checklist.Any(item => item.Text.Contains(query, StringComparison.OrdinalIgnoreCase))
                    || doc.ExecutionLog.Any(log => log.Text.Contains(query, StringComparison.OrdinalIgnoreCase));
            })
            .OrderByDescending(entry => entry.Document.UpdatedAt)
            .ToArray();
    }

    public Task RefreshNotesAsync()
    {
        Dispatcher.VerifyAccess();
        if (_closed)
            return Task.CompletedTask;

        _refreshRevision++;
        return _refreshTask ??= LoadNotesAsync(_loadLifetime.Token);
    }

    private async Task LoadNotesAsync(CancellationToken cancellationToken)
    {
        await System.Windows.Threading.Dispatcher.Yield();
        try
        {
            while (!_closed)
            {
                var revision = _refreshRevision;
                try
                {
                    var (notes, unreadable) = await Task.Run(() => _store.LoadAll(cancellationToken), cancellationToken);
                    if (_closed)
                        return;
                    if (revision != _refreshRevision)
                        continue;

                    _diskNotes = notes;
                    _unreadable = unreadable;
                    _loadError = null;
                    PublishLiveNotes();
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    if (_closed)
                        return;
                    if (revision != _refreshRevision)
                        continue;

                    _loadError = $"Não foi possível atualizar as notas: {error.Message}";
                    UpdateReadNotice();
                }
                if (revision == _refreshRevision)
                    return;
            }
        }
        finally
        {
            _refreshTask = null;
        }
    }

    private void PublishLiveNotes()
    {
        // Resolve the live state when publishing, after the disk scan finishes.
        var liveNotes = _diskNotes.Select(entry =>
        {
            var session = TaskNoteSession.TryGetActiveSession(entry.Document.Id);
            return session != null && string.Equals(entry.FilePath, session.FilePath, StringComparison.OrdinalIgnoreCase)
                ? entry with { Document = session.Document }
                : entry;
        }).ToArray();

        UpdateReadNotice();
        if (_listPublished && _allNotes.SequenceEqual(liveNotes))
            return;

        _listPublished = true;
        _allNotes = liveNotes;
        ApplyFilters();
    }

    private void UpdateReadNotice()
    {
        UnreadableNoticeText.Visibility = _loadError != null || _unreadable.Count > 0
            ? Visibility.Visible : Visibility.Collapsed;
        UnreadableNoticeText.Text = _loadError ??
            $"{_unreadable.Count} arquivo(s) .manote inválido(s) ou incompatível(is) não puderam ser lidos e foram preservados intactos.";
    }

    private void TrackWindow(Window window, TaskNoteSession session)
    {
        if (!_trackedWindows.TryAdd(window, session))
            return;

        window.Closed += OnTrackedWindowClosed;
        if (!_trackedSessions.ContainsKey(session))
        {
            EventHandler handler = (_, _) => OnTrackedNoteChanged(session);
            _trackedSessions.Add(session, (handler, session.FilePath));
            session.Changed += handler;
        }

        QueueLiveRefresh();
    }

    private void OnTrackedNoteChanged(TaskNoteSession session)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnTrackedNoteChanged(session));
            return;
        }

        if (_closed || !_trackedSessions.TryGetValue(session, out var tracked))
            return;

        var path = session.FilePath;
        if (!string.Equals(tracked.Path, path, StringComparison.OrdinalIgnoreCase))
        {
            _trackedSessions[session] = (tracked.Handler, path);
            _ = RefreshNotesAsync();
        }

        QueueLiveRefresh();
    }

    private void QueueLiveRefresh()
    {
        if (_liveRefresh != null)
            return;

        _liveRefresh = Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _liveRefresh = null;
            if (!_closed)
                PublishLiveNotes();
        });
    }

    private void OnTrackedWindowClosed(object? sender, EventArgs e)
    {
        if (sender is not Window window || !_trackedWindows.Remove(window, out var session))
            return;

        window.Closed -= OnTrackedWindowClosed;
        if (!_trackedWindows.ContainsValue(session) && _trackedSessions.Remove(session, out var tracked))
            session.Changed -= tracked.Handler;

        _ = RefreshNotesAsync();
    }

    private void OnManagerClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _loadLifetime.Cancel();
        _loadLifetime.Dispose();
        _liveRefresh?.Abort();
        foreach (var window in _trackedWindows.Keys)
            window.Closed -= OnTrackedWindowClosed;
        foreach (var (session, tracked) in _trackedSessions)
            session.Changed -= tracked.Handler;
        _trackedWindows.Clear();
        _trackedSessions.Clear();
    }

    private void ApplyFilters()
    {
        if (NotesListBox == null) return;

        var previousId = GetSelectedEntry()?.Document.Id ?? _selectedNoteId;
        var statusFilter = GetSelectedStatusFilter();
        var filtered = FilterEntries(_allNotes, SearchTextBox?.Text, statusFilter);

        _rebuildingList = true;
        try
        {
            NotesListBox.Items.Clear();
            ListBoxItem? itemToSelect = null;

            foreach (var entry in filtered)
            {
                var listItem = CreateNoteListBoxItem(entry);
                NotesListBox.Items.Add(listItem);
                if (previousId.HasValue && entry.Document.Id == previousId.Value)
                    itemToSelect = listItem;
            }

            if (itemToSelect == null && NotesListBox.Items.Count > 0)
                itemToSelect = NotesListBox.Items[0] as ListBoxItem;

            NotesListBox.SelectedItem = itemToSelect;
        }
        finally
        {
            _rebuildingList = false;
        }
        EmptyListText.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountSummaryText.Text = $"{filtered.Count} de {_allNotes.Count} nota(s) exibida(s)";
        UpdateSelectionAndDetails();
    }

    private static ListBoxItem CreateNoteListBoxItem(TaskNoteStoredEntry entry)
    {
        var doc = entry.Document;
        var (statusLabel, statusFg, statusBg, statusBorder) = GetStatusPalette(doc.Status);

        var rootStack = new StackPanel();

        // Row 1: Title + Status Badge
        var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleBlock = new TextBlock
        {
            Text = doc.Title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 8, 0)
        };
        Grid.SetColumn(titleBlock, 0);

        var statusBadge = new Border
        {
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(statusBg),
            BorderBrush = new SolidColorBrush(statusBorder),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7, 2, 7, 2),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = statusLabel,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(statusFg),
                Margin = new Thickness(0)
            }
        };
        Grid.SetColumn(statusBadge, 1);

        headerGrid.Children.Add(titleBlock);
        headerGrid.Children.Add(statusBadge);
        rootStack.Children.Add(headerGrid);

        // Row 2: Description preview (always visible in the list item!)
        var hasDesc = !string.IsNullOrWhiteSpace(doc.Description);
        var descBlock = new TextBlock
        {
            Text = hasDesc ? doc.Description.Trim() : "Sem descrição informada",
            FontSize = 11.5,
            FontStyle = hasDesc ? FontStyles.Normal : FontStyles.Italic,
            Foreground = hasDesc
                ? new SolidColorBrush(Color.FromRgb(203, 213, 225))
                : new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 36,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 0, 5)
        };
        rootStack.Children.Add(descBlock);

        // Row 3: Checklist summary + Images + Timestamp
        var imgCount = doc.Images?.Count ?? 0;
        var metaBlock = new TextBlock
        {
            Text = $"{doc.ProgressText}   •   {imgCount} imagem(ns)   •   {doc.ExecutionLog.Count} registro(s)   •   {doc.UpdatedAt.ToLocalTime():dd/MM/yyyy HH:mm}",
            FontSize = 10.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0)
        };
        rootStack.Children.Add(metaBlock);

        var cardBorder = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromRgb(21, 31, 52)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(42, 56, 84)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 4),
            Child = rootStack
        };

        return new ListBoxItem
        {
            Tag = entry,
            Content = cardBorder,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(2)
        };
    }

    private TaskNoteStoredEntry? GetSelectedEntry() =>
        (NotesListBox?.SelectedItem as ListBoxItem)?.Tag as TaskNoteStoredEntry;

    private TaskNoteStatus? GetSelectedStatusFilter()
    {
        var tag = (StatusFilterCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        return tag switch
        {
            "todo" => TaskNoteStatus.Todo,
            "in_progress" => TaskNoteStatus.InProgress,
            "completed" => TaskNoteStatus.Completed,
            _ => null
        };
    }

    private void UpdateSelectionAndDetails()
    {
        var selected = GetSelectedEntry();
        var hasSelection = selected != null;
        if (OpenSelectedButton != null) OpenSelectedButton.IsEnabled = hasSelection;
        if (ExportMarkdownButton != null) ExportMarkdownButton.IsEnabled = hasSelection && !_markdownExporting;

        if (selected != null)
        {
            _selectedNoteId = selected.Document.Id;
            RenderSelectedNoteDetails(selected);
        }
        else
        {
            if (NoSelectionHintText != null) NoSelectionHintText.Visibility = Visibility.Visible;
            if (DetailsScrollViewer != null) DetailsScrollViewer.Visibility = Visibility.Collapsed;
        }
    }

    public void SelectNoteById(Guid noteId)
    {
        _selectedNoteId = noteId;
        foreach (var item in NotesListBox.Items.OfType<ListBoxItem>())
        {
            if (item.Tag is TaskNoteStoredEntry entry && entry.Document.Id == noteId)
            {
                NotesListBox.SelectedItem = item;
                UpdateSelectionAndDetails();
                return;
            }
        }
    }

    private void RenderSelectedNoteDetails(TaskNoteStoredEntry entry)
    {
        var doc = entry.Document;
        NoSelectionHintText.Visibility = Visibility.Collapsed;
        DetailsScrollViewer.Visibility = Visibility.Visible;

        DetailTitleText.Text = doc.Title;

        var (statusLabel, statusFg, statusBg, statusBorder) = GetStatusPalette(doc.Status);
        DetailStatusText.Text = statusLabel;
        DetailStatusText.Foreground = new SolidColorBrush(statusFg);
        DetailStatusBadge.Background = new SolidColorBrush(statusBg);
        DetailStatusBadge.BorderBrush = new SolidColorBrush(statusBorder);

        var completedPart = doc.CompletedAt is { } completedAt
            ? $"   •   Concluída em: {completedAt.ToLocalTime():dd/MM/yyyy HH:mm:ss}"
            : "";
        DetailDatesText.Text =
            $"Criada em: {doc.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm:ss}   •   Atualizada em: {doc.UpdatedAt.ToLocalTime():dd/MM/yyyy HH:mm:ss}{completedPart}";
        DetailFileText.Text = $"ID: {doc.Id}   •   Arquivo: {entry.FilePath}";

        var hasDesc = !string.IsNullOrWhiteSpace(doc.Description);
        DetailDescriptionText.Text = hasDesc ? doc.Description : "Nenhuma descrição informada para esta tarefa.";
        DetailDescriptionText.FontStyle = hasDesc ? FontStyles.Normal : FontStyles.Italic;
        DetailDescriptionText.Foreground = hasDesc
            ? new SolidColorBrush(Color.FromRgb(226, 232, 240))
            : new SolidColorBrush(Color.FromRgb(100, 116, 139));

        DetailChecklistProgressText.Text = doc.ProgressText;
        DetailProgressBar.Value = doc.ProgressRatio;
        DetailChecklistPanel.Children.Clear();

        if (doc.Checklist.Count == 0)
        {
            DetailChecklistPanel.Children.Add(new TextBlock
            {
                Text = "Nenhum item cadastrado no checklist.",
                FontSize = 11.5,
                FontStyle = FontStyles.Italic,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                Margin = new Thickness(0)
            });
        }
        else
        {
            for (var i = 0; i < doc.Checklist.Count; i++)
            {
                var item = doc.Checklist[i];
                var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var icon = new TextBlock
                {
                    Text = item.Done ? "☑" : "☐",
                    FontSize = 13,
                    Foreground = item.Done
                        ? new SolidColorBrush(Color.FromRgb(16, 185, 129))
                        : new SolidColorBrush(Color.FromRgb(56, 189, 248)),
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 0, 6, 0)
                };
                Grid.SetColumn(icon, 0);

                var stepColor = TaskNoteImageBridge.NormalizeStepColor(item.Color, i);
                var dot = new Border
                {
                    Width = 9,
                    Height = 9,
                    CornerRadius = new CornerRadius(5),
                    Background = ImageRenderer.Brush(stepColor),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                    BorderThickness = new Thickness(0.8),
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 4, 7, 0)
                };
                Grid.SetColumn(dot, 1);

                var itemStack = new StackPanel();
                var codePrefix = !string.IsNullOrWhiteSpace(item.Code) ? $"[{item.Code.Trim()}] " : "";
                var text = new TextBlock
                {
                    Text = $"{i + 1}. {codePrefix}{item.Text}",
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = item.Done
                        ? new SolidColorBrush(Color.FromRgb(148, 163, 184))
                        : new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                    TextDecorations = item.Done ? TextDecorations.Strikethrough : null,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0)
                };
                itemStack.Children.Add(text);

                if (!string.IsNullOrWhiteSpace(item.Description))
                {
                    itemStack.Children.Add(new TextBlock
                    {
                        Text = item.Description.Trim(),
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 0)
                    });
                }

                Grid.SetColumn(itemStack, 2);

                row.Children.Add(icon);
                row.Children.Add(dot);
                row.Children.Add(itemStack);
                DetailChecklistPanel.Children.Add(row);
            }
        }

        var hasNotes = !string.IsNullOrWhiteSpace(doc.Notes);
        DetailNotesText.Text = hasNotes ? doc.Notes : "Sem anotações livres registradas.";
        DetailNotesText.FontStyle = hasNotes ? FontStyles.Normal : FontStyles.Italic;
        DetailNotesText.Foreground = hasNotes
            ? new SolidColorBrush(Color.FromRgb(226, 232, 240))
            : new SolidColorBrush(Color.FromRgb(100, 116, 139));

        DetailImagesPanel.Children.Clear();
        var images = doc.Images ?? [];
        if (images.Count == 0)
        {
            DetailImagesPanel.Children.Add(new TextBlock
            {
                Text = "Nenhuma imagem vinculada a esta tarefa.",
                FontSize = 11.5,
                FontStyle = FontStyles.Italic,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                Margin = new Thickness(0)
            });
        }
        else
        {
            foreach (var img in images)
            {
                DetailImagesPanel.Children.Add(CreateDetailImageCard(entry, img));
            }
        }

        DetailExecutionLogPanel.Children.Clear();
        if (doc.ExecutionLog.Count == 0)
        {
            DetailExecutionLogPanel.Children.Add(new TextBlock
            {
                Text = "Nenhum registro datado de execução.",
                FontSize = 11.5,
                FontStyle = FontStyles.Italic,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                Margin = new Thickness(0)
            });
        }
        else
        {
            foreach (var log in doc.ExecutionLog.Reverse())
            {
                var logBlock = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(Color.FromRgb(17, 24, 39)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(8, 5, 8, 5),
                    Margin = new Thickness(0, 0, 0, 5),
                    Child = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock
                            {
                                Text = $"{log.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm:ss}   •   #{log.Id.ToString("N")[..8]}",
                                FontSize = 10,
                                FontWeight = FontWeights.SemiBold,
                                Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
                                Margin = new Thickness(0, 0, 0, 2)
                            },
                            new TextBlock
                            {
                                Text = log.Text,
                                FontSize = 11.5,
                                Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(0)
                            }
                        }
                    }
                };
                DetailExecutionLogPanel.Children.Add(logBlock);
            }
        }
    }

    private Border CreateDetailImageCard(TaskNoteStoredEntry entry, TaskNoteImageLink img)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var thumbContainer = new Border
        {
            Width = 100,
            Height = 62,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 10, 0),
            ClipToBounds = true
        };

        var thumb = TaskNoteImageBridge.RenderThumbnail(img, 200, 120);
        if (thumb != null)
        {
            thumbContainer.Child = new Image
            {
                Source = thumb,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        else
        {
            thumbContainer.Child = new TextBlock
            {
                Text = "🖼",
                FontSize = 18,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        Grid.SetColumn(thumbContainer, 0);

        var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        infoStack.Children.Add(new TextBlock
        {
            Text = img.Title,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 2)
        });
        infoStack.Children.Add(new TextBlock
        {
            Text = $"{img.Width} × {img.Height} px · {img.LayerCount} camada(s) · {img.UpdatedAt.ToLocalTime():dd/MM/yyyy HH:mm}",
            FontSize = 10.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0, 0, 0, 6)
        });

        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        var openEditorBtn = new Button
        {
            Content = "🖼 Abrir no Editor",
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(0, 0, 6, 0),
            FontSize = 11,
            Background = new SolidColorBrush(Color.FromRgb(2, 132, 199)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            Foreground = Brushes.White,
            Cursor = Cursors.Hand
        };
        var openCanvasBtn = new Button
        {
            Content = "◫ Abrir no Canvas Flutuante",
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(0),
            FontSize = 11,
            Background = new SolidColorBrush(Color.FromRgb(30, 58, 95)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            Foreground = new SolidColorBrush(Color.FromRgb(224, 242, 254)),
            Cursor = Cursors.Hand
        };

        openEditorBtn.Click += (_, _) => OpenLinkedImage(entry, img.Id, floatingCanvas: false);
        openCanvasBtn.Click += (_, _) => OpenLinkedImage(entry, img.Id, floatingCanvas: true);

        actions.Children.Add(openEditorBtn);
        actions.Children.Add(openCanvasBtn);
        infoStack.Children.Add(actions);
        Grid.SetColumn(infoStack, 1);

        row.Children.Add(thumbContainer);
        row.Children.Add(infoStack);

        return new Border
        {
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Color.FromRgb(17, 24, 39)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 6),
            Child = row
        };
    }

    private void OpenLinkedImage(TaskNoteStoredEntry entry, Guid imageId, bool floatingCanvas)
    {
        try
        {
            var session = TaskNoteSession.OpenShared(entry.FilePath, _store);
            Window window = floatingCanvas
                ? TaskNoteImageBridge.OpenInFloatingCanvas(session, imageId)
                : TaskNoteImageBridge.OpenInImageEditor(session, imageId);
            TrackWindow(window, session);
        }
        catch (Exception error)
        {
            MessageBox.Show(this, $"Não foi possível abrir a imagem vinculada.\n{error.Message}",
                "Imagens da Tarefa", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static (string Label, Color Fg, Color Bg, Color Border) GetStatusPalette(TaskNoteStatus status) => status switch
    {
        TaskNoteStatus.Todo => (
            "A fazer",
            Color.FromRgb(224, 242, 254),
            Color.FromRgb(23, 42, 58),
            Color.FromRgb(56, 189, 248)),
        TaskNoteStatus.InProgress => (
            "Em andamento",
            Color.FromRgb(254, 243, 199),
            Color.FromRgb(54, 38, 17),
            Color.FromRgb(245, 158, 11)),
        TaskNoteStatus.Completed => (
            "Concluída",
            Color.FromRgb(209, 250, 229),
            Color.FromRgb(16, 48, 39),
            Color.FromRgb(16, 185, 129)),
        _ => (
            "A fazer",
            Color.FromRgb(224, 242, 254),
            Color.FromRgb(23, 42, 58),
            Color.FromRgb(56, 189, 248))
    };

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();
    private void StatusFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyFilters();
    private void RefreshButton_Click(object sender, RoutedEventArgs e) => _ = RefreshNotesAsync();

    private void NotesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rebuildingList)
            UpdateSelectionAndDetails();
    }

    private void NotesListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelectedNote();
    private void OpenSelectedButton_Click(object sender, RoutedEventArgs e) => OpenSelectedNote();

    private void OpenSelectedNote()
    {
        var selected = GetSelectedEntry();
        if (selected == null) return;
        try
        {
            var win = TaskNoteWindow.OpenFromFile(selected.FilePath, _store, _preferencesStore);
            TrackWindow(win, win.Session);
        }
        catch (Exception error)
        {
            MessageBox.Show(this, $"Não foi possível abrir a nota.\n{error.Message}",
                "Notas de Tarefa", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void NewNoteButton_Click(object sender, RoutedEventArgs e)
    {
        var win = TaskNoteWindow.OpenNew(_store, _preferencesStore);
        TrackWindow(win, win.Session);
    }

    private void OpenExternalButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Abrir Nota de Tarefa (.manote)",
            Filter = "Nota de Tarefa (*.manote)|*.manote|Todos os arquivos (*.*)|*.*",
            DefaultExt = TaskNoteStore.FileExtension,
            InitialDirectory = Directory.Exists(_store.DirectoryPath) ? _store.DirectoryPath : null
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var win = TaskNoteWindow.OpenFromFile(dialog.FileName, _store, _preferencesStore);
            TrackWindow(win, win.Session);
            _ = RefreshNotesAsync();
        }
        catch (Exception error)
        {
            MessageBox.Show(this, $"Não foi possível abrir o arquivo .manote.\n{error.Message}",
                "Notas de Tarefa", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ExportMarkdownButton_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedEntry();
        if (selected == null || _markdownExporting) return;
        var invalid = Path.GetInvalidFileNameChars();
        var cleanName = new string(selected.Document.Title.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        var dialog = new SaveFileDialog
        {
            Title = "Exportar Nota de Tarefa para Markdown",
            Filter = "Markdown (*.md)|*.md|Todos os arquivos (*.*)|*.*",
            DefaultExt = ".md",
            AddExtension = true,
            FileName = (string.IsNullOrWhiteSpace(cleanName) ? "Nota de Tarefa" : cleanName) + ".md"
        };
        if (dialog.ShowDialog(this) != true) return;

        var active = TaskNoteSession.TryGetActiveSession(selected.Document.Id);
        var document = active != null && string.Equals(active.FilePath, selected.FilePath, StringComparison.OrdinalIgnoreCase)
            ? active.Document
            : _allNotes.FirstOrDefault(entry => entry.Document.Id == selected.Document.Id &&
                string.Equals(entry.FilePath, selected.FilePath, StringComparison.OrdinalIgnoreCase))?.Document ?? selected.Document;

        _markdownExporting = true;
        ExportMarkdownButton.IsEnabled = false;
        try
        {
            await _store.ExportMarkdownToFileAsync(dialog.FileName, document);
            if (!_closed)
                SubtitleText.Text = $"Exportado: {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception error)
        {
            if (!_closed)
                MessageBox.Show(this, $"Não foi possível exportar para Markdown.\n{error.Message}",
                    "Exportar Markdown", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _markdownExporting = false;
            if (!_closed)
                ExportMarkdownButton.IsEnabled = GetSelectedEntry() != null;
        }
    }
}
