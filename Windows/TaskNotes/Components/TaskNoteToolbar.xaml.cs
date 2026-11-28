using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MaestriniDev.Models;
using MaestriniDev.Services;

namespace MaestriniDev.Windows.TaskNotes.Components;

public partial class TaskNoteToolbar : UserControl
{
    private TaskNoteSession? _session;

    public event EventHandler? SaveRequested;
    public event EventHandler? OverwriteRequested;
    public event EventHandler? ReloadRequested;

    public TaskNoteToolbar()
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
        var doc = _session.Document;

        UndoButton.IsEnabled = _session.CanUndo;
        RedoButton.IsEnabled = _session.CanRedo;

        ProgressSummaryText.Text = _session.ProgressSummary;
        ChecklistProgressBar.Value = _session.ProgressRatio;

        var isCompleted = doc.Status == TaskNoteStatus.Completed;
        CompleteActionButton.Content = isCompleted ? "↺ Reabrir" : "✓ Concluir";
        CompleteActionButton.ToolTip = isCompleted
            ? "Reabrir nota para 'Em andamento'"
            : "Concluir explicitamente esta nota de tarefa";

        var state = _session.SaveState;
        SaveStateLabel.Text = _session.SaveStateText;
        var (dotColor, borderColor, textColor) = state switch
        {
            TaskNoteSaveState.Saved => (
                Color.FromRgb(16, 185, 129),
                Color.FromRgb(20, 83, 45),
                Color.FromRgb(167, 243, 208)),
            TaskNoteSaveState.Saving => (
                Color.FromRgb(56, 189, 248),
                Color.FromRgb(3, 105, 161),
                Color.FromRgb(186, 230, 253)),
            TaskNoteSaveState.Failed => (
                Color.FromRgb(244, 63, 94),
                Color.FromRgb(159, 18, 57),
                Color.FromRgb(254, 205, 211)),
            _ => (
                Color.FromRgb(251, 191, 36),
                Color.FromRgb(146, 64, 14),
                Color.FromRgb(253, 230, 138))
        };

        SaveStateDot.Fill = new SolidColorBrush(dotColor);
        SaveStateBadge.BorderBrush = new SolidColorBrush(borderColor);
        SaveStateLabel.Foreground = new SolidColorBrush(textColor);
        SaveStateBadge.ToolTip = !string.IsNullOrWhiteSpace(_session.LastSaveError)
            ? $"Erro: {_session.LastSaveError}"
            : (_session.FilePath ?? "Ainda não salvo em arquivo .manote");

        UpdateAlertBanner();
    }

    private void UpdateAlertBanner()
    {
        if (_session == null)
        {
            AlertBanner.Visibility = Visibility.Collapsed;
            return;
        }

        if (_session.HasPendingRecovery)
        {
            AlertBanner.Visibility = Visibility.Visible;
            AlertMessageText.Text = "Alterações pendentes de uma sessão anterior foram encontradas para esta nota.";
            PrimaryAlertButton.Content = "Recuperar";
            SecondaryAlertButton.Content = "Descartar";
            SecondaryAlertButton.Visibility = Visibility.Visible;
            return;
        }

        if (_session.HasExternalConflict)
        {
            AlertBanner.Visibility = Visibility.Visible;
            AlertMessageText.Text = "Esta nota foi modificada externamente no disco. Escolha como resolver:";
            PrimaryAlertButton.Content = "Sobrescrever";
            SecondaryAlertButton.Content = "Recarregar";
            SecondaryAlertButton.Visibility = Visibility.Visible;
            return;
        }

        if (_session.SaveState == TaskNoteSaveState.Failed && !string.IsNullOrWhiteSpace(_session.LastSaveError))
        {
            AlertBanner.Visibility = Visibility.Visible;
            AlertMessageText.Text = $"Falha ao salvar: {_session.LastSaveError}";
            PrimaryAlertButton.Content = "Tentar novamente";
            SecondaryAlertButton.Visibility = Visibility.Collapsed;
            return;
        }

        AlertBanner.Visibility = Visibility.Collapsed;
    }

    private void UndoButton_Click(object sender, RoutedEventArgs e) => _session?.Undo(this);
    private void RedoButton_Click(object sender, RoutedEventArgs e) => _session?.Redo(this);
    private void SaveButton_Click(object sender, RoutedEventArgs e) => SaveRequested?.Invoke(this, EventArgs.Empty);

    private void CompleteActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_session == null) return;
        var nextStatus = _session.Document.Status == TaskNoteStatus.Completed
            ? TaskNoteStatus.InProgress
            : TaskNoteStatus.Completed;
        _session.SetStatus(nextStatus, this);
    }

    private void PrimaryAlertButton_Click(object sender, RoutedEventArgs e)
    {
        if (_session == null) return;
        if (_session.HasPendingRecovery)
        {
            _session.RecoverPendingChanges(this);
        }
        else if (_session.HasExternalConflict)
        {
            OverwriteRequested?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            SaveRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SecondaryAlertButton_Click(object sender, RoutedEventArgs e)
    {
        if (_session == null) return;
        if (_session.HasPendingRecovery)
        {
            _session.DiscardPendingRecovery(this);
        }
        else if (_session.HasExternalConflict)
        {
            ReloadRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}

