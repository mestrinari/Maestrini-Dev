using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Models;
using MaestriniDev.Services;

namespace MaestriniDev.Windows.TaskNotes.Components;

public partial class TaskNoteExecutionLog : UserControl
{
    private TaskNoteSession? _session;
    private int _renderedCount = -1;
    private Guid? _lastEntryId;

    public TaskNoteExecutionLog()
    {
        InitializeComponent();
    }

    public void BindSession(TaskNoteSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (ReferenceEquals(_session, session))
        {
            RefreshFromSession(forceRebuild: true);
            return;
        }

        if (_session != null)
            _session.Changed -= OnSessionChanged;

        _session = session;
        _session.Changed += OnSessionChanged;
        RefreshFromSession(forceRebuild: true);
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
            Dispatcher.BeginInvoke(() => RefreshFromSession());
            return;
        }
        RefreshFromSession();
    }

    public void RefreshFromSession(bool forceRebuild = false)
    {
        if (_session == null) return;
        var entries = _session.Document.ExecutionLog;
        LogCountText.Text = entries.Count == 1 ? "1 registro" : $"{entries.Count} registros";
        EmptyLogText.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var newestId = entries.Count > 0 ? entries[^1].Id : (Guid?)null;
        if (!forceRebuild && _renderedCount == entries.Count && _lastEntryId == newestId)
            return;

        _renderedCount = entries.Count;
        _lastEntryId = newestId;
        LogEntriesPanel.Children.Clear();

        // Display newest entries first while preserving immutable timestamps and IDs.
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            LogEntriesPanel.Children.Add(CreateEntryCard(entries[i]));
        }
    }

    private static Border CreateEntryCard(TaskNoteExecutionEntry entry)
    {
        var stack = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
        var timestamp = new TextBlock
        {
            Text = entry.CreatedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss"),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            Margin = new Thickness(0)
        };
        var idTag = new TextBlock
        {
            Text = $"#{entry.Id.ToString("N")[..8]}",
            FontSize = 9.5,
            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(6, 0, 0, 0),
            ToolTip = $"Identificador do registro: {entry.Id}"
        };
        DockPanel.SetDock(idTag, Dock.Right);
        header.Children.Add(idTag);
        header.Children.Add(timestamp);

        var body = new TextBlock
        {
            Text = entry.Text,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0)
        };

        stack.Children.Add(header);
        stack.Children.Add(body);

        return new Border
        {
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Color.FromRgb(17, 24, 39)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 5, 8, 5),
            Margin = new Thickness(0, 0, 0, 5),
            Child = stack
        };
    }

    private void RegisterUpdateButton_Click(object sender, RoutedEventArgs e) => SubmitLogEntry();

    private void LogEntryTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SubmitLogEntry();
        }
    }

    private void SubmitLogEntry()
    {
        if (_session == null) return;
        var text = LogEntryTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(text)) return;

        _session.AddExecutionLogEntry(text, source: this);
        LogEntryTextBox.Clear();
        LogEntryTextBox.Focus();
    }
}

