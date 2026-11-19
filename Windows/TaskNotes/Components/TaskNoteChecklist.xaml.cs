using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Models;
using MaestriniDev.Services;

namespace MaestriniDev.Windows.TaskNotes.Components;

public partial class TaskNoteChecklist : UserControl
{
    private sealed class ChecklistRowView
    {
        public required Guid ItemId { get; init; }
        public required Border Root { get; init; }
        public required CheckBox DoneCheckBox { get; init; }
        public required TextBox TextEditor { get; init; }
        public required Button MoveUpButton { get; init; }
        public required Button MoveDownButton { get; init; }
        public required Button DeleteButton { get; init; }
    }

    private TaskNoteSession? _session;
    private readonly Dictionary<Guid, ChecklistRowView> _rowsById = [];
    private bool _syncing;
    private Guid? _draggedItemId;

    public TaskNoteChecklist()
    {
        InitializeComponent();
    }

    public void BindSession(TaskNoteSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (ReferenceEquals(_session, session))
        {
            RefreshFromSession();
            return;
        }

        if (_session != null)
            _session.Changed -= OnSessionChanged;

        _session = session;
        _session.Changed += OnSessionChanged;
        RefreshFromSession();
    }

    public void UnbindSession()
    {
        if (_session != null)
        {
            _session.Changed -= OnSessionChanged;
            _session = null;
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RefreshFromSession);
            return;
        }
        RefreshFromSession();
    }

    public void RefreshFromSession()
    {
        if (_session == null) return;
        _syncing = true;
        try
        {
            var doc = _session.Document;
            ChecklistProgressBadge.Text = doc.ProgressText;
            var items = doc.Checklist;
            EmptyStateText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            // Remove rows for items that no longer exist.
            var activeIds = items.Select(x => x.Id).ToHashSet();
            foreach (var staleId in _rowsById.Keys.Where(id => !activeIds.Contains(id)).ToArray())
            {
                if (_rowsById.Remove(staleId, out var staleRow))
                    ItemsHostPanel.Children.Remove(staleRow.Root);
            }

            // Ensure rows exist and are in the exact checklist order.
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (!_rowsById.TryGetValue(item.Id, out var row))
                {
                    row = CreateRowView(item);
                    _rowsById[item.Id] = row;
                }

                if (i >= ItemsHostPanel.Children.Count)
                {
                    ItemsHostPanel.Children.Add(row.Root);
                }
                else if (!ReferenceEquals(ItemsHostPanel.Children[i], row.Root))
                {
                    ItemsHostPanel.Children.Remove(row.Root);
                    ItemsHostPanel.Children.Insert(i, row.Root);
                }

                UpdateRowView(row, item, i, items.Count);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private ChecklistRowView CreateRowView(TaskNoteChecklistItem item)
    {
        var itemId = item.Id;

        var checkBox = new CheckBox
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 8, 0),
            Cursor = Cursors.Hand,
            ToolTip = "Marcar ou desmarcar item"
        };

        var textBox = new TextBox
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
            CaretBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(5, 3, 5, 3),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Clique para editar o texto do item"
        };

        var moveUpButton = CreateRowMiniButton("↑", "Mover item para cima");
        var moveDownButton = CreateRowMiniButton("↓", "Mover item para baixo");
        var deleteButton = CreateRowMiniButton("✕", "Excluir item do checklist", isDanger: true);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(checkBox, 0);
        Grid.SetColumn(textBox, 1);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        actions.Children.Add(moveUpButton);
        actions.Children.Add(moveDownButton);
        actions.Children.Add(deleteButton);
        Grid.SetColumn(actions, 2);

        grid.Children.Add(checkBox);
        grid.Children.Add(textBox);
        grid.Children.Add(actions);

        var root = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromRgb(21, 31, 52)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(42, 56, 84)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7, 4, 7, 4),
            Margin = new Thickness(0, 0, 0, 5),
            AllowDrop = true,
            Child = grid
        };

        checkBox.Click += (_, _) =>
        {
            if (_syncing || _session == null) return;
            _session.SetChecklistItemDone(itemId, checkBox.IsChecked == true, this);
        };

        textBox.GotFocus += (_, _) =>
        {
            textBox.Background = new SolidColorBrush(Color.FromRgb(11, 17, 32));
            textBox.BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));
        };

        textBox.LostFocus += (_, _) =>
        {
            textBox.Background = Brushes.Transparent;
            textBox.BorderBrush = Brushes.Transparent;
            CommitItemText(itemId, textBox);
        };

        textBox.TextChanged += (_, _) =>
        {
            if (_syncing || _session == null) return;
            var candidate = textBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(candidate) && candidate.Length <= 20_000)
            {
                _session.UpdateChecklistItemText(itemId, candidate, this);
            }
        };

        textBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                CommitItemText(itemId, textBox);
                Keyboard.ClearFocus();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                var current = _session?.Document.Checklist.FirstOrDefault(x => x.Id == itemId);
                if (current != null)
                {
                    _syncing = true;
                    try { textBox.Text = current.Text; }
                    finally { _syncing = false; }
                }
                Keyboard.ClearFocus();
            }
        };

        moveUpButton.Click += (_, _) => _session?.MoveChecklistItemUp(itemId, this);
        moveDownButton.Click += (_, _) => _session?.MoveChecklistItemDown(itemId, this);
        deleteButton.Click += (_, _) => _session?.RemoveChecklistItem(itemId, this);

        // Drag-and-drop reordering on the row border.
        root.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed &&
                !textBox.IsKeyboardFocused &&
                e.OriginalSource is not Button)
            {
                _draggedItemId = itemId;
                try { DragDrop.DoDragDrop(root, itemId.ToString("N"), DragDropEffects.Move); }
                finally { _draggedItemId = null; }
            }
        };

        root.DragOver += (_, e) =>
        {
            e.Effects = _draggedItemId.HasValue && _draggedItemId.Value != itemId
                ? DragDropEffects.Move
                : DragDropEffects.None;
            e.Handled = true;
        };

        root.Drop += (_, e) =>
        {
            e.Handled = true;
            if (_session == null || !_draggedItemId.HasValue || _draggedItemId.Value == itemId)
                return;

            var targetIndex = _session.Document.Checklist.ToList().FindIndex(x => x.Id == itemId);
            if (targetIndex >= 0)
            {
                _session.MoveChecklistItem(_draggedItemId.Value, targetIndex, this);
            }
        };

        return new ChecklistRowView
        {
            ItemId = itemId,
            Root = root,
            DoneCheckBox = checkBox,
            TextEditor = textBox,
            MoveUpButton = moveUpButton,
            MoveDownButton = moveDownButton,
            DeleteButton = deleteButton
        };
    }

    private void CommitItemText(Guid itemId, TextBox textBox)
    {
        if (_session == null) return;
        var current = _session.Document.Checklist.FirstOrDefault(x => x.Id == itemId);
        if (current == null) return;

        var candidate = textBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            _syncing = true;
            try { textBox.Text = current.Text; }
            finally { _syncing = false; }
            return;
        }

        if (candidate.Length > 20_000)
            candidate = candidate[..20_000];

        if (!string.Equals(candidate, current.Text, StringComparison.Ordinal))
        {
            _session.UpdateChecklistItemText(itemId, candidate, this);
        }
    }

    private static void UpdateRowView(ChecklistRowView row, TaskNoteChecklistItem item, int index, int totalCount)
    {
        row.DoneCheckBox.IsChecked = item.Done;

        if (!row.TextEditor.IsKeyboardFocused && !string.Equals(row.TextEditor.Text, item.Text, StringComparison.Ordinal))
        {
            row.TextEditor.Text = item.Text;
        }

        row.TextEditor.TextDecorations = item.Done ? TextDecorations.Strikethrough : null;
        row.TextEditor.Foreground = item.Done
            ? new SolidColorBrush(Color.FromRgb(148, 163, 184))
            : new SolidColorBrush(Color.FromRgb(241, 245, 249));

        row.Root.Background = item.Done
            ? new SolidColorBrush(Color.FromRgb(15, 25, 42))
            : new SolidColorBrush(Color.FromRgb(21, 31, 52));

        row.MoveUpButton.IsEnabled = index > 0;
        row.MoveDownButton.IsEnabled = index < totalCount - 1;
    }

    private static Button CreateRowMiniButton(string content, string tooltip, bool isDanger = false) => new()
    {
        Content = content,
        ToolTip = tooltip,
        Width = 22,
        Height = 22,
        Margin = new Thickness(2, 0, 0, 0),
        Padding = new Thickness(0),
        FontSize = 10,
        Cursor = Cursors.Hand,
        Foreground = isDanger
            ? new SolidColorBrush(Color.FromRgb(253, 164, 175))
            : new SolidColorBrush(Color.FromRgb(203, 213, 225)),
        Background = isDanger
            ? new SolidColorBrush(Color.FromRgb(58, 22, 36))
            : new SolidColorBrush(Color.FromRgb(26, 39, 64)),
        BorderBrush = isDanger
            ? new SolidColorBrush(Color.FromRgb(136, 19, 55))
            : new SolidColorBrush(Color.FromRgb(51, 65, 85)),
        BorderThickness = new Thickness(1)
    };

    private void AddItemButton_Click(object sender, RoutedEventArgs e) => SubmitNewItem();

    private void NewItemTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SubmitNewItem();
        }
    }

    private void SubmitNewItem()
    {
        if (_session == null) return;
        var text = NewItemTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(text)) return;

        _session.AddChecklistItem(text, this);
        NewItemTextBox.Clear();
        NewItemTextBox.Focus();
    }
}

