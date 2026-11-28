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
        public required Border ColorDot { get; init; }
        public required TextBox TextEditor { get; init; }
        public required TextBlock SubMetaText { get; init; }
        public required Button MoveUpButton { get; init; }
        public required Button MoveDownButton { get; init; }
        public required Button DeleteButton { get; init; }
    }

    private TaskNoteSession? _session;
    private readonly Dictionary<Guid, ChecklistRowView> _rowsById = [];
    private bool _syncing;
    private Guid? _draggedItemId;
    private Guid? _selectedItemId;

    public Guid? SelectedItemId => _selectedItemId;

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

    public void SelectItem(Guid? itemId)
    {
        _selectedItemId = itemId;
        RefreshFromSession();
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

            if (_selectedItemId.HasValue && !activeIds.Contains(_selectedItemId.Value))
                _selectedItemId = items.FirstOrDefault()?.Id;
            else if (!_selectedItemId.HasValue && items.Count > 0)
                _selectedItemId = items[0].Id;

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

                UpdateRowView(row, item, i, items.Count, _selectedItemId == item.Id);
            }

            UpdateSelectedItemDetails(items);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void UpdateSelectedItemDetails(IReadOnlyList<TaskNoteChecklistItem> items)
    {
        if (!_selectedItemId.HasValue || items.Count == 0)
        {
            SelectedItemDetailBorder.Visibility = Visibility.Collapsed;
            return;
        }

        var index = -1;
        TaskNoteChecklistItem? selected = null;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Id == _selectedItemId.Value)
            {
                index = i;
                selected = items[i];
                break;
            }
        }

        if (selected == null)
        {
            SelectedItemDetailBorder.Visibility = Visibility.Collapsed;
            return;
        }

        SelectedItemDetailBorder.Visibility = Visibility.Visible;
        SelectedItemMetaText.Text = $"ETAPA {index + 1} DE {items.Count}   •   ID #{selected.Id.ToString("N")[..8]}";
        SelectedItemStatusBadgeText.Text = selected.Done ? "✓ Concluída" : "○ Pendente";
        SelectedItemStatusBadgeText.Foreground = selected.Done
            ? new SolidColorBrush(Color.FromRgb(16, 185, 129))
            : new SolidColorBrush(Color.FromRgb(251, 191, 36));
        SelectedItemFullText.Text = selected.Text;

        var normalizedColor = TaskNoteImageBridge.NormalizeStepColor(selected.Color, index);
        var prevSync = _syncing;
        _syncing = true;
        try
        {
            if (!SelectedStepCodeTextBox.IsKeyboardFocused &&
                !string.Equals(SelectedStepCodeTextBox.Text, selected.Code ?? "", StringComparison.Ordinal))
            {
                SelectedStepCodeTextBox.Text = selected.Code ?? "";
            }

            if (!SelectedStepColorTextBox.IsKeyboardFocused &&
                !string.Equals(SelectedStepColorTextBox.Text, normalizedColor, StringComparison.Ordinal))
            {
                SelectedStepColorTextBox.Text = normalizedColor;
            }

            if (!SelectedStepDescriptionTextBox.IsKeyboardFocused &&
                !string.Equals(SelectedStepDescriptionTextBox.Text, selected.Description ?? "", StringComparison.Ordinal))
            {
                SelectedStepDescriptionTextBox.Text = selected.Description ?? "";
            }

            SelectedStepColorSwatch.Background = ImageRenderer.Brush(normalizedColor);
        }
        finally
        {
            _syncing = prevSync;
        }
    }

    private ChecklistRowView CreateRowView(TaskNoteChecklistItem item)
    {
        var itemId = item.Id;

        var checkBox = new CheckBox
        {
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(2, 4, 6, 0),
            Cursor = Cursors.Hand,
            ToolTip = "Marcar ou desmarcar item"
        };

        var colorDot = new Border
        {
            Width = 9,
            Height = 9,
            CornerRadius = new CornerRadius(5),
            Background = ImageRenderer.Brush(TaskNoteImageBridge.NormalizeStepColor(item.Color)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
            BorderThickness = new Thickness(0.8),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 7, 6, 0),
            ToolTip = "Cor do passo"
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
            TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Clique para selecionar e editar o texto completo desta etapa"
        };

        var subMetaText = new TextBlock
        {
            FontSize = 10.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(6, 1, 6, 2),
            Visibility = Visibility.Collapsed
        };

        var contentStack = new StackPanel();
        contentStack.Children.Add(textBox);
        contentStack.Children.Add(subMetaText);

        var moveUpButton = CreateRowMiniButton("↑", "Mover item para cima");
        var moveDownButton = CreateRowMiniButton("↓", "Mover item para baixo");
        var deleteButton = CreateRowMiniButton("✕", "Excluir item do checklist", isDanger: true);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(checkBox, 0);
        Grid.SetColumn(colorDot, 1);
        Grid.SetColumn(contentStack, 2);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 0, 0)
        };
        actions.Children.Add(moveUpButton);
        actions.Children.Add(moveDownButton);
        actions.Children.Add(deleteButton);
        Grid.SetColumn(actions, 3);

        grid.Children.Add(checkBox);
        grid.Children.Add(colorDot);
        grid.Children.Add(contentStack);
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

        root.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (_selectedItemId != itemId)
            {
                _selectedItemId = itemId;
                RefreshFromSession();
            }
        };

        checkBox.Click += (_, _) =>
        {
            if (_syncing || _session == null) return;
            _selectedItemId = itemId;
            _session.SetChecklistItemDone(itemId, checkBox.IsChecked == true, this);
        };

        textBox.GotFocus += (_, _) =>
        {
            _selectedItemId = itemId;
            textBox.Background = new SolidColorBrush(Color.FromRgb(11, 17, 32));
            textBox.BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            if (_session != null) UpdateSelectedItemDetails(_session.Document.Checklist);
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

        moveUpButton.Click += (_, _) => { _selectedItemId = itemId; _session?.MoveChecklistItemUp(itemId, this); };
        moveDownButton.Click += (_, _) => { _selectedItemId = itemId; _session?.MoveChecklistItemDown(itemId, this); };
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
                _selectedItemId = _draggedItemId.Value;
                _session.MoveChecklistItem(_draggedItemId.Value, targetIndex, this);
            }
        };

        return new ChecklistRowView
        {
            ItemId = itemId,
            Root = root,
            DoneCheckBox = checkBox,
            ColorDot = colorDot,
            TextEditor = textBox,
            SubMetaText = subMetaText,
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

    private static void UpdateRowView(ChecklistRowView row, TaskNoteChecklistItem item, int index, int totalCount, bool isSelected)
    {
        row.DoneCheckBox.IsChecked = item.Done;

        var normalizedColor = TaskNoteImageBridge.NormalizeStepColor(item.Color, index);
        row.ColorDot.Background = ImageRenderer.Brush(normalizedColor);

        if (!row.TextEditor.IsKeyboardFocused && !string.Equals(row.TextEditor.Text, item.Text, StringComparison.Ordinal))
        {
            row.TextEditor.Text = item.Text;
        }

        var hasCode = !string.IsNullOrWhiteSpace(item.Code);
        var hasDesc = !string.IsNullOrWhiteSpace(item.Description);
        if (hasCode || hasDesc)
        {
            var codeText = hasCode ? item.Code.Trim() : $"PASSO-{index + 1:00}";
            row.SubMetaText.Text = hasDesc ? $"{codeText} · {item.Description.Trim()}" : codeText;
            row.SubMetaText.Visibility = Visibility.Visible;
        }
        else
        {
            row.SubMetaText.Visibility = Visibility.Collapsed;
        }

        row.TextEditor.TextDecorations = item.Done ? TextDecorations.Strikethrough : null;
        row.TextEditor.Foreground = item.Done
            ? new SolidColorBrush(Color.FromRgb(148, 163, 184))
            : new SolidColorBrush(Color.FromRgb(241, 245, 249));

        row.Root.Background = item.Done
            ? new SolidColorBrush(Color.FromRgb(15, 25, 42))
            : new SolidColorBrush(Color.FromRgb(21, 31, 52));

        row.Root.BorderBrush = isSelected
            ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
            : new SolidColorBrush(Color.FromRgb(42, 56, 84));

        row.MoveUpButton.IsEnabled = index > 0;
        row.MoveDownButton.IsEnabled = index < totalCount - 1;
    }

    private void SelectedStepField_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing || _session == null || !_selectedItemId.HasValue)
            return;

        var current = _session.Document.Checklist.FirstOrDefault(x => x.Id == _selectedItemId.Value);
        if (current == null) return;

        var code = SelectedStepCodeTextBox.Text.Trim();
        if (code.Length > 32) code = code[..32];

        var desc = SelectedStepDescriptionTextBox.Text;
        if (desc.Length > 20_000) desc = desc[..20_000];

        var color = current.Color ?? "#0EA5E9";
        var rawColor = SelectedStepColorTextBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(rawColor))
        {
            try
            {
                SelectedStepColorSwatch.Background = ImageRenderer.Brush(rawColor);
                color = rawColor;
            }
            catch
            {
                // Wait until the user finishes typing a valid #RRGGBB or CSS color before updating session color.
            }
        }

        _session.UpdateChecklistItemDetails(current.Id, current.Text, code, desc, color, this);
    }

    private void SelectedStepColorTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_session == null || !_selectedItemId.HasValue) return;
        var index = _session.Document.Checklist.ToList().FindIndex(x => x.Id == _selectedItemId.Value);
        if (index < 0) return;
        var current = _session.Document.Checklist[index];
        var validColor = TaskNoteImageBridge.NormalizeStepColor(current.Color, index);
        SelectedStepColorSwatch.Background = ImageRenderer.Brush(validColor);

        if (!string.Equals(SelectedStepColorTextBox.Text.Trim(), validColor, StringComparison.OrdinalIgnoreCase))
        {
            _syncing = true;
            try { SelectedStepColorTextBox.Text = validColor; }
            finally { _syncing = false; }
        }
    }

    private void OpenStepInEditorButton_Click(object sender, RoutedEventArgs e)
    {
        if (_session == null) return;
        try
        {
            var imageId = _session.Document.Images.FirstOrDefault()?.Id;
            TaskNoteImageBridge.OpenInImageEditor(_session, imageId, focusedStepId: _selectedItemId);
        }
        catch (Exception error)
        {
            MessageBox.Show(Window.GetWindow(this), $"Não foi possível abrir esta etapa no Editor de Imagem.\n{error.Message}",
                "Etapa na Imagem", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenStepInCanvasButton_Click(object sender, RoutedEventArgs e)
    {
        if (_session == null) return;
        try
        {
            var imageId = _session.Document.Images.FirstOrDefault()?.Id;
            TaskNoteImageBridge.OpenInFloatingCanvas(_session, imageId, focusedStepId: _selectedItemId);
        }
        catch (Exception error)
        {
            MessageBox.Show(Window.GetWindow(this), $"Não foi possível abrir esta etapa no Canvas Flutuante.\n{error.Message}",
                "Etapa no Canvas", MessageBoxButton.OK, MessageBoxImage.Error);
        }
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

        var added = _session.AddChecklistItem(text, this);
        _selectedItemId = added.Id;
        RefreshFromSession();
        NewItemTextBox.Clear();
        NewItemTextBox.Focus();
    }
}
