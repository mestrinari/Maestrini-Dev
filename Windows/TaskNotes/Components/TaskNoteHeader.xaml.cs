using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Models;
using MaestriniDev.Services;

namespace MaestriniDev.Windows.TaskNotes.Components;

public partial class TaskNoteHeader : UserControl
{
    private TaskNoteSession? _session;
    private bool _syncing;

    public event EventHandler? PinToggleRequested;
    public event EventHandler? CompactToggleRequested;
    public event EventHandler? CloseRequested;
    public event EventHandler<string>? CommandRequested;

    public TaskNoteHeader()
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

    public void UpdateWindowVisualState(bool isTopmost, bool isCompact)
    {
        PinButton.Content = isTopmost ? "📌" : "○";
        PinButton.Background = isTopmost
            ? new SolidColorBrush(Color.FromRgb(14, 116, 144))
            : new SolidColorBrush(Color.FromRgb(19, 38, 61));
        PinButton.ToolTip = isTopmost
            ? "Janela fixada sempre à frente (clique para desafixar)"
            : "Fixar janela sempre à frente";

        CompactToggleButton.Content = isCompact ? "⤢" : "⤡";
        CompactToggleButton.ToolTip = isCompact
            ? "Expandir janela (mostrar anotações e histórico)"
            : "Compactar janela (focar no checklist)";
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
            if (!TitleTextBox.IsKeyboardFocused && !string.Equals(TitleTextBox.Text, doc.Title, StringComparison.Ordinal))
            {
                TitleTextBox.Text = doc.Title;
            }
            else if (TitleTextBox.IsKeyboardFocused && !string.Equals(TitleTextBox.Text.Trim(), doc.Title, StringComparison.Ordinal))
            {
                var caret = TitleTextBox.CaretIndex;
                TitleTextBox.Text = doc.Title;
                TitleTextBox.CaretIndex = Math.Min(caret, TitleTextBox.Text.Length);
            }

            if (HeaderDescriptionTextBox != null && !string.Equals(HeaderDescriptionTextBox.Text, doc.Description, StringComparison.Ordinal))
            {
                var caret = HeaderDescriptionTextBox.CaretIndex;
                HeaderDescriptionTextBox.Text = doc.Description;
                if (HeaderDescriptionTextBox.IsKeyboardFocused)
                    HeaderDescriptionTextBox.CaretIndex = Math.Min(caret, HeaderDescriptionTextBox.Text.Length);
            }

            ApplyStatusVisual(doc.Status);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void ApplyStatusVisual(TaskNoteStatus status)
    {
        var (label, dotColor, bgColor, borderColor) = status switch
        {
            TaskNoteStatus.Todo => (
                "A fazer",
                Color.FromRgb(56, 189, 248),
                Color.FromRgb(23, 42, 58),
                Color.FromRgb(56, 189, 248)),
            TaskNoteStatus.InProgress => (
                "Em andamento",
                Color.FromRgb(245, 158, 11),
                Color.FromRgb(54, 38, 17),
                Color.FromRgb(245, 158, 11)),
            TaskNoteStatus.Completed => (
                "Concluída",
                Color.FromRgb(16, 185, 129),
                Color.FromRgb(16, 48, 39),
                Color.FromRgb(16, 185, 129)),
            _ => (
                "A fazer",
                Color.FromRgb(56, 189, 248),
                Color.FromRgb(23, 42, 58),
                Color.FromRgb(56, 189, 248))
        };

        StatusLabel.Text = label;
        StatusDot.Fill = new SolidColorBrush(dotColor);
        StatusBadge.Background = new SolidColorBrush(bgColor);
        StatusBadge.BorderBrush = new SolidColorBrush(borderColor);
    }

    private void TitleTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing || _session == null) return;
        var candidate = TitleTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length > 500)
            return;

        if (!string.Equals(candidate, _session.Document.Title, StringComparison.Ordinal))
        {
            _session.SetTitle(candidate, this);
        }
    }

    private void TitleTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_session == null) return;
        var candidate = TitleTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            _syncing = true;
            try { TitleTextBox.Text = _session.Document.Title; }
            finally { _syncing = false; }
            return;
        }
        if (candidate.Length > 500) candidate = candidate[..500];
        if (!string.Equals(candidate, _session.Document.Title, StringComparison.Ordinal))
        {
            _session.SetTitle(candidate, this);
        }
    }

    private void HeaderDescriptionTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing || _session == null) return;
        var text = HeaderDescriptionTextBox.Text;
        if (text.Length > 1_000_000) return;
        if (!string.Equals(text, _session.Document.Description, StringComparison.Ordinal))
        {
            _session.SetDescription(text, this);
        }
    }

    private void TitleTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_session == null) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            TitleTextBox_LostFocus(sender, e);
            Keyboard.ClearFocus();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _syncing = true;
            try { TitleTextBox.Text = _session.Document.Title; }
            finally { _syncing = false; }
            Keyboard.ClearFocus();
        }
    }

    private void StatusBadge_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenStatusMenu();
    }

    private void OpenStatusMenu()
    {
        if (_session == null) return;
        var menu = new ContextMenu();
        var current = _session.Document.Status;

        void AddStatusOption(string text, TaskNoteStatus status)
        {
            var item = new MenuItem
            {
                Header = text,
                IsCheckable = true,
                IsChecked = current == status
            };
            item.Click += (_, _) => _session.SetStatus(status, this);
            menu.Items.Add(item);
        }

        AddStatusOption("A fazer (todo)", TaskNoteStatus.Todo);
        AddStatusOption("Em andamento (in_progress)", TaskNoteStatus.InProgress);
        AddStatusOption("Concluída (completed)", TaskNoteStatus.Completed);

        menu.PlacementTarget = StatusBadge;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void PinButton_Click(object sender, RoutedEventArgs e) =>
        PinToggleRequested?.Invoke(this, EventArgs.Empty);

    private void CompactToggleButton_Click(object sender, RoutedEventArgs e) =>
        CompactToggleRequested?.Invoke(this, EventArgs.Empty);

    private void CloseButton_Click(object sender, RoutedEventArgs e) =>
        CloseRequested?.Invoke(this, EventArgs.Empty);

    private void OptionsButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = BuildOptionsMenu();
        menu.PlacementTarget = OptionsButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    public ContextMenu BuildOptionsMenu()
    {
        var menu = new ContextMenu();

        void AddOption(ItemCollection target, string header, string command, string gesture = "")
        {
            var item = new MenuItem { Header = header, InputGestureText = gesture };
            item.Click += (_, _) => CommandRequested?.Invoke(this, command);
            target.Add(item);
        }

        AddOption(menu.Items, "Nova nota de tarefa", "new-note", "Ctrl+N");
        AddOption(menu.Items, "Abrir arquivo .manote…", "open-note", "Ctrl+O");
        AddOption(menu.Items, "Lista de notas de tarefa…", "notes-list", "Ctrl+L");
        menu.Items.Add(new Separator());
        AddOption(menu.Items, "Salvar agora", "save", "Ctrl+S");
        AddOption(menu.Items, "Salvar como arquivo .manote…", "save-as", "Ctrl+Shift+S");
        AddOption(menu.Items, "Exportar Markdown (.md)…", "export-markdown", "Ctrl+M");
        menu.Items.Add(new Separator());
        AddOption(menu.Items, "Abrir no Editor de Imagem", "open-image-editor");
        AddOption(menu.Items, "Abrir no Canvas Flutuante", "open-floating-canvas");
        AddOption(menu.Items, "Vincular imagem (.maimage)…", "link-image");
        menu.Items.Add(new Separator());
        AddOption(menu.Items, "Desfazer", "undo", "Ctrl+Z");
        AddOption(menu.Items, "Refazer", "redo", "Ctrl+Y");
        menu.Items.Add(new Separator());

        var statusMenu = new MenuItem { Header = "Alterar status da nota" };
        AddOption(statusMenu.Items, "Marcar como A fazer", "status:todo");
        AddOption(statusMenu.Items, "Marcar como Em andamento", "status:in_progress");
        AddOption(statusMenu.Items, "Concluir nota explicitamente", "status:completed");
        menu.Items.Add(statusMenu);

        var opacityMenu = new MenuItem { Header = "Transparência da janela" };
        foreach (var pct in new[] { 100, 90, 80, 70, 60, 50, 40 })
        {
            AddOption(opacityMenu.Items, $"{pct}% opaca", $"opacity:{pct}");
        }
        menu.Items.Add(opacityMenu);

        AddOption(menu.Items, "Alternar modo compacto / expandido", "toggle-compact", "Ctrl+E");
        AddOption(menu.Items, "Fixar / desafixar sempre à frente", "toggle-topmost");
        AddOption(menu.Items, "Abrir segunda janela para esta nota", "duplicate-window");
        AddOption(menu.Items, "Alternar PiP", "toggle-pip", "Ctrl+Alt+P");
        menu.Items.Add(new Separator());
        AddOption(menu.Items, "Fechar janela", "close");

        return menu;
    }

    private void DragSurface_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInteractiveControl(e.OriginalSource as DependencyObject))
            return;

        if (e.ClickCount == 2)
        {
            CompactToggleRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed && Window.GetWindow(this) is { } window)
        {
            try { window.DragMove(); }
            catch (InvalidOperationException) { }
            e.Handled = true;
        }
    }

    private static bool IsInteractiveControl(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is ButtonBase or TextBoxBase or ComboBox)
                return true;
            if (source is FrameworkElement { Name: "StatusBadge" })
                return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }
}

