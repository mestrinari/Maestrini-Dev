using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Models;
using MaestriniDev.Services;
using Microsoft.Win32;

namespace MaestriniDev.Windows.TaskNotes;

public partial class TaskNotesListWindow : Window
{
    private readonly TaskNoteStore _store;
    private readonly TaskNotePreferencesStore? _preferencesStore;
    private IReadOnlyList<TaskNoteStoredEntry> _allNotes = [];
    private IReadOnlyList<TaskNoteUnreadableEntry> _unreadable = [];

    private sealed class NoteListItemViewModel(TaskNoteStoredEntry entry)
    {
        public TaskNoteStoredEntry Entry { get; } = entry;
        public TaskNoteDocument Document => Entry.Document;

        public override string ToString()
        {
            var statusLabel = Document.Status switch
            {
                TaskNoteStatus.Todo => "A fazer",
                TaskNoteStatus.InProgress => "Em andamento",
                TaskNoteStatus.Completed => "Concluída",
                _ => Document.Status.ToString()
            };
            return $"{Document.Title}   [{statusLabel}]   •   {Document.ProgressText}   •   {Document.UpdatedAt.ToLocalTime():dd/MM/yyyy HH:mm}";
        }
    }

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
        Loaded += (_, _) => RefreshNotes();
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

    public void RefreshNotes()
    {
        (_allNotes, _unreadable) = _store.LoadAll();

        if (_unreadable.Count > 0)
        {
            UnreadableNoticeText.Visibility = Visibility.Visible;
            UnreadableNoticeText.Text = $"{_unreadable.Count} arquivo(s) .manote inválido(s) ou incompatível(is) não puderam ser lidos e foram preservados intactos.";
        }
        else
        {
            UnreadableNoticeText.Visibility = Visibility.Collapsed;
        }

        ApplyFilters();
    }

    private void ApplyFilters()
    {
        if (NotesListBox == null) return;

        var statusFilter = GetSelectedStatusFilter();
        var filtered = FilterEntries(_allNotes, SearchTextBox?.Text, statusFilter);

        NotesListBox.ItemsSource = filtered.Select(entry => new NoteListItemViewModel(entry)).ToArray();
        EmptyListText.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountSummaryText.Text = $"{filtered.Count} de {_allNotes.Count} nota(s) exibida(s)";
        UpdateSelectionButtons();
    }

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

    private void UpdateSelectionButtons()
    {
        var hasSelection = NotesListBox?.SelectedItem is NoteListItemViewModel;
        if (OpenSelectedButton != null) OpenSelectedButton.IsEnabled = hasSelection;
        if (ExportMarkdownButton != null) ExportMarkdownButton.IsEnabled = hasSelection;
    }

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();
    private void StatusFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyFilters();
    private void RefreshButton_Click(object sender, RoutedEventArgs e) => RefreshNotes();
    private void NotesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelectionButtons();

    private void NotesListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelectedNote();
    private void OpenSelectedButton_Click(object sender, RoutedEventArgs e) => OpenSelectedNote();

    private void OpenSelectedNote()
    {
        if (NotesListBox.SelectedItem is not NoteListItemViewModel selected) return;
        try
        {
            TaskNoteWindow.OpenFromFile(selected.Entry.FilePath, _store, _preferencesStore);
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
        win.Closed += (_, _) => { if (IsLoaded) RefreshNotes(); };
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
            TaskNoteWindow.OpenFromFile(dialog.FileName, _store, _preferencesStore);
            RefreshNotes();
        }
        catch (Exception error)
        {
            MessageBox.Show(this, $"Não foi possível abrir o arquivo .manote.\n{error.Message}",
                "Notas de Tarefa", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportMarkdownButton_Click(object sender, RoutedEventArgs e)
    {
        if (NotesListBox.SelectedItem is not NoteListItemViewModel selected) return;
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

        try
        {
            _store.ExportMarkdownToFile(dialog.FileName, selected.Document);
            SubtitleText.Text = $"Exportado: {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception error)
        {
            MessageBox.Show(this, $"Não foi possível exportar para Markdown.\n{error.Message}",
                "Exportar Markdown", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

